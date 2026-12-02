using Shouldly;
using Xunit;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// Mods are offered by the platform of the computer, going by the Platforms they have on the server.
/// </summary>
public class AddonPlatformFilterTests
{
    [Theory]
    [InlineData("")]
    [InlineData("PC (DOS)")]
    [InlineData("PC (DOS)|  ")]
    public void WithoutWindowsOrLinux_IsOfferedEverywhere(string platformList)
    {
        var platforms = platformList.Split('|');

        AddonPlatformFilter.Match(platforms, windowsHost: true, linuxHost: false).ShouldBe(AddonPlatformMatch.Any);
        AddonPlatformFilter.Match(platforms, windowsHost: false, linuxHost: true).ShouldBe(AddonPlatformMatch.Any);
    }

    [Theory]
    [InlineData("Linux")]
    [InlineData("SteamOS")]
    [InlineData("linux")]
    public void LinuxMod_IsOnlyForLinux(string platform)
    {
        AddonPlatformFilter.Match([platform], windowsHost: false, linuxHost: true).ShouldBe(AddonPlatformMatch.ThisPlatform);
        AddonPlatformFilter.Match([platform], windowsHost: true, linuxHost: false).ShouldBe(AddonPlatformMatch.OtherPlatform);
    }

    [Theory]
    [InlineData("Windows")]
    [InlineData("PC (Microsoft Windows)")]
    public void WindowsMod_IsOnlyForWindows(string platform)
    {
        AddonPlatformFilter.Match([platform], windowsHost: true, linuxHost: false).ShouldBe(AddonPlatformMatch.ThisPlatform);
        AddonPlatformFilter.Match([platform], windowsHost: false, linuxHost: true).ShouldBe(AddonPlatformMatch.OtherPlatform);
    }

    [Fact]
    public void ModForBoth_IsForBoth()
    {
        string[] platforms = ["Windows", "Linux"];

        AddonPlatformFilter.Match(platforms, windowsHost: true, linuxHost: false).ShouldBe(AddonPlatformMatch.ThisPlatform);
        AddonPlatformFilter.Match(platforms, windowsHost: false, linuxHost: true).ShouldBe(AddonPlatformMatch.ThisPlatform);
    }

    [Fact]
    public void OnOtherSystems_EveryModIsOffered()
    {
        AddonPlatformFilter.Match(["Linux"], windowsHost: false, linuxHost: false).ShouldBe(AddonPlatformMatch.Any);
    }

    [Fact]
    public void NoPlatforms_IsOfferedEverywhere()
    {
        AddonPlatformFilter.Match(null, windowsHost: true, linuxHost: false).ShouldBe(AddonPlatformMatch.Any);
    }
}
