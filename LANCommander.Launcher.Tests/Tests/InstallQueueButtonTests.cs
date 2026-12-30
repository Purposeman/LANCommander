using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using LANCommander.Launcher.Data;
using LANCommander.Launcher.Services;
using LANCommander.Launcher.Services.Extensions;
using LANCommander.Launcher.ViewModels.Components;
using LANCommander.SDK.Abstractions;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Extensions;
using LANCommander.SDK.Models;
using LANCommander.SDK.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LANCommander.Launcher.Tests.Tests;

/// <summary>The game page's Install button is one and the same for every game, so it has to be free again once a game is queued.</summary>
public class InstallQueueButtonTests
{
    private static readonly Guid[] GameIds = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
    private static readonly Guid SharedId = Guid.NewGuid();

    private readonly TaskCompletionSource _firstDownload = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentQueue<string> _downloads = new();

    [AvaloniaFact]
    public async Task OtherGamesCanBeQueuedWhileOneInstallsAndAllAreInstalled()
    {
        var root = Directory.CreateTempSubdirectory("lc-queue-").FullName;
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        _ = Task.Run(() => ServeAsync(listener));

        await using var provider = BuildServices(root, port);

        using (var scope = provider.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<DbContext>();
            await context.Database.EnsureCreatedAsync();
            context.AddRange(GameIds.Select((id, i) => new Data.Models.Game { Id = id, Title = $"Game {i}" }));
            await context.SaveChangesAsync();
        }

        var queue = provider.GetRequiredService<InstallService>();
        var bar = new GameActionBarViewModel(provider);

        for (var i = 0; i < GameIds.Length; i++)
        {
            await bar.LoadFromLocalGameAsync(new Data.Models.Game { Id = GameIds[i], Title = $"Game {i}" });
            bar.IsInLibrary = true;

            Assert.True(bar.InstallCommand.CanExecute(null), $"Install is disabled for game {i}");

            // The first download is held back, so this only returns if the button doesn't wait for it
            await bar.InstallCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(20));

            await WaitForAsync(() => queue.Queue.Count(q => q.Id == SharedId) == i + 1);
        }

        Assert.Equal(GameIds, queue.Queue.Where(q => q.ItemType == InstallPlanItemType.Game).Select(q => q.Id));
        Assert.Single(queue.Queue, q => q.State);

        _firstDownload.SetResult();

        await WaitForAsync(() => queue.Queue.All(q => !q.State && q.Status != InstallStatus.Queued));

        Assert.All(queue.Queue, q => Assert.Equal(InstallStatus.Complete, q.Status));
        Assert.Equal(GameIds.Select(id => id.ToString()), _downloads.Distinct());

        using (var scope = provider.CreateScope())
            Assert.Equal(3, await scope.ServiceProvider.GetRequiredService<DbContext>().Set<Data.Models.Game>().CountAsync(g => g.Installed));

        for (var i = 0; i < GameIds.Length; i++)
            Assert.True(File.Exists(Path.Combine(root, "games", $"Game {i}", "game.txt")));

        Directory.Delete(root, true);
    }

    private static ServiceProvider BuildServices(string root, int port)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient();
        services.Configure<Settings.Settings>(s =>
        {
            s.Authentication.ServerAddress = new Uri($"http://127.0.0.1:{port}/");
            s.Games.InstallDirectories = [Path.Combine(root, "games")];
        });
        services.AddSingleton<IServerConfigurationRefresher, NoRefresh>();
        services.AddLANCommanderClient<Settings.Settings>();
        services.AddLANCommanderLauncher();
        services.AddSingleton<InstallService>();
        services.Replace(ServiceDescriptor.Singleton<ITokenProvider>(new SignedIn()));
        services.RemoveAll<DbContextOptions<DatabaseContext>>();
        services.RemoveAll<DbContextOptions>();
        services.AddDbContext<DbContext, DatabaseContext>(o => o.UseSqlite($"Data Source={Path.Combine(root, "test.db")};Pooling=False"));

        return services.BuildServiceProvider();
    }

    private async Task ServeAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); } catch { return; }

            _ = Task.Run(() => AnswerAsync(context));
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        var segments = context.Request.Url!.AbsolutePath.Trim('/').Split('/');
        byte[]? body = null;

        if (segments is ["api", "Games", var id, "Download"])
        {
            _downloads.Enqueue(id);

            if (id == GameIds[0].ToString())
                await _firstDownload.Task;

            body = Archive("game.txt");
        }
        else if (segments is ["api", "Redistributables", _, "Download"])
            body = Archive("shared.txt");
        else if (segments is ["api", "Games", _, "Addons" or "Tools"])
            body = "[]"u8.ToArray();
        else if (segments is ["api", "Games", _] or ["api", "Games", _, "Manifest"])
        {
            var index = Array.IndexOf(GameIds, Guid.Parse(segments[2]));
            var archive = new { Id = Guid.NewGuid(), Version = "1.0", CompressedSize = 200, UncompressedSize = 200, CreatedOn = new DateTime(2026, 1, 1) };

            body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Id = GameIds[index],
                Title = $"Game {index}",
                DirectoryName = $"Game {index}",
                Version = "1.0",
                Media = Array.Empty<object>(),
                Archives = new[] { archive },
                Redistributables = new[] { new { Id = SharedId, Name = "umu-launcher", Archives = new[] { archive }, Scripts = Array.Empty<object>() } },
            });
        }

        context.Response.StatusCode = body == null ? 404 : 200;
        context.Response.ContentType = segments.Last() == "Download" ? "application/octet-stream" : "application/json";
        context.Response.Close(body ?? [], false);
    }

    private static byte[] Archive(string file)
    {
        using var stream = new MemoryStream();

        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry(file).Open()))
            writer.Write("content");

        return stream.ToArray();
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400; i++)
        {
            try { if (condition()) return; }
            catch (InvalidOperationException) { }

            await Task.Delay(50);
        }

        Assert.True(condition());
    }

    private static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }

    private sealed class NoRefresh : IServerConfigurationRefresher
    {
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class SignedIn : ITokenProvider
    {
        public void SetToken(AuthToken token) { }
        public AuthToken GetToken() => new() { AccessToken = "token", Expiration = DateTime.UtcNow.AddHours(1) };
    }
}
