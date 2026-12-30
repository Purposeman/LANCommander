using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using System.Text.Json;
using LANCommander.Launcher.Data;
using LANCommander.Launcher.Models;
using LANCommander.Launcher.Services.Tests.Helpers;
using LANCommander.SDK;
using LANCommander.SDK.Abstractions;
using LANCommander.SDK.Enums;
using LANCommander.SDK.Factories;
using LANCommander.SDK.Helpers;
using LANCommander.SDK.Models;
using LANCommander.SDK.Plugins;
using LANCommander.SDK.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;
using Xunit;

namespace LANCommander.Launcher.Services.Tests.Tests;

/// <summary>
/// Several games can wait in the queue. Adding one while another installs has to return at once, keep what
/// each game needs apart although games share redistributables, and one game failing or being canceled must
/// not hold up the rest.
/// </summary>
public sealed class InstallServiceMultipleGamesTests : IDisposable
{
    private static readonly Guid FirstId = Guid.NewGuid();
    private static readonly Guid SecondId = Guid.NewGuid();
    private static readonly Guid ThirdId = Guid.NewGuid();
    private static readonly Guid SharedId = Guid.NewGuid();

    private readonly string _installRoot = Path.Combine(Path.GetTempPath(), $"lc-install-many-{Guid.NewGuid():N}");
    private readonly DbContextOptions _databaseOptions = new DbContextOptionsBuilder().UseInMemoryDatabase($"InstallServiceMany-{Guid.NewGuid()}").Options;
    private readonly CatalogHandler _server = new();
    private readonly HttpClient _httpClient;
    private readonly AuthenticationSession _session;
    private ServiceProvider? _services;

    public InstallServiceMultipleGamesTests()
    {
        Directory.CreateDirectory(_installRoot);

        using (var context = new DatabaseContext(NullLoggerFactory.Instance, _databaseOptions))
        {
            context.Games!.AddRange(GameFactory.Make("First", FirstId), GameFactory.Make("Second", SecondId), GameFactory.Make("Third", ThirdId));
            context.SaveChanges();
        }

        var settings = TestSettingsProvider.Create();
        settings.CurrentValue.Authentication.ServerAddress = new Uri("https://server.test");
        settings.CurrentValue.Authentication.Token = new AuthToken
        {
            AccessToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(expires: DateTime.UtcNow.AddHours(1))),
            RefreshToken = "refresh-token",
            Expiration = DateTime.UtcNow.AddHours(1),
        };
        settings.CurrentValue.Games.InstallDirectories = [_installRoot];

        var tokens = new Mock<ITokenProvider>();
        tokens.Setup(p => p.GetToken()).Returns(() => settings.CurrentValue.Authentication.Token);

        _httpClient = new HttpClient(_server);
        _session = new AuthenticationSession(tokens.Object, settings, NullLogger<AuthenticationSession>.Instance);

