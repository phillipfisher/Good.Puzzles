using System.Collections.Immutable;

namespace Good.Puzzles.Core;

public enum Direction
{
    Up,
    Right,
    Down,
    Left,
}

/// <summary>
/// The rules of sliding puzzles. A board lists the tile of every place row by row; 0 is the empty place and the solved
/// board is 1, 2, … , 0.
/// </summary>
public static class SlidingBoard
{
    private const int MaxTries = 32;

    public static int SizeOf(ImmutableArray<int> board) => (int)Math.Sqrt(board.Length);

    public static ImmutableArray<int> Solved(int size) => [.. Enumerable.Range(1, (size * size) - 1), 0];

    public static bool IsSolved(ImmutableArray<int> board)
    {
        for (var i = 0; i < board.Length - 1; i++)
        {
            if (board[i] != i + 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The same seed always gives the same solvable start. Not every start is equally likely or equally hard.</summary>
    public static ImmutableArray<int> Shuffle(Preset preset, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var random = new SplitMix64(seed);
        var size = preset.SlidingSize;
        int[]? best = null;
        var bestDistance = 0;
        Span<int> choices = stackalloc int[4];
        for (var attempt = 0; attempt < MaxTries; attempt++)
        {
            var board = Solved(size).ToArray();
            var blank = board.Length - 1;
            var previous = -1;
            for (var step = 0; step < preset.ShuffleSteps; step++)
            {
                var count = 0;
                foreach (var direction in (ReadOnlySpan<Direction>)[Direction.Up, Direction.Right, Direction.Down, Direction.Left])
                {
                    var cell = Neighbor(size, blank, direction);
                    if (cell >= 0 && cell != previous)
                    {
                        choices[count++] = cell;
                    }
                }

                var next = choices[random.Below(count)];
                board[blank] = board[next];
                board[next] = 0;
                previous = blank;
                blank = next;
            }

            var distance = Distance(board, size);
            if (distance > bestDistance)
            {
                best = board;
                bestDistance = distance;
            }

            if (distance > 0 && (size < 3 || distance >= 2 * size))
            {
                return [.. board];
            }
        }

        return best is null ? throw new InvalidOperationException("The board could not be shuffled.") : [.. best];
    }

    /// <summary>The place next to a cell, or -1 beyond the border.</summary>
    public static int Neighbor(int size, int cell, Direction direction) => direction switch
    {
        Direction.Up => cell >= size ? cell - size : -1,
        Direction.Down => cell < size * (size - 1) ? cell + size : -1,
        Direction.Left => cell % size > 0 ? cell - 1 : -1,
        _ => cell % size < size - 1 ? cell + 1 : -1,
    };

    public static bool CanMove(ImmutableArray<int> board, int cell) => DirectionToBlank(board, cell) is not null;

    /// <summary>Where the tile of this cell can go, or null.</summary>
    public static Direction? DirectionToBlank(ImmutableArray<int> board, int cell)
    {
        if (cell < 0 || cell >= board.Length || board[cell] == 0)
        {
            return null;
        }

        var size = SizeOf(board);
        for (var direction = Direction.Up; direction <= Direction.Left; direction++)
        {
            if (Neighbor(size, cell, direction) is >= 0 and var next && board[next] == 0)
            {
                return direction;
            }
        }

        return null;
    }

    /// <summary>Moves the tile of a cell into the empty place, or returns null when it is not next to it.</summary>
    public static ImmutableArray<int>? Move(ImmutableArray<int> board, int cell) =>
        CanMove(board, cell) ? board.SetItem(board.IndexOf(0), board[cell]).SetItem(cell, 0) : null;

    /// <summary>Moves a tile in the direction of a swipe, or returns null when the empty place is not there.</summary>
    public static ImmutableArray<int>? Swipe(ImmutableArray<int> board, int cell, Direction direction) =>
        DirectionToBlank(board, cell) == direction ? Move(board, cell) : null;

    /// <summary>Moves the empty place, which is how the arrow keys work.</summary>
    public static ImmutableArray<int>? MoveBlank(ImmutableArray<int> board, Direction direction) =>
        Neighbor(SizeOf(board), board.IndexOf(0), direction) is >= 0 and var cell ? Move(board, cell) : null;

    /// <summary>Throws unless this is a complete board that can be solved.</summary>
    public static void Validate(ImmutableArray<int> board, int size)
    {
        InvalidStateException.Check(!board.IsDefault && Preset.All.Any(p => p.SlidingSize == size) && board.Length == size * size, "The board size is not supported.");
        Span<bool> seen = stackalloc bool[board.Length];
        foreach (var tile in board)
        {
            InvalidStateException.Check(tile >= 0 && tile < board.Length && !seen[tile], "A tile is missing or repeated.");
            seen[tile] = true;
        }

        var inversions = 0;
        for (var i = 0; i < board.Length; i++)
        {
            for (var j = i + 1; j < board.Length; j++)
            {
                if (board[i] != 0 && board[j] != 0 && board[i] > board[j])
                {
                    inversions++;
                }
            }
        }

        var rowFromBottom = size - (board.IndexOf(0) / size);
        var solvable = size % 2 == 1 ? inversions % 2 == 0 : (inversions + rowFromBottom) % 2 == 1;
        InvalidStateException.Check(solvable, "The board cannot be solved.");
    }

    private static int Distance(int[] board, int size)
    {
        var sum = 0;
        for (var i = 0; i < board.Length; i++)
        {
            if (board[i] != 0)
            {
                var goal = board[i] - 1;
                sum += Math.Abs((i / size) - (goal / size)) + Math.Abs((i % size) - (goal % size));
            }
        }

        return sum;
    }
}
