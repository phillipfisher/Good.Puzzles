using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using Good.Puzzles.Core;

namespace Good.Puzzles.Tests;

public sealed class JigsawTests
{
    private const double Snap = 0.02;

    public static TheoryData<Difficulty> All => [.. Enum.GetValues<Difficulty>()];

    [Theory]
    [MemberData(nameof(All))]
    public void Cuts_are_shared_exactly_and_stay_inside_their_limits(Difficulty difficulty)
    {
        var preset = Preset.Of(difficulty);
        for (var seed = 0UL; seed < 50; seed++)
        {
            var geometry = JigsawGeometry.Generate(preset.JigsawRows, preset.JigsawColumns, seed);
            Assert.Equal(JigsawGeometry.CutCount(preset.JigsawRows, preset.JigsawColumns), geometry.Cuts.Length);
            Assert.Equal(geometry.Cuts.Length, Enumerable.Range(0, geometry.Cuts.Length).Select(i => JigsawGeometry.IdOf(geometry.Rows, geometry.Columns, i)).Distinct().Count());
            foreach (var cut in geometry.Cuts)
            {
                Assert.Equal(8, cut.Segments.Length);
                var twice = cut.Reverse().Reverse();
                Assert.Equal(cut.Start, twice.Start);
                Assert.Equal(cut.Segments, twice.Segments);
                Assert.All(cut.Segments, s => Assert.Equal(s.End, new Vector(Math.Round(s.End.X, 6), Math.Round(s.End.Y, 6))));
            }

            // Reading the stored cuts back gives the same geometry, and it passes its own checks.
            Assert.Equal(geometry.Cuts, JigsawGeometry.FromCuts(preset.JigsawRows, preset.JigsawColumns, geometry.Cuts).Cuts);
            for (var piece = 0; piece < geometry.Count; piece++)
            {
                foreach (var (neighbor, cut) in geometry.Neighbors(piece))
                {
                    Assert.Contains((piece, cut), geometry.Neighbors(neighbor));
                }
            }
        }
    }

