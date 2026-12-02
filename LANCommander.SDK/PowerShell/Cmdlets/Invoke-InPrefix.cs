using System;
using System.IO;
using System.Linq;
using System.Management.Automation;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LANCommander.SDK.Helpers;
using Microsoft.Extensions.Logging.Abstractions;

namespace LANCommander.SDK.PowerShell.Cmdlets;

/// <summary>
/// Runs a Windows program, batch file or registry file for a game the way the game itself runs: directly
/// on Windows, and on Linux/SteamOS in the game's Wine prefix through its compatibility runtime (umu/Proton).
/// With -Once it runs only the first time; a rerun is skipped until the prefix is recreated.
/// </summary>
/// <example>
/// Invoke-InPrefix 'codec\setup.exe' -ArgumentList '/S' -Once
/// Invoke-InPrefix -RegFile 'settings.reg' -Once
/// </example>
[Cmdlet(VerbsLifecycle.Invoke, "InPrefix", DefaultParameterSetName = ProgramSet)]
[OutputType(typeof(int))]
public class InvokeInPrefixCmdlet : AsyncCmdlet
{
    private const string ProgramSet = "Program";
    private const string RegistrySet = "Registry";

    /// <summary>Where -Once remembers what has run, below the prefix or the game's metadata folder</summary>
    internal const string OnceFolderName = "RunOnce";

    [Parameter(Mandatory = true, Position = 0, ParameterSetName = ProgramSet, HelpMessage = "The program (.exe) or batch file (.bat/.cmd) to run. A relative path is relative to the install directory.")]
    public string FilePath { get; set; }

    [Parameter(Mandatory = false, Position = 1, ParameterSetName = ProgramSet, HelpMessage = "Arguments for the program.")]
    public string[] ArgumentList { get; set; }

    [Parameter(Mandatory = false, ParameterSetName = ProgramSet, HelpMessage = "The folder the program runs in. Defaults to the program's own folder.")]
    public string WorkingDirectory { get; set; }

    [Parameter(Mandatory = true, ParameterSetName = RegistrySet, HelpMessage = "A .reg file to import into the registry. A relative path is relative to the install directory.")]
    public string RegFile { get; set; }

    [Parameter(Mandatory = false, HelpMessage = "Run only once: skipped when it has already run successfully (until the Wine prefix is recreated).")]
    public SwitchParameter Once { get; set; }

    [Parameter(Mandatory = false, HelpMessage = "The game's install directory. Defaults to $InstallDirectory.")]
    public string Path { get; set; }

    [Parameter(Mandatory = false, HelpMessage = "The game's ID. Defaults to the ID in $GameManifest.")]
    public Guid? Id { get; set; }

