using System.Runtime.CompilerServices;
using Good.Puzzles.Core;

namespace Good.Puzzles.Tests;

internal static class TestData
{
    public static readonly DateTimeOffset Start = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    public static string Repository { get; } = Path.GetFullPath(Path.Combine(Here(), "..", ".."));

    public static string Bundled { get; } = Path.Combine(Repository, "src", "Good.Puzzles.App", "Resources", "Raw", "puzzles");

    public static ContentKey Village { get; } = new("autumn-village", "1.0.0", "97a0d8f60e4a31691df44c208c089abe30a415fb7a28c1c06b0e2eebbf42140d");

    public static ContentKey Picture(int number) => new($"picture-{number}", "1.0.0", new string('a', 64));

    public static Attempt Numbers(Difficulty difficulty = Difficulty.Easy, ulong seed = 1) => Attempt.CreateSliding(Preset.Of(difficulty), null, seed, false, Guid.NewGuid(), Start);

    public static Attempt Picture(Difficulty difficulty = Difficulty.Easy, ContentKey? content = null) => Attempt.CreateSliding(Preset.Of(difficulty), content ?? Village, 2, true, Guid.NewGuid(), Start);

    public static Attempt Pieces(Difficulty difficulty = Difficulty.Easy, ContentKey? content = null, bool rotation = false) =>
        Attempt.CreateJigsaw(Preset.Of(difficulty), content ?? Village, 3, rotation, Preset.Of(difficulty).DefaultBoardAssist, 1, Guid.NewGuid(), Start);

    /// <summary>One legal move.</summary>
    public static Attempt Step(Attempt attempt)
    {
        if (attempt.Sliding is { } sliding)
        {
            var cell = Enumerable.Range(0, sliding.Board.Length).First(c => SlidingBoard.CanMove(sliding.Board, c));
            return attempt.With(SlidingBoard.Move(sliding.Board, cell)!.Value);
        }

        var group = attempt.Jigsaw!.Groups.First(g => !g.Placed);
        return attempt.With(Jigsaw.Drop(attempt.Jigsaw, group.Id, group.Offset + new Vector(0.5, 0.25), 0));
    }

    /// <summary>The same attempt with its last step done.</summary>
    public static Attempt Solve(Attempt attempt)
    {
        if (attempt.Sliding is { } sliding)
        {
            return attempt.With(SlidingBoard.Solved(attempt.Rows)) with { Sliding = sliding with { Board = SlidingBoard.Solved(attempt.Rows) } };
        }

        var state = attempt.Jigsaw!;
        while (!state.IsComplete)
        {
            var group = state.Groups[1];
            var near = state.Geometry.Neighbors(group.Id).Select(n => state.GroupOf(n.Piece)).First(g => g.Id != group.Id);
            state = state with { Groups = [.. state.Groups.Select(g => g with { Q = 0 })] };
            state = Jigsaw.Drop(state, group.Id, near.Offset, 0.01).State;
        }

        return attempt.With(new DropResult(state, 0, true, true));
    }

    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
