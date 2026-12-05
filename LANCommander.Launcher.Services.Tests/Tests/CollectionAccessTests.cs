using LANCommander.Launcher.Data;
using LANCommander.Launcher.Services.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using LocalCollection = LANCommander.Launcher.Data.Models.Collection;
using ManifestCollection = LANCommander.SDK.Models.Manifest.Collection;
using ManifestGame = LANCommander.SDK.Models.Manifest.Game;
using SdkCollection = LANCommander.SDK.Models.Collection;
using SdkGame = LANCommander.SDK.Models.Game;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// With "Restrict Games By Collection" on, the server's games list names only the collections the user's roles
/// give access to, while a game's manifest and the depot name all of them. The launcher hides the others.
/// </summary>
public class CollectionAccessTests
{
    private static SdkGame GameIn(params string[] collections) => new()
    {
        Id = Guid.NewGuid(),
        Collections = collections.Select(n => new SdkCollection { Id = Guid.NewGuid(), Name = n }).ToList(),
    };

    [Fact]
    public void TheCollectionsInTheGamesListAreTheVisibleOnes()
    {
        var visible = CollectionAccessService.GetVisibleCollectionNames([GameIn("Modded"), GameIn("Modded", "Classics"), GameIn()]);

        visible.ShouldBe(["Modded", "Classics"], ignoreOrder: true);
    }

    [Fact]
    public void AnEmptyOrMissingGamesListHidesNothing()
    {
        CollectionAccessService.GetVisibleCollectionNames(null).ShouldBeNull();
        CollectionAccessService.GetVisibleCollectionNames([]).ShouldBeNull();
        CollectionAccessService.IsVisible("GOG", null).ShouldBeTrue();
    }

    [Fact]
    public void AGamesListWithoutCollectionsHidesNothing()
    {
        CollectionAccessService.GetVisibleCollectionNames([GameIn(), GameIn()]).ShouldBeNull();
    }

    [Fact]
    public void AManifestKeepsOnlyTheVisibleCollections()
    {
        var manifest = new ManifestGame
        {
            Collections = [new ManifestCollection { Name = "GOG" }, new ManifestCollection { Name = "Modded" }],
        };

        ImportService.HideCollections(manifest, new HashSet<string> { "Modded" });

        manifest.Collections.Select(c => c.Name).ShouldBe(["Modded"]);
    }

    [Fact]
    public void TheDepotKeepsOnlyTheVisibleCollections()
    {
        var results = new SDK.Models.DepotResults
        {
            Collections = [new SdkCollection { Name = "GOG" }, new SdkCollection { Name = "Modded" }],
            Games = [new SDK.Models.DepotGame { Collections = [new SdkCollection { Name = "GOG" }, new SdkCollection { Name = "Modded" }] }],
        };

        DepotService.HideCollections(results, new HashSet<string> { "Modded" });

        results.Collections.Select(c => c.Name).ShouldBe(["Modded"]);
        results.Games.Single().Collections.Select(c => c.Name).ShouldBe(["Modded"]);
    }

    [Fact]
    public async Task LocalGamesAreTakenOutOfTheHiddenCollections()
    {
        await using var context = new DatabaseContext(
            NullLoggerFactory.Instance,
            new DbContextOptionsBuilder().UseInMemoryDatabase($"CollectionAccessTests-{Guid.NewGuid()}").Options);

        var gog = new LocalCollection { Name = "GOG" };
        var modded = new LocalCollection { Name = "Modded" };
        var game = GameFactory.Make("SteamWorld Dig");
        game.Collections = [gog, modded];
        context.Games!.Add(game);
        await context.SaveChangesAsync();

        var subject = new ImportService(
            NullLogger<ImportService>.Instance,
            importContextFactory: null!,
            gameClient: null!,
            toolClient: null!,
            libraryClient: null!,
            playSessionClient: null!,
            dbContext: context,
            gameService: null!,
            authenticationService: null!,
            collectionAccessService: null!);

        await subject.HideCollectionsAsync(new HashSet<string> { "Modded" });

        context.ChangeTracker.Clear();
        var saved = await context.Games!.Include(g => g.Collections).SingleAsync();
        saved.Collections.Select(c => c.Name).ShouldBe(["Modded"]);
    }
}
