using LANCommander.SDK.Enums;
using System;
using System.IO;
using System.Threading.Tasks;
using LANCommander.SDK.Helpers;
using Microsoft.Extensions.Logging.Abstractions;
using ManifestAction = LANCommander.SDK.Models.Manifest.Action;
using ManifestGame = LANCommander.SDK.Models.Manifest.Game;

namespace LANCommander.SDK.Tests;

/// <summary>
/// Archives don't keep the executable bit, so a Linux action's program has to be made executable before it
/// starts; otherwise the shell tries to open it as a document. Linux only.
/// </summary>
public class ExecutableActionTests : IDisposable
{
    private readonly string _installDirectory = Directory.CreateTempSubdirectory("executable").FullName;
    private readonly ManifestGame _manifest = new() { Id = Guid.NewGuid(), Title = "Test Game" };

    public void Dispose() => Directory.Delete(_installDirectory, recursive: true);

    [Fact]
    public async Task ALinuxActionsProgramIsMadeExecutableAndStarts()
    {
        if (!OperatingSystem.IsLinux())
            return;

        await ManifestHelper.WriteAsync(_manifest, _installDirectory);

        var (program, marker) = WriteProgram();

        using var context = new ProcessExecutionContext(NullLogger<ProcessExecutionContext>.Instance);

        await context.ExecuteGameActionAsync(_installDirectory, _manifest.Id,
            new ManifestAction { Name = "Play", Path = "{InstallDir}/game", Type = ActionType.Primary, Platforms = RuntimePlatform.Linux });

        Assert.True(File.GetUnixFileMode(program).HasFlag(UnixFileMode.UserExecute));
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public async Task AnActionForAllPlatformsWithARelativePathIsMadeExecutableWhenItsProgramIsNative()
    {
        if (!OperatingSystem.IsLinux())
            return;

        await ManifestHelper.WriteAsync(_manifest, _installDirectory);

        var (program, marker) = WriteProgram();

        using var context = new ProcessExecutionContext(NullLogger<ProcessExecutionContext>.Instance);

        await context.ExecuteGameActionAsync(_installDirectory, _manifest.Id,
            new ManifestAction { Name = "Play", Path = "game", WorkingDirectory = "{InstallDir}", Type = ActionType.Primary });

        Assert.True(File.GetUnixFileMode(program).HasFlag(UnixFileMode.UserExecute));
        Assert.True(File.Exists(marker));
    }

    [Fact]
    public async Task AWindowsProgramIsNotMadeExecutable()
    {
        if (!OperatingSystem.IsLinux())
            return;

        await ManifestHelper.WriteAsync(_manifest, _installDirectory);

        var program = Path.Combine(_installDirectory, "game.exe");
        File.WriteAllBytes(program, [(byte)'M', (byte)'Z', 0x90, 0x00]);
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        using var context = new ProcessExecutionContext(NullLogger<ProcessExecutionContext>.Instance);

        // With nothing to run it, the shell is asked to open it; that may fail here, the file mode is the point
        try
        {
            await context.ExecuteGameActionAsync(_installDirectory, _manifest.Id,
                new ManifestAction { Name = "Play", Path = "{InstallDir}/game.exe", Type = ActionType.Primary, Platforms = RuntimePlatform.Windows });
        }
        catch (Exception) { }

        Assert.False(File.GetUnixFileMode(program).HasFlag(UnixFileMode.UserExecute));
    }

    private (string Program, string Marker) WriteProgram()
    {
        var program = Path.Combine(_installDirectory, "game");
        var marker = Path.Combine(_installDirectory, "ran.txt");

        File.WriteAllText(program, $"#!/bin/sh\necho ran > \"{marker}\"\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        return (program, marker);
    }
}
