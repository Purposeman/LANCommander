using System.Text.Json;
using LANCommander.SDK.Abstractions;
using Microsoft.Extensions.Logging;

namespace LANCommander.Launcher.Services
{
    /// <summary>
    /// Asks another program, such as the Decky plugin, which save to use when a game is started from the command
    /// line. The question is written to <c>{GameId}.json</c> in the directory given by
    /// <see cref="DirectoryVariable"/>. The program shows it, writes <c>{GameId}.shown</c> so the launcher waits,
    /// and answers with <c>server</c> or <c>local</c> in <c>{GameId}.answer</c>.
    /// </summary>
    public class FileSaveSyncPrompt : ISaveSyncPrompt
    {
        public const string DirectoryVariable = "LANCOMMANDER_SAVE_PROMPT_DIR";

        private readonly string _directory;
        private readonly ILogger? _logger;
        private readonly TimeSpan _pickUpTimeout;
        private readonly TimeSpan _answerTimeout;
        private readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(250);

        /// <param name="pickUpTimeout">How long to wait for the question to be shown before going without an answer</param>
        /// <param name="answerTimeout">How long to wait for an answer once it's shown. Without one, the local save is kept, as when the launcher's dialog is closed.</param>
        public FileSaveSyncPrompt(string directory, ILogger? logger = null, TimeSpan? pickUpTimeout = null, TimeSpan? answerTimeout = null)
        {
            _directory = directory;
            _logger = logger;
            _pickUpTimeout = pickUpTimeout ?? TimeSpan.FromSeconds(15);
            _answerTimeout = answerTimeout ?? TimeSpan.FromMinutes(10);
        }

        /// <summary>The directory in <see cref="DirectoryVariable"/>, or null if it isn't set</summary>
        public static string? DirectoryFromEnvironment()
        {
            var directory = Environment.GetEnvironmentVariable(DirectoryVariable);

            return string.IsNullOrWhiteSpace(directory) ? null : directory;
        }

        public async Task<bool?> ShouldDownloadAsync(SaveSyncRequest request, CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(_directory);

            var questionPath = Path.Combine(_directory, $"{request.GameId}.json");
            var shownPath = Path.Combine(_directory, $"{request.GameId}.shown");
            var answerPath = Path.Combine(_directory, $"{request.GameId}.answer");

            File.Delete(shownPath);
            File.Delete(answerPath);

            try
            {
                var question = new
                {
                    request.GameId,
                    request.GameTitle,
                    LatestSaveId = request.LatestSave.Id,
                    LatestSaveCreatedOn = request.LatestSaveCreatedOn,
                    LocalSaveCreatedOn = request.LocalSaveCreatedOn,
                    LocalFilesModifiedOn = request.LocalFilesModifiedOn,
                };

                // Moved into place once complete, so it's never read half written
                var temporaryPath = $"{questionPath}.{Guid.NewGuid():N}.tmp";

                await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(question, JsonSerializerOptions.Web), cancellationToken);
                File.Move(temporaryPath, questionPath, true);

                var asked = DateTime.UtcNow;

                while (!File.Exists(shownPath) && !File.Exists(answerPath))
                {
                    if (DateTime.UtcNow - asked > _pickUpTimeout)
                    {
                        _logger?.LogInformation("No one showed the question which save of {Title} to use", request.GameTitle);

                        return null;
                    }

                    await Task.Delay(_pollInterval, cancellationToken);
                }

                var shown = DateTime.UtcNow;

                while (!File.Exists(answerPath))
                {
                    if (DateTime.UtcNow - shown > _answerTimeout)
                    {
                        _logger?.LogInformation("No answer which save of {Title} to use, keeping the local save", request.GameTitle);

                        return false;
                    }

                    await Task.Delay(_pollInterval, cancellationToken);
                }

                var answer = (await File.ReadAllTextAsync(answerPath, cancellationToken)).Trim();

                return answer.Equals("server", StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                File.Delete(questionPath);
                File.Delete(shownPath);
                File.Delete(answerPath);
            }
        }
    }
}