    protected override async Task ProcessRecordAsync(CancellationToken cancellationToken)
    {
        var installDirectory = Path ?? SessionState.PSVariable.GetValue("InstallDirectory") as string;
        var gameId = Id ?? GetManifestId();

        if (string.IsNullOrWhiteSpace(installDirectory) || gameId == null)
        {
            WriteError(new ErrorRecord(
                new ArgumentException("Pass -Path and -Id, or run in a game script that has $InstallDirectory and $GameManifest."),
                "GameNotGiven", ErrorCategory.InvalidArgument, null));
            return;
        }

        var manifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(installDirectory, gameId.Value);

        if (manifest == null)
        {
            WriteError(new ErrorRecord(new Exception("Could not read the game manifest."),
                "ManifestNotFound", ErrorCategory.ObjectNotFound, installDirectory));
            return;
        }

        // A mod's scripts run with the mod's manifest, but the mod is played through its game, in the game's prefix
        if (manifest.IsAddon && manifest.BaseGameId != Guid.Empty
            && ManifestHelper.Exists(installDirectory, manifest.BaseGameId))
        {
            gameId = manifest.BaseGameId;
            manifest = await ManifestHelper.ReadAsync<SDK.Models.Manifest.Game>(installDirectory, manifest.BaseGameId);
        }

        var isRegistry = ParameterSetName == RegistrySet;
        var file = ResolvePath(isRegistry ? RegFile : FilePath, installDirectory);

        if (!File.Exists(file))
        {
            WriteError(new ErrorRecord(new FileNotFoundException("The file doesn't exist.", file),
                "FileNotFound", ErrorCategory.ObjectNotFound, file));
            return;
        }

        var command = isRegistry
            ? PrefixCommand.ForRegistryFile(file, OperatingSystem.IsWindows())
            : PrefixCommand.ForProgram(file, ArgumentList, OperatingSystem.IsWindows());

        var marker = Once ? GetOnceMarker(manifest, installDirectory, file, command.Arguments) : null;

        if (marker != null && File.Exists(marker))
        {
            WriteVerbose($"{System.IO.Path.GetFileName(file)} has already run; skipping it");
            WriteObject(0);
            return;
        }

        var workingDirectory = string.IsNullOrWhiteSpace(WorkingDirectory)
            ? System.IO.Path.GetDirectoryName(file)
            : ResolvePath(WorkingDirectory, installDirectory);

        WriteVerbose($"Running {command.FileName} {command.Arguments}");

        using var context = new ProcessExecutionContext(NullLogger<ProcessExecutionContext>.Instance);

        var exitCode = await context.ExecuteInGameEnvironmentAsync(installDirectory, gameId.Value,
            command.FileName, command.Arguments, workingDirectory, cancellationToken);

        if (exitCode == 0 && marker != null)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(marker));
            await File.WriteAllTextAsync(marker, $"{command.FileName} {command.Arguments}", cancellationToken);
        }
        else if (exitCode != 0)
        {
            WriteWarning($"{System.IO.Path.GetFileName(file)} exited with code {exitCode}");
        }

        WriteObject(exitCode);
    }

    private Guid? GetManifestId()
    {
        var manifest = SessionState.PSVariable.GetValue("GameManifest");

        if (manifest is PSObject psObject)
            manifest = psObject.BaseObject;

        return manifest is SDK.Models.Manifest.Game game ? game.Id : null;
    }

    /// <summary>Resolves a path given either way round (\ or /), relative to the install directory</summary>
    internal static string ResolvePath(string path, string installDirectory)
    {
        path = path.Replace('\\', System.IO.Path.DirectorySeparatorChar).Replace('/', System.IO.Path.DirectorySeparatorChar);

        return System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(path) ? path : System.IO.Path.Combine(installDirectory, path));
    }

    /// <summary>
    /// The file that records a -Once run. It lives in the Wine prefix when there is one, so a new prefix
    /// runs it again, and otherwise in the game's metadata folder. The name changes with the command, so
    /// changed arguments or a changed registry file run again.
    /// </summary>
    internal static string GetOnceMarker(SDK.Models.Manifest.Game manifest, string installDirectory, string file, string arguments)
    {
        var fingerprint = System.IO.Path.GetRelativePath(installDirectory, file).Replace('\\', '/') + "\n" + arguments;

        if (file.EndsWith(".reg", StringComparison.OrdinalIgnoreCase))
            fingerprint += "\n" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)))[..12].ToLowerInvariant();
        var name = $"{System.IO.Path.GetFileName(file)}-{hash}";

        var prefix = WinePrefixHelper.GetPrefix(manifest, installDirectory);

        var folder = string.IsNullOrWhiteSpace(prefix)
            ? System.IO.Path.Combine(installDirectory, ".lancommander", manifest.Id.ToString(), OnceFolderName)
            : System.IO.Path.Combine(prefix, ".lancommander", OnceFolderName);

        return System.IO.Path.Combine(folder, name);
    }
}

/// <summary>The command that runs a file in a game's environment</summary>
internal record PrefixCommand(string FileName, string Arguments)
{
    /// <summary>
    /// A program runs as it is; a batch file runs through cmd, which inside a Wine prefix needs its path as a
    /// Windows path
    /// </summary>
    public static PrefixCommand ForProgram(string file, string[] arguments, bool windowsHost)
    {
        var args = string.Join(" ", (arguments ?? []).Select(Quote));

        if (file.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            return new PrefixCommand("cmd", $"/c \"{ToGuestPath(file, windowsHost)}\" {args}".TrimEnd());

        return new PrefixCommand(file, args);
    }

    /// <summary>reg import, which Windows and Wine both have, takes the file as a Windows path</summary>
    public static PrefixCommand ForRegistryFile(string file, bool windowsHost)
        => new("reg", $"import \"{ToGuestPath(file, windowsHost)}\"");

    /// <summary>The path as a Windows program sees it: Wine maps the host's / to drive Z:</summary>
    public static string ToGuestPath(string path, bool windowsHost)
        => windowsHost ? path : "Z:" + path.Replace('/', '\\');

    private static string Quote(string argument)
        => string.IsNullOrEmpty(argument) || argument.Any(char.IsWhiteSpace) ? $"\"{argument}\"" : argument;
}
