using LANCommander.Launcher.Data.Models;
using LANCommander.Launcher.Models;
using LANCommander.Launcher.Services.Tests.Helpers;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Models;
using Shouldly;
using Xunit;
using LocalGame = LANCommander.Launcher.Data.Models.Game;

namespace LANCommander.Launcher.Services.Tests.Tests;

public class GameListingServiceTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private static LocalGame LocalGame(string title, bool installed = false, bool inLibrary = true, bool showInLibrary = true)
    {
        var game = GameFactory.Make(title, installed: installed, showInLibrary: showInLibrary);

        if (inLibrary)
            game.Libraries.Add(new Data.Models.Library { UserId = UserId });

        return game;
    }

    private static DepotGame DepotGame(string title, Guid? id = null, bool inLibrary = false, bool showInLibrary = true) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Title = title,
        InLibrary = inLibrary,
        ShowInLibrary = showInLibrary,
    };

    private static GameListing Build(IEnumerable<LocalGame> local, ICollection<DepotGame>? depot)
        => GameListingService.Build(local, UserId, depot, m => new GameListingMedia { Id = m.Id });

    [Fact]
    public void EveryGameInTheDepotIsListedAndInstalledOnesAreMarked()
    {
        var installed = LocalGame("XIII", installed: true);

        var listing = Build([installed], [DepotGame("XIII", installed.Id, inLibrary: true), DepotGame("Absolute Drift")]);

        listing.Online.ShouldBeTrue();
        listing.Games.Select(g => (g.Title, g.Installed, g.InLibrary)).ShouldBe([("Absolute Drift", false, false), ("XIII", true, true)]);
    }

    [Fact]
    public void AGameTheUserLostAccessToIsListedOnlyWhileInstalled()
    {
        var listing = Build([LocalGame("Installed", installed: true), LocalGame("Not installed")], [DepotGame("Other")]);

        listing.Games.Select(g => g.Title).ShouldBe(["Installed", "Other"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutTheServerTheUsersLocalLibraryIsListed(bool emptyDepot)
    {
        var listing = Build([LocalGame("Mine"), LocalGame("Another user's", installed: true, inLibrary: false)], emptyDepot ? [] : null);

        listing.Online.ShouldBeFalse();
        listing.Games.Select(g => g.Title).ShouldBe(["Mine"]);
    }

    [Fact]
    public void OnlyPrimaryActionsAreWaysToPlay()
    {
        var actions = GameListingService.GetPlayActions(
        [
            new SDK.Models.Manifest.Action { Id = Guid.NewGuid(), Name = "Classic", Type = ActionType.Primary },
            new SDK.Models.Manifest.Action { Id = Guid.NewGuid(), Name = "Remake", Type = ActionType.Primary },
            new SDK.Models.Manifest.Action { Id = Guid.NewGuid(), Name = "Settings", Type = ActionType.Config },
        ]);

        actions.Select(a => a.Name).ShouldBe(["Classic", "Remake"]);
    }

    [Fact]
    public void GamesHiddenFromTheLibraryAreLeftOut()
    {
        var listing = Build([LocalGame("Mod", installed: true, showInLibrary: false)], [DepotGame("Game"), DepotGame("Hidden", showInLibrary: false)]);

        listing.Games.Select(g => g.Title).ShouldBe(["Game"]);
    }
}