    [Fact]
    public void A_seed_always_gives_the_same_known_shapes()
    {
        var text = string.Join(';', JigsawGeometry.Generate(5, 6, 0x42).Cuts.Select(c => string.Join(',', c.Segments.Select(s =>
            string.Create(CultureInfo.InvariantCulture, $"{s.Control1.X:F6} {s.Control1.Y:F6} {s.Control2.X:F6} {s.Control2.Y:F6} {s.End.X:F6} {s.End.Y:F6}")))));
        Assert.Equal("d69e5c40bf155a4185551739fb191fcbf0159a58", Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(text)))[..40]);
    }

    [Fact]
    public void Damaged_cuts_are_rejected()
    {
        var cuts = JigsawGeometry.Generate(2, 2, 1).Cuts;
        Assert.Throws<InvalidStateException>(() => JigsawGeometry.FromCuts(2, 2, cuts.RemoveAt(0)));
        Assert.Throws<InvalidStateException>(() => JigsawGeometry.FromCuts(2, 2, cuts.SetItem(0, cuts[1])));
        Assert.Throws<InvalidStateException>(() => JigsawGeometry.FromCuts(2, 2, cuts.SetItem(0, cuts[0] with { Segments = cuts[0].Segments.SetItem(2, new Cubic(new(5, 5), new(5, 5), new(5, 5))) })));
        Assert.Throws<InvalidStateException>(() => JigsawGeometry.Generate(3, 3, 1));
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Outlines_close_and_leave_out_inner_cuts(Difficulty difficulty)
    {
        var preset = Preset.Of(difficulty);
        var geometry = JigsawGeometry.Generate(preset.JigsawRows, preset.JigsawColumns, 3);
        var whole = Assert.Single(geometry.Outline([.. Enumerable.Range(0, geometry.Count)]));
        Assert.Equal(2 * (preset.JigsawRows + preset.JigsawColumns), whole.Count);
        for (var piece = 0; piece < geometry.Count; piece++)
        {
            var loop = Assert.Single(geometry.Outline([piece]));
            Assert.Equal(4, loop.Count);
            for (var i = 0; i < 4; i++)
            {
                Assert.Equal(loop[i].End, loop[(i + 1) % 4].Start);
            }
        }

        if (preset.JigsawRows >= 3)
        {
            // A ring around one piece has an inner outline too.
            var columns = preset.JigsawColumns;
            int[] ring = [0, 1, 2, columns, columns + 2, 2 * columns, (2 * columns) + 1, (2 * columns) + 2];
            Assert.Equal(2, geometry.Outline(ring).Count);
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void New_jigsaws_lie_loose_around_the_board_without_overlap(Difficulty difficulty)
    {
        foreach (var rotation in new[] { false, true })
        {
            foreach (var aspect in new[] { 0.5, 1, 1.8 })
            {
                var state = Jigsaw.Create(Preset.Of(difficulty), 11, rotation, false, aspect);
                Jigsaw.Validate(state, rotation);
                Assert.All(state.Groups, g => Assert.False(state.BoundsOf(g).Overlaps(new Box(0, 0, 1, 1))));
                AssertNoOverlap(state, [.. state.Groups]);
                Assert.True(Same(state, Jigsaw.Create(Preset.Of(difficulty), 11, rotation, false, aspect)));
            }
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Joining_all_pieces_in_any_order_completes_the_picture_anywhere(Difficulty difficulty)
    {
        for (var seed = 0UL; seed < (difficulty >= Difficulty.Expert ? 3UL : 20UL); seed++)
        {
            var state = Jigsaw.Create(Preset.Of(difficulty), seed, false, false);
            var random = new SplitMix64(seed);
            var drops = 0;
            while (!state.IsComplete)
            {
                var group = state.Groups[random.Below(state.Groups.Length)];
                var target = group.Members.SelectMany(state.Geometry.Neighbors).Select(n => state.GroupOf(n.Piece)).First(g => g.Id != group.Id);
                var result = Jigsaw.Drop(state, group.Id, target.Offset + new Vector(random.Between(-0.01, 0.01), random.Between(-0.01, 0.01)), Snap);
                Assert.True(result.Joined);
                Assert.True(result.State.Groups.Length < state.Groups.Length);
                // The closest fitting group never moves; the dropped one takes over its exact position.
                Assert.Contains(result.State.Find(result.Group)!.Offset, state.Groups.Where(g => g.Id != group.Id).Select(g => g.Offset));
                state = result.State;
                Jigsaw.Validate(state, false);
                Assert.True(++drops < 256);
            }

            Assert.Single(state.Groups);
            Assert.False(state.Groups[0].Placed);
        }
    }

    [Fact]
    public void Board_assist_places_pieces_and_completes_on_the_board()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 5, false, true);
        foreach (var piece in new[] { 0, 11, 3, 8, 5, 6, 1, 2, 4, 7, 9, 10 })
        {
            Assert.False(state.IsComplete);
            var result = Jigsaw.Drop(state, state.GroupOf(piece).Id, new Vector(0.01, -0.01), Snap);
            Assert.True(result.Joined);
            state = result.State;
            Assert.Equal(default, state.GroupOf(piece).Offset);
            Assert.True(state.GroupOf(piece).Placed);
            Jigsaw.Validate(state, false);
        }

        Assert.True(state.IsComplete);
        Assert.Same(state, Jigsaw.Drop(state, 0, new Vector(1, 1), Snap).State);
    }

    [Fact]
    public void Without_assist_the_board_attracts_nothing_but_placed_pieces_do()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 5, false, true);
        state = Jigsaw.Drop(state, 0, default, Snap).State with { BoardAssist = false };
        var far = Jigsaw.Drop(state, 11, new Vector(0.001, 0), Snap);
        Assert.False(far.Joined);
        var near = Jigsaw.Drop(far.State, 1, new Vector(0.001, 0), Snap);
        Assert.True(near.Joined);
        Assert.True(near.State.GroupOf(1).Placed);
        Assert.Equal([0, 1], near.State.GroupOf(0).Members);
    }

    [Fact]
    public void Wrong_angle_wrong_piece_or_too_far_never_join()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 9, true, false);
        state = state with { Groups = [.. state.Groups.Select(g => g with { Q = g.Id == 1 ? 1 : 0 })] };
        var zero = state.GroupOf(0);
        Assert.False(Jigsaw.Drop(state, 1, zero.Offset, Snap).Joined);
        Assert.False(Jigsaw.Drop(state, 4, zero.Offset + new Vector(Snap * 1.01, 0), Snap).Joined);
        Assert.True(Jigsaw.Drop(state, 4, zero.Offset + new Vector(Snap * 0.99, 0), Snap).Joined);
        // Piece 5 touches 0 only at a corner, so it is not a neighbor.
        Assert.False(Jigsaw.Drop(state, 5, zero.Offset, Snap).Joined);
    }

    [Fact]
    public void One_drop_joins_everything_that_fits()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 9, false, false);
        var at = new Vector(0.3, 0.2);
        state = state with { Groups = [.. state.Groups.Select(g => g.Id is 0 or 2 or 5 ? g with { Offset = at } : g)] };
        var result = Jigsaw.Drop(state, 1, at + new Vector(0.005, 0), Snap);
        Assert.Equal([0, 1, 2, 5], result.State.GroupOf(1).Members);
        Assert.Equal(0, result.Group);
    }

    [Fact]
    public void Turned_groups_join_and_turning_keeps_the_point_under_the_finger()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 9, true, false);
        var target = state.GroupOf(0);
        state = state with { Groups = [.. state.Groups.Select(g => g.Id == 1 ? g with { Q = (target.Q + 3) & 3, Offset = target.Offset } : g)] };
        var pivot = state.GroupOf(1).ToWorld(state.Geometry.CellOf(1).Center);
        var turned = Jigsaw.Rotate(state, 1, pivot, 0);
        Assert.Equal(target.Q, turned.State.GroupOf(1).Q);
        var after = turned.State.GroupOf(1).ToWorld(state.Geometry.CellOf(1).Center);
        Assert.True((after - pivot).Length < 1e-9);
        var joined = Jigsaw.Drop(turned.State, 1, target.Offset, Snap).State;
        Assert.Equal([0, 1], joined.GroupOf(0).Members);
        for (var i = 0; i < 4; i++)
        {
            joined = Jigsaw.Rotate(joined, 0, pivot, 0).State;
            Jigsaw.Validate(joined, true);
        }

        Assert.Equal(target.Q, joined.GroupOf(0).Q);
        Assert.True((joined.GroupOf(0).Offset - target.Offset).Length < 1e-9);
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Shaking_moves_only_loose_single_pieces(Difficulty difficulty)
    {
        for (var seed = 0UL; seed < 25; seed++)
        {
            var state = Jigsaw.Create(Preset.Of(difficulty), seed, seed % 2 == 1, true);
            state = state with { Groups = [.. state.Groups.Select(g => g with { Q = g.Id < 2 ? 0 : g.Q })] };
            state = Jigsaw.Drop(state, 0, default, Snap).State;
            state = Jigsaw.Drop(state, state.Geometry.Columns, new Vector(3, 2), Snap).State;
            state = state with { Groups = [.. state.Groups.Select(g => g.Id == state.Geometry.Count - 1 ? g with { Q = state.GroupOf(state.Geometry.Columns).Q } : g)] };
            state = Jigsaw.Drop(state, state.Geometry.Count - 1, state.GroupOf(state.Geometry.Columns).Offset, Snap).State;
            state = state with { ShowEdgesOnly = seed % 3 == 0 };
            for (var shake = 0; shake < 4; shake++)
            {
                var after = Jigsaw.Shake(state);
                Jigsaw.Validate(after, seed % 2 == 1);
                Assert.Equal(state.ShakeCounter + 1, after.ShakeCounter);
                Assert.Same(state.Geometry, after.Geometry);
                Assert.Equal(state.ShowEdgesOnly, after.ShowEdgesOnly);
                Assert.Equal(state.Groups.Length, after.Groups.Length);
                foreach (var (before, now) in state.Groups.Zip(after.Groups))
                {
                    if (before.Placed || before.Members.Length > 1)
                    {
                        Assert.Same(before, now);
                    }
                    else
                    {
                        Assert.Equal(before with { Offset = default }, now with { Offset = default });
                    }
                }

                var loose = after.Groups.Where(g => !g.Placed && g.Members.Length == 1).ToArray();
                Assert.NotEqual(state.Groups.Select(g => g.Offset), after.Groups.Select(g => g.Offset));
                AssertNoOverlap(after, loose);
                Assert.All(loose, g => Assert.All(after.Groups.Where(o => o.Placed || o.Members.Length > 1), o => Assert.False(after.BoundsOf(o).Overlaps(after.BoundsOf(g)))));
                state = after;
            }
        }
    }

    [Fact]
    public void Shaking_without_loose_pieces_changes_nothing()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Beginner), 2, false, false);
        state = Jigsaw.Drop(state, 1, state.GroupOf(0).Offset, Snap).State;
        state = Jigsaw.Drop(state, 3, state.GroupOf(2).Offset, Snap).State;
        Assert.Equal(2, state.Groups.Length);
        Assert.Same(state, Jigsaw.Shake(state));
    }

    [Fact]
    public void Shaking_uncovers_a_piece_that_was_hidden_under_a_group()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 2, false, true);
        state = Jigsaw.Drop(state, 0, default, Snap).State;
        state = Jigsaw.Drop(state, 1, default, Snap).State;
        state = Jigsaw.Drop(state, 11, new Vector(-0.6, -0.6), Snap).State;
        Assert.True(state.BoundsOf(state.GroupOf(11)).Overlaps(state.BoundsOf(state.GroupOf(0))));
        var after = Jigsaw.Shake(state);
        Assert.False(after.BoundsOf(after.GroupOf(11)).Overlaps(after.BoundsOf(after.GroupOf(0))));
    }

    [Fact]
    public void Edges_only_hides_loose_inner_pieces_and_nothing_else()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Medium), 2, false, true);
        state = Jigsaw.Drop(state, 7, state.GroupOf(1).Offset, Snap).State;
        state = Jigsaw.Drop(state, 8, default, Snap).State with { ShowEdgesOnly = true };
        Assert.False(state.IsHidden(state.GroupOf(7)));
        Assert.False(state.IsHidden(state.GroupOf(8)));
        Assert.True(state.IsHidden(state.GroupOf(9)));
        // 18 edge pieces, one of them joined to an inner one, and one placed inner piece.
        Assert.Equal(19, state.Groups.Count(g => !state.IsHidden(g)));
    }

    [Fact]
    public void A_group_can_not_get_lost()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 2, false, false);
        state = Jigsaw.Drop(state, 4, new Vector(500, -500), Snap).State;
        Jigsaw.Validate(state, false);
        Assert.True(state.BoundsOf(state.GroupOf(4)).Overlaps(new Box(-Jigsaw.Limit, -Jigsaw.Limit, Jigsaw.Limit, Jigsaw.Limit)));
        Assert.True(state.Workspace.Right <= Jigsaw.Limit);
        Assert.Same(state, Jigsaw.Drop(state, 4, new Vector(double.NaN, 0), Snap).State);
    }

    [Fact]
    public void The_snap_distance_follows_the_size_on_screen()
    {
        var geometry = JigsawGeometry.Generate(2, 2, 0);
        Assert.Equal(22 / 1000.0, Jigsaw.SnapDistance(geometry, 1000), 9);
        Assert.Equal(0.08, Jigsaw.SnapDistance(geometry, 100), 9);
        Assert.Equal(5 / 40.0, Jigsaw.SnapDistance(geometry, 40), 9);
        Assert.Equal(0.35 * 0.5, Jigsaw.SnapDistance(geometry, 10), 9);
    }

    private static bool Same(JigsawState a, JigsawState b) => a.Workspace == b.Workspace && a.Groups.Zip(b.Groups).All(p => p.First with { Members = default } == p.Second with { Members = default });

    private static void AssertNoOverlap(JigsawState state, JigsawGroup[] groups)
    {
        var boxes = groups.Select(state.BoundsOf).ToArray();
        for (var i = 0; i < boxes.Length; i++)
        {
            for (var j = i + 1; j < boxes.Length; j++)
            {
                Assert.False(boxes[i].Overlaps(boxes[j]), $"{groups[i].Id} and {groups[j].Id} overlap.");
            }
        }
    }
}
