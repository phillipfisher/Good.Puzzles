using Good.Family.Client;
using Good.Family.Core;
using Good.Family.Storage;
using Good.Puzzles.Core;
using Good.Puzzles.Play;
using Microsoft.Extensions.Time.Testing;

namespace Good.Puzzles.Tests;

/// <summary>Good Puzzles' host with the real Good Family client and a real family database in a throwaway folder.</summary>
public sealed class FamilyTests : IAsyncDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new(TestData.Start);
    private readonly SqliteFamilyStore _family;
    private readonly List<FamilyClient> _clients = [];
    private readonly FaultFiles _files = new();
    private bool _installed = true;

    public FamilyTests() => _family = new SqliteFamilyStore(_folder.File("family.db"), _time);

    private string Root => _folder.File("game");

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
        {
            await client.DisposeAsync();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _folder.Dispose();
    }

    [Fact]
    public async Task The_default_player_plays_and_continues_after_a_restart()
    {
        var (client, host) = await LaunchAsync();
        Assert.Equal(FamilyClientState.Playing, client.State);
        PlayOne(host);
        await client.OnBackgroundAsync();
        (client, host) = await LaunchAsync();
        Assert.Equal(1, host.Game!.Profile.ToContinue!.MoveCount);
        Assert.True(Directory.Exists(FolderOf(client.CurrentProfile!.Id)));
    }

    [Fact]
    public async Task Players_have_separate_saves_and_looking_creates_nothing()
    {
        var ada = await AddAsync("Ada");
        var ben = await AddAsync("Ben");
        var (client, host) = await LaunchAsync();
        await client.SelectAsync(ada);
        PlayOne(host);
        Assert.Equal(2, (await client.GetPickerAsync())!.Cards.Count);
        Assert.False(Directory.Exists(FolderOf(ben)));
        var before = host.Game!;
        await client.SwitchPlayerAsync();
        Assert.Null(host.Game);
        await client.SelectAsync(ben);
        Assert.Null(host.Game!.Profile.ToContinue);
        // A late move of the previous player reaches nobody.
        Assert.False(before.Advance(TestData.Step(before.Profile.Attempts[0])));
        await client.SwitchPlayerAsync();
        await client.SelectAsync(ada);
        Assert.Equal(1, host.Game!.Profile.ToContinue!.MoveCount);
        Assert.Contains(TestData.Village, host.ReadProtected()!.Unfinished);
    }

    [Fact]
    public async Task Blocked_exhausted_and_protected_players_never_open_a_save()
    {
        var blocked = await AddAsync("Blocked", blocked: true);
        var empty = await AddAsync("Empty", minutes: 0);
        var locked = await AddAsync("Locked", pin: "1234");
        var (client, host) = await LaunchAsync();
        Assert.Equal(SelectOutcome.Blocked, (await client.SelectAsync(blocked)).Outcome);
        Assert.Equal(SelectOutcome.TimeExhausted, (await client.SelectAsync(empty)).Outcome);
        Assert.Equal(SelectOutcome.NeedsPin, (await client.SelectAsync(locked)).Outcome);
        Assert.NotEqual(SelectOutcome.Started, (await client.SelectWithPinAsync(locked, "9999")).Outcome);
        Assert.Null(host.Game);
        Assert.False(Directory.Exists(Path.Combine(Root, "players")));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(SelectOutcome.Started, (await client.SelectWithPinAsync(locked, "1234")).Outcome);
        Assert.NotNull(host.Game);
    }

    [Fact]
    public async Task Running_out_of_time_saves_the_last_move_and_stops()
    {
        var id = await AddAsync("Ada", minutes: 10);
        var (client, host) = await LaunchAsync();
        await client.SelectAsync(id);
        await client.OnForegroundAsync();
        var game = host.Game!;
        PlayOne(host);
        await PassTimeAsync(client, TimeSpan.FromMinutes(11));
        Assert.Equal(FamilyClientState.SelectingProfile, client.State);
        Assert.Equal(SessionEndReason.TimeExpired, client.LastEndReason);
        Assert.Null(host.Game);
        Assert.True(game.IsClosed);
        Assert.Equal(SelectOutcome.TimeExhausted, (await client.SelectAsync(id)).Outcome);
        Assert.Equal(1, new ProfileStore(FolderOf(id)).Load().Profile.Attempts[0].MoveCount);
    }

    [Fact]
    public async Task A_failed_save_blocks_play_until_the_retry_works()
    {
        var id = await AddAsync("Ada");
        await AddAsync("Ben");
        var (client, host) = await LaunchAsync();
        await client.SelectAsync(id);
        PlayOne(host);
        _files.Before = _files.Changes;
        await client.SwitchPlayerAsync();
        Assert.Equal(FamilyClientState.SaveFailed, client.State);
        await client.RetryAsync();
        Assert.Equal(FamilyClientState.SaveFailed, client.State);
        _files.Before = null;
        await client.RetryAsync();
        Assert.Equal(FamilyClientState.SelectingProfile, client.State);
        Assert.Equal(1, new ProfileStore(FolderOf(id)).Load().Profile.Attempts[0].MoveCount);
    }

    [Fact]
    public async Task A_damaged_save_keeps_the_player_on_the_picker_and_all_pictures()
    {
        var id = await AddAsync("Ada");
        await AddAsync("Ben");
        Directory.CreateDirectory(FolderOf(id));
        var file = Path.Combine(FolderOf(id), "profile.json");
        await File.WriteAllTextAsync(file, "damaged");
        var (client, host) = await LaunchAsync();
        Assert.Equal(SelectOutcome.LoadFailed, (await client.SelectAsync(id)).Outcome);
        Assert.Null(host.Game);
        Assert.Equal(LoadProblem.Damaged, host.Reported);
        Assert.Equal("damaged", await File.ReadAllTextAsync(file));
        Assert.Null(host.ReadProtected());
    }

    [Fact]
    public async Task Removing_and_restoring_a_player_reconnects_the_save()
    {
        var id = await AddAsync("Ada");
        await AddAsync("Ben");
        var (client, host) = await LaunchAsync();
        await client.SelectAsync(id);
        PlayOne(host);
        await _family.SetArchivedAsync(id, true);
        await PassTimeAsync(client, TimeSpan.FromSeconds(3));
        Assert.Null(host.Game);
        Assert.Equal(SessionEndReason.ProfileRemoved, client.LastEndReason);
        await _family.SetArchivedAsync(id, false);
        await client.SelectAsync(id);
        Assert.Equal(1, host.Game!.Profile.ToContinue!.MoveCount);
    }

    [Fact]
    public async Task Installing_Good_Family_moves_the_local_save_to_the_default_player()
    {
        var saved = await PlayStandaloneAsync();
        _installed = true;
        var (client, host) = await LaunchAsync();
        Assert.Equal(FamilyClientState.Playing, client.State);
        Assert.Equal(ProfileJson.Write(saved), ProfileJson.Write(host.Game!.Profile));
    }

    [Theory]
    [InlineData(MigrationResolution.KeepTarget)]
    [InlineData(MigrationResolution.UseSource)]
    public async Task Two_saves_are_a_choice_and_both_are_kept(MigrationResolution choice)
    {
        var local = await PlayStandaloneAsync();
        _installed = true;
        var target = (await _family.EnsureDefaultProfileAsync("good-puzzles")).DefaultProfileId!.Value;
        var shared = new Profile { Revision = 1 }.Start(TestData.Pieces(Difficulty.Hard));
        new ProfileStore(FolderOf(target)).Save(shared);
        var (client, host) = await LaunchAsync();
        Assert.Equal(FamilyClientState.MigrationConflict, client.State);
        Assert.Null(host.Game);
        await client.ResolveMigrationAsync(choice);
        Assert.Equal(FamilyClientState.Playing, client.State);
        Assert.Equal(ProfileJson.Write(choice == MigrationResolution.UseSource ? local : shared), ProfileJson.Write(host.Game!.Profile));
        Assert.Single(Directory.GetDirectories(Path.Combine(Root, "kept")));
    }

    private static void PlayOne(TestHost host)
    {
        var attempt = TestData.Pieces();
        Assert.True(host.Game!.Change(p => p.Start(attempt)));
        Assert.True(host.Game.Advance(TestData.Step(attempt)));
    }

    private async Task<Profile> PlayStandaloneAsync()
    {
        _installed = false;
        var (client, host) = await LaunchAsync();
        Assert.Equal(StoreMode.Standalone, client.Mode);
        PlayOne(host);
        var profile = host.Game!.Profile;
        await client.OnBackgroundAsync();
        return profile;
    }

    private string FolderOf(Guid id) => Path.Combine(Root, "players", id.ToString("D"));

    private async Task<(FamilyClient Client, TestHost Host)> LaunchAsync()
    {
        var host = new TestHost(Root, _time, _files);
        var client = new FamilyClient(new FamilyClientOptions("good-puzzles", _folder.File("client.json")) { AutomaticCheckpoints = false }, new Locator(this), host, new DirectDispatcher(), _time);
        _clients.Add(client);
        await client.InitializeAsync();
        return (client, host);
    }

    private async Task PassTimeAsync(FamilyClient client, TimeSpan time)
    {
        for (var passed = TimeSpan.Zero; passed < time; passed += TimeSpan.FromSeconds(30))
        {
            _time.Advance(TimeSpan.FromSeconds(30));
            await client.CheckpointAsync();
        }
    }

    private Task<Guid> AddAsync(string name, string? pin = null, int? minutes = null, bool blocked = false) => _family.CreateProfileAsync(ProfileEdit.CreateNew(name) with
    {
        Pin = pin,
        Combined = new WeeklyAllowance(minutes is { } m ? TimeSpan.FromMinutes(m) : null, null),
        Games = blocked ? new Dictionary<string, GamePolicy> { ["good-puzzles"] = new(true, WeeklyAllowance.Unlimited) } : new Dictionary<string, GamePolicy>(),
    });

    private sealed class TestHost(string root, TimeProvider time, IStateFiles files) : PlayerHost(root, time, files)
    {
        public LoadProblem? Reported { get; private set; }

        protected override void OnLoadFailed(LoadProblem problem) => Reported = problem;
    }

    private sealed class Locator(FamilyTests test) : IFamilyStoreLocator
    {
        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public Task<IFamilyClientStore?> LocateAsync(CancellationToken cancellationToken) => Task.FromResult<IFamilyClientStore?>(test._installed ? test._family : null);
    }
}
