using System.Collections.Immutable;
using Good.Puzzles.Core;

namespace Good.Puzzles.Tests;

public sealed class SlidingTests
{
    public static TheoryData<Difficulty> All => [.. Enum.GetValues<Difficulty>()];

    [Fact]
    public void The_random_numbers_never_change()
    {
        // Published reference values of SplitMix64 with seed 0.
        var random = new SplitMix64(0);
        Assert.Equal([0xE220A8397B1DCDAF, 0x6E789E6AA1B965F4, 0x06C45D188009454F], new[] { random.Next(), random.Next(), random.Next() });
        Assert.Equal("0000000000000042", SplitMix64.Format(0x42));
        Assert.Equal(0x42UL, SplitMix64.Parse("0000000000000042"));
    }

    [Fact]
    public void A_seed_always_gives_the_same_known_board() =>
        Assert.Equal(Golden, string.Join(' ', SlidingBoard.Shuffle(Preset.Of(Difficulty.Easy), 0x42)));

    private const string Golden = "0 3 8 1 2 5 4 7 6";

    [Theory]
    [MemberData(nameof(All))]
    public void Every_shuffle_is_solvable_unsolved_and_repeatable(Difficulty difficulty)
    {
        var preset = Preset.Of(difficulty);
        for (var seed = 0UL; seed < 1000; seed++)
        {
            var board = SlidingBoard.Shuffle(preset, seed);
            SlidingBoard.Validate(board, preset.SlidingSize);
            Assert.False(SlidingBoard.IsSolved(board));
            Assert.Equal(board, SlidingBoard.Shuffle(preset, seed));
            if (preset.SlidingSize >= 3)
            {
                Assert.True(Distance(board, preset.SlidingSize) >= 2 * preset.SlidingSize);
            }
        }
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Moves_are_only_possible_next_to_the_empty_place_and_can_be_taken_back(Difficulty difficulty)
    {
        var size = Preset.Of(difficulty).SlidingSize;
        for (var blank = 0; blank < size * size; blank++)
        {
            var tiles = Enumerable.Range(1, (size * size) - 1).ToList();
            tiles.Insert(blank, 0);
            ImmutableArray<int> board = [.. tiles];
            for (var cell = 0; cell < board.Length; cell++)
            {
                var near = Math.Abs((cell / size) - (blank / size)) + Math.Abs((cell % size) - (blank % size)) == 1;
                Assert.Equal(near, SlidingBoard.CanMove(board, cell));
                var after = SlidingBoard.Move(board, cell);
                Assert.Equal(near, after is not null);
                if (after is { } moved)
                {
                    Assert.Equal(board, SlidingBoard.Move(moved, blank)!.Value);
                    var direction = SlidingBoard.DirectionToBlank(board, cell)!.Value;
                    foreach (var other in Enum.GetValues<Direction>())
                    {
                        Assert.Equal(other == direction, SlidingBoard.Swipe(board, cell, other) is not null);
                    }
                }
            }
        }

        Assert.Null(SlidingBoard.Move(SlidingBoard.Solved(size), -1));
        Assert.Null(SlidingBoard.Move(SlidingBoard.Solved(size), size * size));
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Walking_back_solves_the_board(Difficulty difficulty)
    {
        var size = Preset.Of(difficulty).SlidingSize;
        var random = new SplitMix64(7);
        var board = SlidingBoard.Solved(size);
        var path = new Stack<Direction>();
        while (path.Count < 200)
        {
            var direction = (Direction)random.Below(4);
            if (SlidingBoard.MoveBlank(board, direction) is { } next)
            {
                board = next;
                path.Push(direction);
            }
        }

        while (path.TryPop(out var direction))
        {
            board = SlidingBoard.MoveBlank(board, (Direction)(((int)direction + 2) % 4))!.Value;
        }

        Assert.True(SlidingBoard.IsSolved(board));
    }

    [Theory]
    [InlineData(2, "1 2 3")]
    [InlineData(2, "1 2 3 3")]
    [InlineData(2, "1 2 3 4")]
    [InlineData(2, "-1 2 3 0")]
    [InlineData(2, "2 1 3 0")]
    [InlineData(3, "1 2 3 4 5 6 8 7 0")]
    [InlineData(4, "1 2 3 4 5 6 7 8 9 10 11 12 13 15 14 0")]
    [InlineData(7, "0")]
    public void Impossible_boards_are_rejected(int size, string tiles) =>
        Assert.Throws<InvalidStateException>(() => SlidingBoard.Validate([.. tiles.Split(' ').Select(int.Parse)], size));

    [Fact]
    public void Solving_counts_the_move_once_and_completes()
    {
        var attempt = Attempt.CreateSliding(Preset.Of(Difficulty.Easy), null, 1, false, Guid.NewGuid(), DateTimeOffset.UnixEpoch) with
        {
            Sliding = new SlidingState([1, 2, 3, 4, 5, 6, 7, 0, 8], false),
        };
        var solved = attempt.With(SlidingBoard.Move(attempt.Sliding!.Board, 8)!.Value);
        Assert.True(solved.IsCompleted);
        Assert.Equal(1, solved.MoveCount);
        solved.Validate();
        Assert.Throws<InvalidStateException>((solved with { IsCompleted = false }).Validate);
    }

    private static int Distance(ImmutableArray<int> board, int size) =>
        board.Select((tile, i) => tile == 0 ? 0 : Math.Abs((i / size) - ((tile - 1) / size)) + Math.Abs((i % size) - ((tile - 1) % size))).Sum();
}
