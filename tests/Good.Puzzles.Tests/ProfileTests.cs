using System.Text;
using System.Text.Json.Nodes;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;
using Microsoft.Extensions.Time.Testing;

namespace Good.Puzzles.Tests;

public sealed class ProfileTests : IDisposable
{
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void The_frozen_examples_are_read_and_written_back_without_loss()
    {
        foreach (var name in new[] { "sliding-attempt", "jigsaw-attempt" })
        {
            var attempt = ProfileJson.ParseAttempt(Fixture(name));
            Assert.False(attempt.IsCompleted);
        }

        var profile = ProfileJson.Parse(Fixture("profile"));
        Assert.Equal((3, 2, 2), (profile.Revision, profile.Attempts.Length, profile.Attempts[1].MoveCount));
        Assert.Equal([0, 1], profile.Attempts[1].Jigsaw!.Groups[0].Members);
        var expected = JsonNode.Parse(Fixture("profile"))!;
        var written = JsonNode.Parse(ProfileJson.Write(profile))!;
        // Saves always contain the cuts, which the example leaves to the generator.
        Assert.Equal(4, written["attempts"]![1]!["jigsaw"]!["canonicalEdges"]!.AsArray().Count);
        written["attempts"]![1]!["jigsaw"]!.AsObject().Remove("canonicalEdges");
        Assert.True(JsonNode.DeepEquals(expected, written));
    }

    [Theory]
    [InlineData(Difficulty.Beginner)]
    [InlineData(Difficulty.Medium)]
    [InlineData(Difficulty.Master)]
    public void Everything_survives_saving(Difficulty difficulty)
    {
        var profile = new Profile { Preferences = new PlayerPreferences { Mat = Mat.HighContrast, JigsawBoardAssist = Choice.Off, Sound = false } }
            .Start(TestData.Numbers(difficulty)).Start(TestData.Picture(difficulty)).Start(TestData.Pieces(difficulty, rotation: true));
        profile = profile with { Attempts = [.. profile.Attempts.Select(a => a with { BoardCamera = new Camera(0.1, -1.0 / 3, 2.5) })] };
        foreach (var attempt in profile.Attempts)
        {
            profile = profile.Advance(TestData.Step(attempt), TestData.Start.AddSeconds(1.2345678));
        }

        profile = profile.Advance(TestData.Solve(profile.Attempts[0]), TestData.Start.AddDays(1));
        var bytes = ProfileJson.Write(profile);
        var read = ProfileJson.Parse(bytes);
        Assert.Equal(bytes, ProfileJson.Write(read));
        Assert.Equal(profile.Attempts[2].Jigsaw!.Groups.Select(g => (g.Id, g.Q, g.Offset, g.Z)), read.Attempts[2].Jigsaw!.Groups.Select(g => (g.Id, g.Q, g.Offset, g.Z)));
        Assert.Equal(profile.Attempts[2].Jigsaw!.Geometry.Cuts.SelectMany(c => c.Segments), read.Attempts[2].Jigsaw!.Geometry.Cuts.SelectMany(c => c.Segments));
        Assert.Equal(profile.Attempts[1].BoardCamera, read.Attempts[1].BoardCamera);
        Assert.Equal(profile.Preferences, read.Preferences);
        Assert.Equal(profile.Records, read.Records);
    }

    [Fact]
    public void A_move_never_undoes_where_the_player_looked()
    {
        var shown = TestData.Pieces();
        var (board, preview) = (new Camera(0.2, 0.3, 2), new Camera(0.6, 0.6, 3));
        var profile = new Profile { Attempts = [shown with { BoardCamera = board, PreviewCamera = preview }] };
        var next = profile.Advance(TestData.Step(shown), TestData.Start.AddSeconds(1)).Attempts[0];
        Assert.Equal((board, preview, 1), (next.BoardCamera, next.PreviewCamera, next.Revision));
    }

