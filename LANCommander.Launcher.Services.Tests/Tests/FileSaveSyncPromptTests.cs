using LANCommander.SDK.Abstractions;
using LANCommander.SDK.Models;
using Shouldly;
using Xunit;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// A game started from the command line, e.g. by the Decky plugin, asks the plugin which save to use through files.
/// </summary>
public class FileSaveSyncPromptTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "FileSaveSyncPromptTests-" + Guid.NewGuid());
    private readonly SaveSyncRequest _request;

    public FileSaveSyncPromptTests()
    {
        var save = new GameSave { Id = Guid.NewGuid() };

        _request = new SaveSyncRequest(Guid.NewGuid(), "SteamWorld Dig", save, DateTime.UtcNow, null, DateTime.UtcNow);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }

    private FileSaveSyncPrompt Prompt(double pickUpSeconds = 5, double answerSeconds = 5)
        => new(_directory, pickUpTimeout: TimeSpan.FromSeconds(pickUpSeconds), answerTimeout: TimeSpan.FromSeconds(answerSeconds));

    private string FileFor(string extension) => Path.Combine(_directory, $"{_request.GameId}.{extension}");

    /// <summary>Plays the plugin: shows the question once it's there, then answers</summary>
    private async Task AnswerAsync(string? answer)
    {
        while (!File.Exists(FileFor("json")))
            await Task.Delay(50);

        File.ReadAllText(FileFor("json")).ShouldContain(_request.GameTitle);
        File.WriteAllText(FileFor("shown"), "");

        if (answer != null)
            File.WriteAllText(FileFor("answer"), answer);
    }

    [Theory]
    [InlineData("server", true)]
    [InlineData("local", false)]
    public async Task TheAnswerDecides(string answer, bool download)
    {
        var asking = Prompt().ShouldDownloadAsync(_request);

        await AnswerAsync(answer);

        (await asking).ShouldBe(download);
        Directory.GetFiles(_directory).ShouldBeEmpty();
    }

    [Fact]
    public async Task NoAnswer_KeepsTheLocalSave()
    {
        var asking = Prompt(answerSeconds: 0.5).ShouldDownloadAsync(_request);

        await AnswerAsync(null);

        (await asking).ShouldBe(false);
    }

    [Fact]
    public async Task NoOneToShowIt_GivesNoAnswer()
    {
        (await Prompt(pickUpSeconds: 0.5).ShouldDownloadAsync(_request)).ShouldBeNull();

        Directory.GetFiles(_directory).ShouldBeEmpty();
    }
}
