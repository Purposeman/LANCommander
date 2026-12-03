using LANCommander.SDK.Helpers;
using LANCommander.SDK.Services;
using ManifestGame = LANCommander.SDK.Models.Manifest.Game;

namespace LANCommander.SDK.Tests.Install;

/// <summary>
/// Uninstalling a game removes its whole directory, with the saves, settings and logs left in it, but never a
/// directory that isn't only the game's own.
/// </summary>
public class DeleteInstallDirectoryTests : IDisposable
{
    private readonly string _library;
    private readonly string _game;
    private readonly Guid _gameId = Guid.NewGuid();

    public DeleteInstallDirectoryTests()
    {
        _library = Path.Combine(Path.GetTempPath(), $"lc-library-{Guid.NewGuid()}");
        _game = Path.Combine(_library, "Game");
        Directory.CreateDirectory(_game);
        File.WriteAllText(Path.Combine(_game, "save.dat"), "left behind");
    }

    public void Dispose()
    {
        if (Directory.Exists(_library))
            Directory.Delete(_library, true);
    }

    [Fact]
    public void TheGamesOwnDirectoryCanBeDeleted()
    {
        Assert.True(GameClient.CanDeleteInstallDirectory(_game, _gameId, [_library]));
    }

    [Fact]
    public void ALibraryDirectoryIsNeverDeleted()
    {
        Assert.False(GameClient.CanDeleteInstallDirectory(_library, _gameId, [_library]));
        Assert.False(GameClient.CanDeleteInstallDirectory(_library + Path.DirectorySeparatorChar, _gameId, [_library]));
    }

    [Fact]
    public void ADirectoryHoldingALibraryIsNeverDeleted()
    {
        var inner = Path.Combine(_game, "Library");
        Directory.CreateDirectory(inner);

        Assert.False(GameClient.CanDeleteInstallDirectory(_game, _gameId, [inner]));
    }

    [Fact]
    public void TheHomeDirectoryAndTheRootAreNeverDeleted()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.False(GameClient.CanDeleteInstallDirectory(home, _gameId, []));
        Assert.False(GameClient.CanDeleteInstallDirectory(Path.GetPathRoot(_library)!, _gameId, []));
    }

    [Fact]
    public async Task ADirectoryStillHoldingAnotherGameIsNotDeleted()
    {
        await ManifestHelper.WriteAsync(new ManifestGame { Id = Guid.NewGuid(), Title = "Other" }, _game);

        Assert.False(GameClient.CanDeleteInstallDirectory(_game, _gameId, [_library]));
    }

    [Fact]
    public void ALinkIsNotDeleted()
    {
        var link = Path.Combine(_library, "Link");

        try
        {
            Directory.CreateSymbolicLink(link, _game);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return;
        }

        Assert.False(GameClient.CanDeleteInstallDirectory(link, _gameId, [_library]));
    }

    /// <summary>A Wine prefix links z: to the root of the file system; deleting the directory must not follow it.</summary>
    [Fact]
    public void DeletingTheDirectoryLeavesWhatItsLinksPointAt()
    {
        var outside = Path.Combine(_library, "Outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");

        var dosdevices = Path.Combine(_game, ".umu", "dosdevices");
        Directory.CreateDirectory(dosdevices);

        try
        {
            Directory.CreateSymbolicLink(Path.Combine(dosdevices, "z:"), outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return;
        }

        Directory.Delete(_game, true);

        Assert.False(Directory.Exists(_game));
        Assert.True(File.Exists(Path.Combine(outside, "keep.txt")));
    }
}
