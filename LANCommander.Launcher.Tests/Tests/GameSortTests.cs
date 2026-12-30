using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using LANCommander.Launcher.Data;
using LANCommander.Launcher.Services;
using LANCommander.Launcher.Services.Desktop;
using LANCommander.Launcher.Services.Extensions;
using LANCommander.Launcher.Settings.Enums;
using LANCommander.Launcher.ViewModels;
using LANCommander.Launcher.ViewModels.Components;
using LANCommander.SDK.Abstractions;
using LANCommander.SDK.Extensions;
using LANCommander.SDK.Models;
using LANCommander.SDK.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LANCommander.Launcher.Tests.Tests;

/// <summary>Sorting by what the game lists don't carry: archive sizes and play sessions.</summary>
public class GameSortTests
{
    private static readonly GameItemViewModel Small = new() { Id = Guid.NewGuid(), Title = "Bbb small" };
    private static readonly GameItemViewModel Large = new() { Id = Guid.NewGuid(), Title = "Ccc large" };
    private static readonly GameItemViewModel NoArchive = new() { Id = Guid.NewGuid(), Title = "Aaa none" };

    [Fact]
    public async Task SizesComeFromTheServerAndPlaySessionsFromTheDatabase()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(() => Serve(listener));

        var database = Path.Combine(Path.GetTempPath(), $"sort-{Guid.NewGuid()}.db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient();
        services.Configure<Settings.Settings>(s => s.Authentication.ServerAddress = new Uri($"http://127.0.0.1:{port}/"));
        services.AddSingleton<IServerConfigurationRefresher, NoRefresh>();
        services.AddLANCommanderClient<Settings.Settings>();
        services.AddLANCommanderLauncher();
        services.Replace(ServiceDescriptor.Singleton<ITokenProvider>(new SignedIn()));
        services.RemoveAll<DbContextOptions<DatabaseContext>>();
        services.RemoveAll<DbContextOptions>();
        services.AddDbContext<DbContext, DatabaseContext>(o => o.UseSqlite($"Data Source={database};Pooling=False"));

        await using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<DbContext>();
            await context.Database.EnsureCreatedAsync();

            foreach (var game in new[] { Small, Large, NoArchive })
                context.Add(new Data.Models.Game { Id = game.Id, Title = game.Title });

            var now = DateTime.UtcNow;
            context.Add(new Data.Models.PlaySession { Id = Guid.NewGuid(), GameId = Small.Id, Start = now.AddHours(-1), End = now });
            context.Add(new Data.Models.PlaySession { Id = Guid.NewGuid(), GameId = Large.Id, Start = now.AddDays(-3), End = now.AddDays(-2) });
            await context.SaveChangesAsync();
        }

        var view = new View(provider, [Small, Large, NoArchive]);

        view.SelectedSortBy = SortBy.Size;
        await WaitForAsync(() => Large.ArchiveSize != null && view.Titles.First() == "Ccc large");
        Assert.Equal(["Ccc large", "Bbb small", "Aaa none"], view.Titles);
        Assert.Equal(5_000_000_000, Large.ArchiveSize);

        view.SortAscending = true;
        Assert.Equal(["Bbb small", "Ccc large", "Aaa none"], view.Titles);

        view.SelectedSortBy = SortBy.RecentActivity;
        await WaitForAsync(() => Small.LastPlayedOn != null && view.Titles.First() == "Bbb small");
        Assert.Equal(["Bbb small", "Ccc large", "Aaa none"], view.Titles);

        view.SelectedSortBy = SortBy.MostPlayed;
        Assert.Equal(["Ccc large", "Bbb small", "Aaa none"], view.Titles);

        view.SelectedSortBy = SortBy.Title;
        Assert.True(view.SortAscending);
        Assert.Equal(["Aaa none", "Bbb small", "Ccc large"], view.Titles);

        File.Delete(database);
    }

    [Fact]
    public void MenuEntryNamesItsIconByFullPath()
        => Assert.Contains("\nIcon=/home/me/.local/share/icons/x.png\n", LinuxMenuEntry.BuildDesktopEntry("launcher", "/home/me/.local/share/icons/x.png"));

    private static async Task Serve(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); } catch { return; }

            var id = Guid.Parse(context.Request.Url!.Segments.Last());
            object[] archives = id == NoArchive.Id ? [] :
            [
                // An older archive, larger than either latest one
                new { Id = Guid.NewGuid(), CompressedSize = 9_000_000_000, CreatedOn = new DateTime(2020, 1, 1) },
                new { Id = Guid.NewGuid(), CompressedSize = id == Large.Id ? 5_000_000_000 : 1_000, CreatedOn = new DateTime(2026, 1, 1) },
            ];

            context.Response.ContentType = "application/json";
            context.Response.Close(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { Id = id, Archives = archives })), false);
        }
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(50);

        // Let the re-sort that follows the lookup finish
        await Task.Delay(100);
    }

    private static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }

    private sealed class NoRefresh : IServerConfigurationRefresher
    {
        public Task RefreshAsync(System.Threading.CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class SignedIn : ITokenProvider
    {
        public void SetToken(AuthToken token) { }
        public AuthToken GetToken() => new() { AccessToken = "token", Expiration = DateTime.UtcNow.AddHours(1) };
    }

    private sealed class View : GamesCollectionViewModel
    {
        public View(IServiceProvider services, IEnumerable<GameItemViewModel> games)
        {
            SortServices = services;
            _allGames.AddRange(games);
        }

        public string[] Titles => Games.Select(g => g.Title).ToArray();
        protected override IServiceProvider? SortServices { get; }
        public override string ViewTitle => "";
        public override bool ShowInLibraryFilter => false;
        public override bool ShowInstalledFilter => false;
        protected override Task ViewGameDetailsAsync(GameItemViewModel? gameItem) => Task.CompletedTask;
        public override Task LoadGamesAsync() => Task.CompletedTask;
    }
}
