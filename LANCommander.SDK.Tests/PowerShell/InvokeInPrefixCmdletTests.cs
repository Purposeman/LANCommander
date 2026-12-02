using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Helpers;
using LANCommander.SDK.PowerShell.Cmdlets;
using LANCommander.SDK.PowerShell.Extensions;
using ManifestAction = LANCommander.SDK.Models.Manifest.Action;
using ManifestGame = LANCommander.SDK.Models.Manifest.Game;
using ManifestRedistributable = LANCommander.SDK.Models.Manifest.Redistributable;

namespace LANCommander.SDK.Tests.PowerShell;

/// <summary>
/// Invoke-InPrefix runs setup programs and registry files the way the game runs. The shim here is a shell
/// script standing in for umu-run, which records what it was asked to run.
/// </summary>
public class InvokeInPrefixCmdletTests : IDisposable
{
    private const string Schema = """
        CommandTemplate: /bin/sh "{InstallDir}/fake-umu.sh" "{exe}" {args}
        GuestPlatforms: Windows
        Options:
          WINEPREFIX:
            Type: string
            Default: '{InstallDir}/pfx'
            IsEnvironmentVariable: true
        """;

    private readonly Guid _id = Guid.NewGuid();
    private readonly string _installDirectory;

    public InvokeInPrefixCmdletTests()
    {
        _installDirectory = Path.Combine(Path.GetTempPath(), "lc-invoke-in-prefix-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(Path.Combine(_installDirectory, "codec"));
        File.WriteAllText(Path.Combine(_installDirectory, "codec", "setup.exe"), "");
        File.WriteAllText(Path.Combine(_installDirectory, "fail.exe"), "");
        File.WriteAllText(Path.Combine(_installDirectory, "fix.bat"), "");
        File.WriteAllText(Path.Combine(_installDirectory, "settings.reg"), "Windows Registry Editor Version 5.00");

        // Records "<prefix>|<arguments>" and fails for fail.exe
        File.WriteAllText(Path.Combine(_installDirectory, "fake-umu.sh"), """
            printf '%s|%s\n' "$WINEPREFIX" "$*" >> "$(dirname "$0")/runs.txt"
            case "$1" in *fail.exe) exit 3;; esac
            exit 0
            """.Replace("\r\n", "\n"));

        ManifestHelper.Write(new ManifestGame
        {
            Id = _id,
            Title = "Game",
            Actions = [new ManifestAction { Name = "Play", Path = "Game.exe", Type = ActionType.Primary, Platforms = RuntimePlatform.Windows }],
            Redistributables = [new ManifestRedistributable { Id = Guid.NewGuid(), Name = "umu-launcher", OptionSchema = Schema }],
        }, _installDirectory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_installDirectory, recursive: true);
        }
        catch
        {
            // Best effort
        }
    }

    private (List<object> Output, List<ErrorRecord> Errors) Run(string script)
    {
        var sessionState = InitialSessionState.CreateDefault();

        sessionState.AddCustomCmdlets();

        using var runspace = RunspaceFactory.CreateRunspace(sessionState);

        runspace.Open();
        runspace.SessionStateProxy.SetVariable("InstallDirectory", _installDirectory);
        runspace.SessionStateProxy.SetVariable("GameManifest", ManifestHelper.Read<ManifestGame>(_installDirectory, _id));

        using var shell = System.Management.Automation.PowerShell.Create();

        shell.Runspace = runspace;
        shell.AddScript(script);

        var output = shell.Invoke().Select(o => o.BaseObject).ToList();

        return (output, shell.Streams.Error.ToList());
    }

    private string[] Runs()
    {
        var path = Path.Combine(_installDirectory, "runs.txt");

        return File.Exists(path) ? File.ReadAllLines(path) : [];
    }

    private string Prefix => Path.Combine(_installDirectory, "pfx");

    [Fact]
    public void Program_RunsThroughTheShimInTheGamesPrefix()
    {
        if (OperatingSystem.IsWindows())
            return;

        var (output, errors) = Run(@"Invoke-InPrefix 'codec\setup.exe' -ArgumentList '/S', 'two words'");

        Assert.Empty(errors);
        Assert.Equal([0], output);
        Assert.Equal([$"{Prefix}|{_installDirectory}/codec/setup.exe /S two words"], Runs());
    }

    [Fact]
    public void Once_SkipsARunThatSucceeded()
    {
        if (OperatingSystem.IsWindows())
            return;

        Run("Invoke-InPrefix codec/setup.exe -Once");
        var (output, errors) = Run("Invoke-InPrefix codec/setup.exe -Once");

        Assert.Empty(errors);
        Assert.Equal([0], output);
        Assert.Single(Runs());
        Assert.Single(Directory.GetFiles(Path.Combine(Prefix, ".lancommander", InvokeInPrefixCmdlet.OnceFolderName)));
    }

    [Fact]
    public void Once_RunsAgainWithOtherArguments()
    {
        if (OperatingSystem.IsWindows())
            return;

        Run("Invoke-InPrefix codec/setup.exe -Once");
        Run("Invoke-InPrefix codec/setup.exe /S -Once");

        Assert.Equal(2, Runs().Length);
    }

    [Fact]
    public void Once_RunsAgainAfterAFailure()
    {
        if (OperatingSystem.IsWindows())
            return;

        var (output, _) = Run("Invoke-InPrefix fail.exe -Once");
        Run("Invoke-InPrefix fail.exe -Once");

        Assert.Equal([3], output);
        Assert.Equal(2, Runs().Length);
    }

    [Fact]
    public void RegFile_IsImportedWithReg()
    {
        if (OperatingSystem.IsWindows())
            return;

        var (output, errors) = Run("Invoke-InPrefix -RegFile settings.reg");

        Assert.Empty(errors);
        Assert.Equal([0], output);
        Assert.Equal([$"{Prefix}|reg import Z:{_installDirectory.Replace('/', '\\')}\\settings.reg"], Runs());
    }

    [Fact]
    public void BatchFile_RunsThroughCmd()
    {
        if (OperatingSystem.IsWindows())
            return;

        Run("Invoke-InPrefix fix.bat");

        Assert.Equal([$"{Prefix}|cmd /c Z:{_installDirectory.Replace('/', '\\')}\\fix.bat"], Runs());
    }

    [Fact]
    public void ModScript_RunsInTheGamesPrefix()
    {
        if (OperatingSystem.IsWindows())
            return;

        var modId = Guid.NewGuid();
        ManifestHelper.Write(new ManifestGame { Id = modId, Title = "Mod", BaseGameId = _id, Type = GameType.Mod }, _installDirectory);

        var (output, errors) = Run($"Invoke-InPrefix codec/setup.exe -Id {modId}");

        Assert.Empty(errors);
        Assert.Equal([0], output);
        Assert.Equal([$"{Prefix}|{_installDirectory}/codec/setup.exe"], Runs());
    }

    [Fact]
    public void MissingFile_IsAnError()
    {
        var (output, errors) = Run("Invoke-InPrefix missing.exe");

        Assert.Empty(output);
        Assert.Single(errors);
    }

    [Fact]
    public void OnWindows_FilesKeepTheirPaths()
    {
        Assert.Equal(new PrefixCommand("cmd", "/c \"C:\\Games\\fix.bat\" /q"),
            PrefixCommand.ForProgram(@"C:\Games\fix.bat", ["/q"], windowsHost: true));
        Assert.Equal(new PrefixCommand("reg", "import \"C:\\Games\\a.reg\""),
            PrefixCommand.ForRegistryFile(@"C:\Games\a.reg", windowsHost: true));
    }
}
