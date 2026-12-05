using Microsoft.Extensions.Logging.Abstractions;

namespace LANCommander.SDK.Tests;

/// <summary>
/// Action paths are often written for Windows, with backslashes, but have to work on Linux too.
/// </summary>
public class ActionPathTests
{
    [Fact]
    public void BackslashesInActionPath_AreSeparatorsOnLinux()
    {
        if (OperatingSystem.IsWindows())
            return;

        using var context = new ProcessExecutionContext(NullLogger<ProcessExecutionContext>.Instance);

        Assert.Equal("/games/UT2004/system/UT2004.exe", context.ExpandPath(@"{InstallDir}\system\UT2004.exe", "/games/UT2004"));
    }

    [Fact]
    public void ForwardSlashesInActionPath_AreSeparatorsEverywhere()
    {
        using var context = new ProcessExecutionContext(NullLogger<ProcessExecutionContext>.Instance);

        var installDirectory = Path.Combine(Path.GetTempPath(), "UT2004");

        Assert.Equal(Path.Combine(installDirectory, "system", "UT2004.exe"),
            context.ExpandPath("{InstallDir}/system/UT2004.exe", installDirectory));
    }
}
