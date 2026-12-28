using LANCommander.Launcher.Data;
using LANCommander.Launcher.Services.Tests.Helpers;
using LANCommander.SDK.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// Sort's Updated follows the server's date. The server can lose a game's CreatedOn when a package is
/// imported over it, and the local database used to stamp its own dates over the server's.
/// </summary>
public class GameUpdatedOnTests
{
    private static readonly DateTime ServerDate = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly DbContextOptions _options = new DbContextOptionsBuilder()
        .UseInMemoryDatabase($"GameUpdatedOnTests-{Guid.NewGuid()}")
        .Options;

    private DatabaseContext CreateContext() => new(NullLoggerFactory.Instance, _options);

    [Fact]
    public async Task Sync_stores_the_servers_date_and_local_changes_keep_it()
    {
        var game = GameFactory.Make("Alan Wake", installed: false);

        await using (var context = CreateContext())
        {
            context.Games!.Add(game);
            await context.SaveChangesAsync();
        }

        await using (var context = CreateContext())
        {
            var gameService = new GameService(context, NullLogger<GameService>.Instance, null!, null!, null!, null!, null!, null!, null!, null!, null!);

            await gameService.StoreUpdatedOnAsync([
                new EntityReference { Id = game.Id, UpdatedOn = ServerDate },
                new EntityReference { Id = Guid.NewGuid(), UpdatedOn = ServerDate },
            ]);
        }

        await using (var context = CreateContext())
        {
            var stored = await context.Games!.SingleAsync();
            stored.UpdatedOn.ShouldBe(ServerDate);

            stored.Installed = true;
            await context.SaveChangesAsync();
        }

        await using (var context = CreateContext())
            (await context.Games!.SingleAsync()).UpdatedOn.ShouldBe(ServerDate);
    }

    [Fact]
    public void Depot_takes_the_date_from_the_game_list_and_falls_back_to_when_the_game_was_added()
    {
        var lostCreatedOn = new DepotGame { Id = Guid.NewGuid() };
        var neverUpdated = new DepotGame { Id = Guid.NewGuid(), CreatedOn = ServerDate.AddDays(-1) };
        var results = new DepotResults { Games = [lostCreatedOn, neverUpdated] };

        DepotService.SetUpdatedOn(results, [
            new Game { Id = lostCreatedOn.Id, UpdatedOn = ServerDate },
            new Game { Id = neverUpdated.Id },
        ]);

        lostCreatedOn.UpdatedOn.ShouldBe(ServerDate);
        neverUpdated.UpdatedOn.ShouldBe(ServerDate.AddDays(-1));

        var offline = new DepotResults { Games = [new DepotGame { Id = Guid.NewGuid(), CreatedOn = ServerDate }] };
        DepotService.SetUpdatedOn(offline, null);
        offline.Games.Single().UpdatedOn.ShouldBe(ServerDate);
    }
}
