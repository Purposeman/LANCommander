using LANCommander.SDK.Enums;
using LANCommander.SDK.Extensions;
using LANCommander.SDK.Helpers;
using ManifestAction = LANCommander.SDK.Models.Manifest.Action;
using ManifestGame = LANCommander.SDK.Models.Manifest.Game;
using ManifestRedistributable = LANCommander.SDK.Models.Manifest.Redistributable;

namespace LANCommander.SDK.Tests.Helpers;

public class WinePrefixHelperTests
{
    private static readonly Guid ShimId = Guid.NewGuid();

    private const string InstallDirectory = "/games/Game";

    internal const string UmuSchema = """
        CommandTemplate: python3 "{InstallDir}/umu-run" "{exe}" {args}
        GuestPlatforms: Windows
        Options:
          Game:
            Options:
              WINEPREFIX:
                Type: string
                Default: '{InstallDir}/.umu'
                IsEnvironmentVariable: true
        """;

    internal static ManifestGame UmuManifest(Guid shimId, RuntimePlatform actionPlatforms = RuntimePlatform.Windows, string schema = UmuSchema) => new()
    {
        Id = Guid.NewGuid(),
        Title = "Game",
        Actions = [new ManifestAction { Name = "Play", Path = "Game.exe", Type = ActionType.Primary, Platforms = actionPlatforms }],
        Redistributables = [new ManifestRedistributable { Id = shimId, Name = "umu-launcher", OptionSchema = schema }],
    };

    [Fact]
    public void GetUserFolders_ForGameRunThroughUmu_PointsAtThePrefix()
    {
        var folders = WinePrefixHelper.GetUserFolders(UmuManifest(ShimId), InstallDirectory);

        if (OperatingSystem.IsWindows())
        {
            Assert.Empty(folders);
            return;
        }

        Assert.Equal("/games/Game/.umu/drive_c/users/steamuser", folders["USERPROFILE"]);
        Assert.Equal("/games/Game/.umu/drive_c/users/steamuser/AppData/Roaming", folders["APPDATA"]);
        Assert.Equal("/games/Game/.umu/drive_c/users/steamuser/AppData/Local", folders["LOCALAPPDATA"]);
        Assert.Equal("/games/Game/.umu/drive_c/users/steamuser/Documents", folders["MyDocuments"]);
    }

    [Fact]
    public void GetPrefix_UsesThePlayersPrefixOverTheGames()
    {
        var manifest = UmuManifest(ShimId);
        manifest.Redistributables.First().Options["Game.WINEPREFIX"] = "/prefixes/game";
        manifest.RedistributableOptions[ShimId] = new() { ["Game.WINEPREFIX"] = "/prefixes/mine" };

        var prefix = WinePrefixHelper.GetPrefix(manifest, InstallDirectory);

        Assert.Equal(OperatingSystem.IsWindows() ? null : "/prefixes/mine", prefix);
    }

    [Fact]
    public void GetPrefix_WithoutPrefixOption_UsesTheDefault()
    {
        var manifest = UmuManifest(ShimId, schema: """
            CommandTemplate: umu-run "{exe}" {args}
            GuestPlatforms: Windows
            """);

        var prefix = WinePrefixHelper.GetPrefix(manifest, InstallDirectory);

        Assert.Equal(OperatingSystem.IsWindows() ? null : "/games/Game/.umu", prefix);
    }

    [Fact]
    public void GetUserFolders_ForNativeAction_IsEmpty()
    {
        var manifest = UmuManifest(ShimId, EnvironmentHelper.GetCurrentRuntime());

        Assert.Empty(WinePrefixHelper.GetUserFolders(manifest, InstallDirectory));
    }

    [Fact]
    public void GetUserFolders_WithoutShim_IsEmpty()
    {
        var manifest = UmuManifest(ShimId);
        manifest.Redistributables.Clear();

        Assert.Empty(WinePrefixHelper.GetUserFolders(manifest, InstallDirectory));
    }

    [Fact]
    public void ExpandAndDeflate_MapUserFoldersBothWays()
    {
        if (OperatingSystem.IsWindows())
            return;

        var folders = WinePrefixHelper.GetUserFolders(UmuManifest(ShimId), InstallDirectory);

        var local = "%USERPROFILE%/Documents/My Games/Game".ExpandEnvironmentVariables(InstallDirectory, folders: folders);

        Assert.Equal("/games/Game/.umu/drive_c/users/steamuser/Documents/My Games/Game", local);

        // The most specific folder wins, so the path stays portable to Windows
        Assert.Equal("%MyDocuments%/My Games/Game", local.DeflateEnvironmentVariables(InstallDirectory, folders));
        Assert.Equal("%APPDATA%/Game", "/games/Game/.umu/drive_c/users/steamuser/AppData/Roaming/Game".DeflateEnvironmentVariables(InstallDirectory, folders));

        // Files of the game itself still belong to the install directory
        Assert.Equal("{InstallDir}/save.dat", "/games/Game/save.dat".DeflateEnvironmentVariables(InstallDirectory, folders));
    }
}
