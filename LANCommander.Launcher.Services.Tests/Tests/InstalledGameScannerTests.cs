using LANCommander.Launcher.Data;
using LANCommander.SDK.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using ManifestGame = LANCommander.SDK.Models.Manifest.Game;
using ManifestRedistributable = LANCommander.SDK.Models.Manifest.Redistributable;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// Games already installed in an install directory (a disk moved from another computer) are found
/// by their manifests and marked as installed without downloading them again.
/// </summary>
public class InstalledGameScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"InstalledGameScannerTests-{Guid.NewGuid()}");

    private readonly DbContextOptions _options = new DbContextOptionsBuilder()
        .UseInMemoryDatabase($"InstalledGameScannerTests-{Guid.NewGuid()}")
        .Options;

    public InstalledGameScannerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private DatabaseContext CreateContext() => new(NullLoggerFactory.Instance, _options);

    // Offline scans never import or touch the library, so those services aren't needed
    private static InstalledGameScanner CreateScanner(DatabaseContext context)
        => new(NullLogger<InstalledGameScanner>.Instance,
            new GameService(context, NullLogger<GameService>.Instance, null!, null!, null!, null!, null!, null!, null!, null!, null!),
            null!,
            null!);

    private string WriteGame(string folder, Guid id, string title, string version = "1.0", Guid? baseGameId = null)
    {
        var directory = Path.Combine(_root, folder);

        ManifestHelper.Write(new ManifestGame
        {
            Id = id,
            Title = title,
            Version = version,
            BaseGameId = baseGameId ?? Guid.Empty,
        }, directory);

        return directory;
    }

    private async Task SeedGameAsync(Guid id, string title, bool installed = false, string? installDirectory = null)
    {
        await using var context = CreateContext();

        context.Games.Add(new Data.Models.Game
        {
            Id = id,
            Title = title,
            Installed = installed,
            InstallDirectory = installDirectory,
        });

        await context.SaveChangesAsync();
    }

    [Fact]
    public void FindInstalls_FindsGamesAndAddons_GamesFirst()
    {
        var gameId = Guid.NewGuid();
        var addonId = Guid.NewGuid();
        var gameDirectory = WriteGame("Game", gameId, "Game");
        WriteGame("Game", addonId, "Addon", baseGameId: gameId);
        Directory.CreateDirectory(Path.Combine(_root, "Not a game"));

        using var context = CreateContext();
        var found = CreateScanner(context).FindInstalls([_root]).ToList();

        found.Select(f => f.Manifest.Id).ShouldBe([gameId, addonId]);
        found.ShouldAllBe(f => f.InstallDirectory == gameDirectory);
    }

    [Fact]
    public void FindInstalls_SkipsRedistributablesAndMissingDirectories()
    {
        var directory = Path.Combine(_root, "Game");
        ManifestHelper.Write(new ManifestRedistributable { Id = Guid.NewGuid(), Name = "Runtime" }, directory);

        using var context = CreateContext();

        CreateScanner(context).FindInstalls([_root, Path.Combine(_root, "missing")]).ShouldBeEmpty();
    }

    [Fact]
    public async Task ScanAsync_MarksAKnownGameAsInstalled()
    {
        var id = Guid.NewGuid();
        var directory = WriteGame("Game", id, "Game", version: "1.2");
        await SeedGameAsync(id, "Game");

        await using (var context = CreateContext())
            (await CreateScanner(context).ScanAsync([_root], offline: true)).ShouldBe(1);

        await using (var context = CreateContext())
        {
            var game = await context.Games.SingleAsync(g => g.Id == id);

            game.Installed.ShouldBeTrue();
            game.InstallDirectory.ShouldBe(directory);
            game.InstalledVersion.ShouldBe("1.2");
            game.InstalledOn.ShouldNotBeNull();
        }
    }

    [Fact]
    public async Task ScanAsync_MovesAGameWhoseDirectoryIsGone()
    {
        var id = Guid.NewGuid();
        var directory = WriteGame("Game", id, "Game");
        await SeedGameAsync(id, "Game", installed: true, installDirectory: Path.Combine(_root, "gone", "Game"));

        await using (var context = CreateContext())
            (await CreateScanner(context).ScanAsync([_root], offline: true)).ShouldBe(1);

        await using (var context = CreateContext())
            (await context.Games.SingleAsync(g => g.Id == id)).InstallDirectory.ShouldBe(directory);
    }

    [Fact]
    public async Task ScanAsync_LeavesAGameInstalledElsewhereAlone()
    {
        var id = Guid.NewGuid();
        WriteGame("Game", id, "Game");
        var otherDirectory = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        await SeedGameAsync(id, "Game", installed: true, installDirectory: otherDirectory);

        await using (var context = CreateContext())
            (await CreateScanner(context).ScanAsync([_root], offline: true)).ShouldBe(0);

        await using (var context = CreateContext())
            (await context.Games.SingleAsync(g => g.Id == id)).InstallDirectory.ShouldBe(otherDirectory);
    }

    [Fact]
    public async Task ScanAsync_Offline_SkipsUnknownGames()
    {
        WriteGame("Game", Guid.NewGuid(), "Game");

        await using var context = CreateContext();

        (await CreateScanner(context).ScanAsync([_root], offline: true)).ShouldBe(0);
    }
}