        Requests = new ApiRequestFactory(_httpClient, tokens.Object, settings, _session);
        Settings = settings;
    }

    private ApiRequestFactory Requests { get; }
    private ISettingsProvider Settings { get; }

    public void Dispose()
    {
        _services?.Dispose();
        _session.Dispose();
        _httpClient.Dispose();

        try { Directory.Delete(_installRoot, recursive: true); }
        catch (Exception) { }
    }

    [Fact]
    public async Task Games_can_be_added_while_another_installs_and_each_keeps_its_redistributables()
    {
        var subject = CreateSubject();
        var first = await StartFirstAsync(subject);

        await AddAsync(subject, SecondId);
        await AddAsync(subject, ThirdId);

        // Each game installs the shared redistributable into its own directory
        subject.Queue.Select(i => (i.Id, i.DependsOnId)).ShouldBe(
        [
            (FirstId, null), (SharedId, FirstId),
            (SecondId, null), (SharedId, SecondId),
            (ThirdId, null), (SharedId, ThirdId),
        ]);
        subject.Queue.Count(i => i.State).ShouldBe(1);

        first.SetResult();
        await WaitForAsync(() => IsSettled(subject));

        // The server has no archives, so none installs, but each was tried in turn and nothing is left waiting
        _server.Downloads.ShouldBe([FirstId, SecondId, ThirdId]);
    }

    [Fact]
    public async Task Canceling_a_waiting_game_takes_out_only_its_own_items()
    {
        var subject = CreateSubject();
        var first = await StartFirstAsync(subject);

        await AddAsync(subject, SecondId);
        await AddAsync(subject, ThirdId);
        await subject.CancelInstallAsync(SecondId);

        subject.Queue.Select(i => (i.Id, i.DependsOnId)).ShouldBe(
            [(FirstId, null), (SharedId, FirstId), (ThirdId, null), (SharedId, ThirdId)]);

        // The redistributable of the last game, not the first one with that id
        subject.Remove(SharedId, ThirdId);
        subject.Queue.Select(i => (i.Id, i.DependsOnId)).ShouldBe([(FirstId, null), (SharedId, FirstId), (ThirdId, null)]);

        first.SetResult();
        await WaitForAsync(() => IsSettled(subject));
    }

    [Fact]
    public async Task A_game_added_twice_is_queued_once()
    {
        var subject = CreateSubject();
        var first = await StartFirstAsync(subject);

        await AddAsync(subject, SecondId);
        await AddAsync(subject, SecondId);

        subject.Queue.Count(i => i.Id == SecondId).ShouldBe(1);
        subject.Queue.Count(i => i.DependsOnId == SecondId).ShouldBe(1);

        first.SetResult();
        await WaitForAsync(() => IsSettled(subject));
    }

    /// <summary>Adds the first game and leaves it installing until the returned source completes.</summary>
    private async Task<TaskCompletionSource> StartFirstAsync(InstallService subject)
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Its details are read twice to add it, then again as its install starts
        _server.HoldAfter(FirstId, 2, hold.Task);

        await AddAsync(subject, FirstId).WaitAsync(TimeSpan.FromSeconds(10));

        subject.Queue[0].State.ShouldBeTrue();

        return hold;
    }

    private async Task AddAsync(InstallService subject, Guid id)
    {
        await using var context = new DatabaseContext(NullLoggerFactory.Instance, _databaseOptions);

        await subject.Add((await context.Games!.FindAsync(id))!, waitForInstall: false);
    }

    private static bool IsSettled(InstallService subject)
        => subject.Queue.All(i => i.Status is InstallStatus.Failed or InstallStatus.Canceled or InstallStatus.Complete);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if (condition()) return; }
            catch (InvalidOperationException) { }

            await Task.Delay(50);
        }

        condition().ShouldBeTrue();
    }

    private InstallService CreateSubject()
    {
        // Each queue operation resolves its own GameService over its own context
        var services = new ServiceCollection();
        services.AddScoped(_ => new DatabaseContext(NullLoggerFactory.Instance, _databaseOptions));
        services.AddScoped(provider => new GameService(
            provider.GetRequiredService<DatabaseContext>(), NullLogger<GameService>.Instance,
            null!, null!, null!, null!, null!, null!, null!, null!, null!));
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var eventBus = new PluginEventBus(NullLogger<PluginEventBus>.Instance);
        var connection = new Mock<IConnectionClient>();
        connection.Setup(c => c.IsConnected()).Returns(true);

        var toolClient = new ToolClient(NullLogger<ToolClient>.Instance, Settings, Requests, null!);
        var redistributableClient = new RedistributableClient(NullLogger<RedistributableClient>.Instance, Settings, Requests, null!, null!);
        var gameClient = new GameClient(
            NullLogger<GameClient>.Instance, Requests, null!, null!, Settings, connection.Object,
            redistributableClient, null!, null!, null!, toolClient, eventBus, []);

        var subject = new InstallService(
            NullLogger<InstallService>.Instance, _services.GetRequiredService<IServiceScopeFactory>(), gameClient,
            redistributableClient, toolClient, null!, eventBus);

        return subject;
    }

    /// <summary>Answers <c>/api/Games/{id}</c>; everything else is not found.</summary>
    private sealed class CatalogHandler : HttpMessageHandler
    {
        private readonly Dictionary<Guid, Game> _games = new[] { (FirstId, "First"), (SecondId, "Second"), (ThirdId, "Third") }
            .ToDictionary(g => g.Item1, g => new Game
            {
                Id = g.Item1,
                Title = g.Item2,
                Type = GameType.MainGame,
                Redistributables = [new Redistributable { Id = SharedId, Name = "umu-launcher" }],
            });

        private (Guid Id, int Requests, Task Until) _hold;

        /// <summary>The games whose files were asked for, in order</summary>
        public List<Guid> Downloads { get; } = [];

        public void HoldAfter(Guid id, int requests, Task until) => _hold = (id, requests, until);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var segments = request.RequestUri!.AbsolutePath.Trim('/').Split('/');

            if (segments is ["api", "Games", var downloaded, "Download"])
                Downloads.Add(Guid.Parse(downloaded));

            if (segments is not ["api", "Games", var id] || !Guid.TryParse(id, out var gameId) || !_games.TryGetValue(gameId, out var game))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (_hold.Until != null && gameId == _hold.Id && _hold.Requests-- <= 0)
                await _hold.Until;

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(game), Encoding.UTF8, "application/json"),
            };
        }
    }
}