    [Theory]
    [InlineData("$.attempts[0].sliding.permutation[0]", "2")]
    [InlineData("$.attempts[0].sliding.permutation[0]", "1.5")]
    [InlineData("$.attempts[0].sliding.permutation", "[2,1,3,4,5,6,7,0,8]")]
    [InlineData("$.attempts[0].status", "\"completed\"")]
    [InlineData("$.attempts[0].rows", "4")]
    [InlineData("$.attempts[0].content", "null")]
    [InlineData("$.attempts[0].content.sha256", "\"ABC\"")]
    [InlineData("$.attempts[0].content.version", "\"1.0\"")]
    [InlineData("$.attempts[0].moveCount", "-1")]
    [InlineData("$.attempts[0].boardCamera.zoom", "0")]
    [InlineData("$.attempts[0].boardCamera.centerX", "1e300")]
    [InlineData("$.attempts[0].rotationEnabled", "true")]
    [InlineData("$.attempts[0].updatedUtc", "\"2026-12-23T00:00:00Z\"")]
    [InlineData("$.attempts[0].attemptId", "\"22222222-2222-4222-8222-222222222222\"")]
    [InlineData("$.attempts[0].extra", "1")]
    [InlineData("$.attempts[1].jigsaw.groups[0].members", "[0]")]
    [InlineData("$.attempts[1].jigsaw.groups[0].members", "[0,3]")]
    [InlineData("$.attempts[1].jigsaw.groups[0].members", "[1,0]")]
    [InlineData("$.attempts[1].jigsaw.groups[0].id", "1")]
    [InlineData("$.attempts[1].jigsaw.groups[0].q", "1")]
    [InlineData("$.attempts[1].jigsaw.groups[1].tx", "0.1")]
    [InlineData("$.attempts[1].jigsaw.groups[2].tx", "17")]
    [InlineData("$.attempts[1].jigsaw.workspace", "[0.5,0,1,1]")]
    [InlineData("$.attempts[1].jigsaw.canonicalEdges", "[]")]
    [InlineData("$.equippedFrameId", "\"first-jigsaw\"")]
    [InlineData("$.pendingRewardIds", "[\"first-jigsaw\"]")]
    [InlineData("$.preferences.mat", "\"wood\"")]
    [InlineData("$.preferences.mat", "\"HighContrast\"")]
    [InlineData("$.revision", "\"3\"")]
    public void Impossible_saves_are_refused(string path, string value)
    {
        var root = JsonNode.Parse(Fixture("profile"))!;
        Set(root, path, JsonNode.Parse(value));
        var error = Assert.ThrowsAny<InvalidDataFormatException>(() => ProfileJson.Parse(Encoding.UTF8.GetBytes(root.ToJsonString())));
        Assert.IsNotType<UnsupportedVersionException>(error);
    }

    [Fact]
    public void Newer_repeated_and_broken_files_are_refused()
    {
        var text = Encoding.UTF8.GetString(Fixture("profile"));
        Assert.Throws<UnsupportedVersionException>(() => ProfileJson.Parse("{\"schemaVersion\":2,\"new\":[]}"u8.ToArray()));
        Assert.ThrowsAny<InvalidDataFormatException>(() => ProfileJson.Parse(Encoding.UTF8.GetBytes(text.Replace("\"revision\": 3", "\"revision\": 3, \"revision\": 4", StringComparison.Ordinal))));
        Assert.ThrowsAny<InvalidDataFormatException>(() => ProfileJson.Parse(Encoding.UTF8.GetBytes(text[..^20])));
        Assert.ThrowsAny<InvalidDataFormatException>(() => ProfileJson.Parse(ReadOnlyMemory<byte>.Empty));
    }

