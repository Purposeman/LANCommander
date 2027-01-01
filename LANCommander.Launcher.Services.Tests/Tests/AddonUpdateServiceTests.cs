using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using System.Text.Json;
using LANCommander.Launcher.Data;
using LANCommander.Launcher.Services.Tests.Helpers;
using LANCommander.SDK;
using LANCommander.SDK.Abstractions;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Factories;
using LANCommander.SDK.Models;
using LANCommander.SDK.Plugins;
using LANCommander.SDK.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;
using Xunit;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// An installed mod has an update when the server's newest archive of it has another version than the one
/// it was installed from. Mods that aren't installed, and games that don't take updates, have none.
/// </summary>
public sealed class AddonUpdateServiceTests : IDisposable
{
    private static readonly Guid GameId = Guid.NewGuid();
    private static readonly Guid RecompId = Guid.NewGuid();
    private static readonly Guid MusicId = Guid.NewGuid();
    private static readonly Guid UninstalledId = Guid.NewGuid();

    private readonly DbContextOptions _databaseOptions = new DbContextOptionsBuilder().UseInMemoryDatabase($"AddonUpdates-{Guid.NewGuid()}").Options;
    private readonly AddonHandler _server = new();
    private readonly HttpClient _httpClient;
    private readonly AuthenticationSession _session;
    private readonly ApiRequestFactory _requests;
    private readonly ISettingsProvider _settings;

    public AddonUpdateServiceTests()
    {
        var settings = TestSettingsProvider.Create();
        settings.CurrentValue.Authentication.ServerAddress = new Uri("https://server.test");
        settings.CurrentValue.Authentication.Token = new AuthToken
        {
            AccessToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(expires: DateTime.UtcNow.AddHours(1))),
            RefreshToken = "refresh-token",
            Expiration = DateTime.UtcNow.AddHours(1),
        };

        var tokens = new Mock<ITokenProvider>();
        tokens.Setup(p => p.GetToken()).Returns(() => settings.CurrentValue.Authentication.Token);

        _httpClient = new HttpClient(_server);
        _session = new AuthenticationSession(tokens.Object, settings, NullLogger<AuthenticationSession>.Instance);
        _requests = new ApiRequestFactory(_httpClient, tokens.Object, settings, _session);
        _settings = settings;
    }

    public void Dispose()
    {
        _session.Dispose();
        _httpClient.Dispose();
    }

    [Fact]
    public async Task A_mod_whose_newest_archive_has_another_version_has_an_update()
    {
        await SeedAsync(recompVersion: "0.3", musicVersion: "1.0");
        _server.Addons = [Addon(RecompId, "POD Gold (Rust)", "0.3", "0.4"), Addon(MusicId, "Music", "1.0"), Addon(UninstalledId, "Other", "2.0")];

        var updates = await CheckAsync();

        updates.Any.ShouldBeTrue();
        updates.Outdated.Select(a => a.Id).ShouldBe([RecompId]);
        updates.Installed.Select(a => a.Id).ShouldBe([RecompId, MusicId], ignoreOrder: true);
    }

    [Fact]
    public async Task Mods_on_the_newest_archive_have_no_update()
    {
        await SeedAsync(recompVersion: "0.4", musicVersion: "1.0");
        _server.Addons = [Addon(RecompId, "POD Gold (Rust)", "0.3", "0.4"), Addon(MusicId, "Music", "1.0")];

        (await CheckAsync()).Any.ShouldBeFalse();
    }

    [Fact]
    public async Task A_game_with_automatic_updates_off_keeps_its_mods()
    {
        await SeedAsync(recompVersion: "0.3", musicVersion: "1.0", autoUpdate: false);
        _server.Addons = [Addon(RecompId, "POD Gold (Rust)", "0.3", "0.4")];

        (await CheckAsync()).Any.ShouldBeFalse();
        _server.AddonRequests.ShouldBe(0);
    }

    [Fact]
    public async Task A_mod_without_archive_versions_has_no_update()
    {
        await SeedAsync(recompVersion: null, musicVersion: "1.0");
        _server.Addons = [Addon(RecompId, "POD Gold (Rust)", [null])];

        (await CheckAsync()).Any.ShouldBeFalse();
    }

    private async Task<AddonUpdates> CheckAsync()
    {
        await using var context = new DatabaseContext(NullLoggerFactory.Instance, _databaseOptions);

        var gameService = new GameService(context, NullLogger<GameService>.Instance,
            null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var toolService = new ToolService(NullLogger<ToolService>.Instance, context);

        var connection = new Mock<IConnectionClient>();
        connection.Setup(c => c.IsConnected()).Returns(true);

        var eventBus = new PluginEventBus(NullLogger<PluginEventBus>.Instance);
        var toolClient = new ToolClient(NullLogger<ToolClient>.Instance, _settings, _requests, null!);
        var redistributableClient = new RedistributableClient(NullLogger<RedistributableClient>.Instance, _settings, _requests, null!, null!);
        var gameClient = new GameClient(
            NullLogger<GameClient>.Instance, _requests, null!, null!, _settings, connection.Object,
            redistributableClient, null!, null!, null!, toolClient, eventBus, []);

        var subject = new AddonUpdateService(NullLogger<AddonUpdateService>.Instance, gameService, toolService, gameClient, null!);

        var game = (await context.Games!.FindAsync(GameId))!;

        return await subject.CheckAsync(game);
    }

    private async Task SeedAsync(string? recompVersion, string? musicVersion, bool autoUpdate = true)
    {
        await using var context = new DatabaseContext(NullLoggerFactory.Instance, _databaseOptions);

        var game = GameFactory.Make("POD Gold", GameId, installed: true);
        game.InstallDirectory = Path.Combine(Path.GetTempPath(), "POD Gold");
        game.AutoUpdate = autoUpdate;

        var recomp = GameFactory.Make("POD Gold (Rust)", RecompId, installed: true, type: GameType.Mod, showInLibrary: false);
        recomp.InstalledVersion = recompVersion;

        var music = GameFactory.Make("Music", MusicId, installed: true, type: GameType.Mod, showInLibrary: false);
        music.InstalledVersion = musicVersion;

        var uninstalled = GameFactory.Make("Other", UninstalledId, type: GameType.Mod, showInLibrary: false);

        context.Games!.AddRange(game, recomp, music, uninstalled);
        await context.SaveChangesAsync();
    }

    private static Game Addon(Guid id, string title, params string?[] versions) => new()
    {
        Id = id,
        Title = title,
        Type = GameType.Mod,
        BaseGameId = GameId,
        Archives = versions
            .Select((version, i) => new Archive { Id = Guid.NewGuid(), Version = version, CreatedOn = new DateTime(2026, 1, 1).AddDays(i) })
            .ToList(),
    };

    /// <summary>Answers a game's addons and tools; everything else is not found</summary>
    private sealed class AddonHandler : HttpMessageHandler
    {
        public Game[] Addons { get; set; } = [];

        public int AddonRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var segments = request.RequestUri!.AbsolutePath.Trim('/').Split('/');

            object? body = segments switch
            {
                ["api", "Games", _, "Addons"] => Addons,
                ["api", "Games", _, "Tools"] => Array.Empty<Tool>(),
                _ => null,
            };

            if (segments is ["api", "Games", _, "Addons"])
                AddonRequests++;

            return Task.FromResult(body == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
                });
        }
    }
}