    [Fact]
    public void A_solved_puzzle_counts_exactly_once_and_replays_keep_the_result()
    {
        var first = TestData.Pieces();
        var profile = new Profile().Start(first);
        var solved = TestData.Solve(first);
        profile = profile.Advance(solved, TestData.Start.AddMinutes(1));
        var again = profile.Advance(solved, TestData.Start.AddMinutes(2));
        Assert.Same(profile, again);
        var record = Assert.Single(profile.Records);
        Assert.Equal((1, first.Id, 1), (record.Count, record.LastAttempt, record.BestMoves));
        Assert.Equal([Rewards.FirstJigsaw], profile.PendingRewards);
        Assert.Null(profile.ToContinue);
        profile.Validate();

        var second = TestData.Pieces();
        profile = profile.Start(second);
        Assert.Equal(second.Id, Assert.Single(profile.Attempts).Id);
        Assert.Single(profile.Records);
        profile = profile.Advance(TestData.Solve(TestData.Step(second)) with { MoveCount = 40 }, TestData.Start.AddMinutes(3));
        Assert.Equal((2, second.Id, 1), (profile.Records[0].Count, profile.Records[0].LastAttempt, profile.Records[0].BestMoves));
        Assert.Equal([Rewards.FirstJigsaw], profile.EarnedFrames);
        profile.Validate();
    }

    [Fact]
    public void Frames_need_the_right_puzzles_and_survive_clearing_results()
    {
        var profile = new Profile();
        for (var i = 0; i < 10; i++)
        {
            Assert.DoesNotContain(Rewards.TenPictures, profile.EarnedFrames);
            var picture = TestData.Picture(content: TestData.Picture(i));
            profile = profile.Start(picture).Advance(TestData.Solve(picture), TestData.Start);
        }

        Assert.Equal([Rewards.FirstSliding, Rewards.TenPictures], profile.EarnedFrames);
        var newer = TestData.Pieces(content: TestData.Picture(3) with { Version = "2.0.0" });
        profile = profile.Start(newer).Advance(TestData.Solve(newer), TestData.Start);
        Assert.Equal([Rewards.FirstSliding, Rewards.TenPictures, Rewards.FirstJigsaw, Rewards.BothWays], profile.EarnedFrames);
        profile = profile.Equip(Rewards.BothWays).ClearRecords();
        Assert.Empty(profile.Records);
        Assert.Equal(4, profile.EarnedFrames.Length);
        Assert.Equal(Rewards.BothWays, profile.EquippedFrame);
        profile.Validate();
        Assert.Same(profile, profile.Equip("unknown"));
        Assert.Empty(profile.Reset().EarnedFrames);
    }

    [Fact]
    public void Each_configuration_has_its_own_unfinished_attempt()
    {
        var profile = new Profile().Start(TestData.Pieces()).Start(TestData.Pieces(rotation: true)).Start(TestData.Pieces(Difficulty.Medium)).Start(TestData.Picture()).Start(TestData.Numbers());
        Assert.Equal(5, profile.Attempts.Length);
        profile.Validate();
        Assert.Equal(5, profile.Start(TestData.Numbers()).Attempts.Length);
        Assert.Equal(4, profile.Discard(profile.Attempts[0].Id).Attempts.Length);
    }

    [Fact]
    public void A_write_that_fails_or_stops_anywhere_keeps_a_complete_save()
    {
        foreach (var stops in new[] { false, true })
        {
            foreach (var written in new[] { 0, 0.5, 1 })
            {
                for (var step = 0; step < 4; step++)
                {
                    var folder = _folder.File($"{stops}-{written}-{step}");
                    new ProfileStore(folder).Save(new Profile { Revision = 1 });
                    new ProfileStore(folder).Save(new Profile { Revision = 2 });
                    var store = new ProfileStore(folder, new FaultFiles { Before = step, Stops = stops, Written = written });
                    Assert.ThrowsAny<Exception>(() => store.Save(new Profile { Revision = 3 }));
                    var loaded = new ProfileStore(folder).Load();
                    Assert.Equal(LoadKind.Current, loaded.Kind);
                    Assert.Equal(step == 3 ? 3 : 2, loaded.Profile.Revision);
                    new ProfileStore(folder).Save(loaded.Profile with { Revision = 9 });
                    Assert.Equal(9, new ProfileStore(folder).Load().Profile.Revision);
                }
            }
        }
    }

    [Fact]
    public void Damaged_and_newer_saves_are_kept()
    {
        var store = new ProfileStore(_folder.Path);
        store.Save(new Profile { Revision = 1 });
        store.Save(new Profile { Revision = 2 });
        File.WriteAllText(_folder.File("profile.json"), "damaged");
        var recovered = store.Load();
        Assert.Equal((LoadKind.Recovered, 1), (recovered.Kind, recovered.Profile.Revision));
        Assert.Equal("damaged", File.ReadAllText(Assert.Single(Directory.GetFiles(_folder.File("recovery")))));

        File.WriteAllText(_folder.File("profile.json"), "damaged");
        File.WriteAllText(_folder.File("profile.json.bak"), "too");
        Assert.Equal(LoadProblem.Damaged, Assert.Throws<StateLoadException>(() => store.Load()).Problem);
        Assert.Equal("too", File.ReadAllText(_folder.File("profile.json.bak")));

        const string Newer = "{\"schemaVersion\":7}";
        File.WriteAllText(_folder.File("profile.json"), Newer);
        Assert.Equal(LoadProblem.NewerVersion, Assert.Throws<StateLoadException>(() => store.Load()).Problem);
        Assert.Equal(Newer, File.ReadAllText(_folder.File("profile.json")));
    }

    [Fact]
    public async Task Quick_changes_are_written_together_and_a_result_at_once()
    {
        var time = new FakeTimeProvider(TestData.Start);
        var files = new FaultFiles();
        var writes = 0;
        files.Writing = () => Interlocked.Increment(ref writes);
        using var game = await PlayerGame.OpenAsync(new ProfileStore(_folder.Path, files), time);
        Assert.Equal((LoadKind.New, 1), (game.Kind, writes));
        var attempt = TestData.Numbers();
        Assert.True(game.Change(p => p.Start(attempt)));
        for (var i = 0; i < 10; i++)
        {
            Assert.True(game.Advance(TestData.Step(game.Profile.Attempts[0])));
        }

        Assert.Equal(1, writes);
        time.Advance(PlayerGame.SaveDelay);
        await UntilAsync(() => game.IsSaved);
        Assert.Equal(2, writes);

        // Looking around waits for the checkpoint.
        game.Look(attempt.Id, new Camera(0, 0, 2), null);
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.False(game.IsSaved);
        time.Advance(PlayerGame.Checkpoint);
        await UntilAsync(() => game.IsSaved);
        Assert.Equal(3, writes);

        game.Advance(TestData.Solve(game.Profile.Attempts[0]));
        await UntilAsync(() => game.IsSaved);
        Assert.Single(new ProfileStore(_folder.Path).Load().Profile.Records);
        await game.CloseAsync();
        Assert.False(game.Change(p => p.Reset()));
    }

    [Fact]
    public async Task A_full_disk_stops_input_until_saving_works_again()
    {
        var files = new FaultFiles();
        using var game = await PlayerGame.OpenAsync(new ProfileStore(_folder.Path, files), new FakeTimeProvider(TestData.Start));
        game.Change(p => p.Start(TestData.Numbers()));
        files.Before = files.Changes;
        await Assert.ThrowsAsync<IOException>(game.FlushAsync);
        Assert.True(game.SaveFailed);
        Assert.False(game.Change(p => p.Reset()));
        files.Before = null;
        await game.FlushAsync();
        Assert.True(game.AcceptsInput);
        Assert.Single(new ProfileStore(_folder.Path).Load().Profile.Attempts);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 500, "It did not happen in time.");
            await Task.Delay(10);
        }
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(TestData.Repository, "fixtures", name + ".json"));

    private static void Set(JsonNode root, string path, JsonNode? value)
    {
        var parts = path[2..].Replace("[", ".", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal).Split('.');
        var node = parts[..^1].Aggregate(root, (n, p) => int.TryParse(p, out var i) ? n[i]! : n[p]!);
        if (int.TryParse(parts[^1], out var index))
        {
            node[index] = value;
        }
        else
        {
            node[parts[^1]] = value;
        }
    }
}
