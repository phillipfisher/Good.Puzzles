using System.Collections.Immutable;
using System.Globalization;
using Good.Puzzles.Content;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Services;

/// <summary>Names and sentences about puzzles, for labels and screen readers.</summary>
public static class Text
{
    public static string Format(string format, params object[] values) => string.Format(CultureInfo.CurrentCulture, format, values);

    /// <summary>The name of a mode, difficulty or problem.</summary>
    public static string Of<T>(T value)
        where T : struct, Enum => S.ResourceManager.GetString(typeof(T).Name + value, S.Culture) ?? value.ToString();

    public static string FrameName(string id) => id switch
    {
        Rewards.FirstSliding => S.FrameFirstSliding,
        Rewards.FirstJigsaw => S.FrameFirstJigsaw,
        Rewards.BothWays => S.FrameBothWays,
        _ => S.FrameTenPictures,
    };

    /// <summary>"4 × 4" or "30 pieces".</summary>
    public static string SizeOf(PuzzleMode mode, Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return mode == PuzzleMode.Jigsaw ? Format(S.Pieces, preset.Pieces) : Format(S.Size, preset.SlidingSize, preset.SlidingSize);
    }

    public static string Megabytes(long bytes) => (bytes / 1048576.0).ToString(bytes is > 0 and < 10485760 ? "0.0" : "0", CultureInfo.CurrentCulture);

    public static string MovesOf(int count) => count == 1 ? S.MovesOne : Format(S.Moves, count);

    /// <summary>A tile with its place and where it can go, or the empty place.</summary>
    public static string DescribeCell(ImmutableArray<int> board, int cell)
    {
        var size = SlidingBoard.SizeOf(board);
        var (row, column) = ((cell / size) + 1, (cell % size) + 1);
        if (board[cell] == 0)
        {
            return Format(S.EmptyPlace, row, column);
        }

        var tile = Format(S.Tile, board[cell], row, column);
        var way = SlidingBoard.DirectionToBlank(board, cell) switch
        {
            Direction.Up => S.TileUp,
            Direction.Right => S.TileRight,
            Direction.Down => S.TileDown,
            Direction.Left => S.TileLeft,
            _ => null,
        };
        return way is null ? tile : $"{tile}, {way}";
    }

    public static string DescribePiece(JigsawState state, int piece, bool selected)
    {
        ArgumentNullException.ThrowIfNull(state);
        var others = state.GroupOf(piece).Members.Length - 1;
        var parts = new List<string>
        {
            Format(S.PieceName, piece + 1),
            state.Geometry.IsEdge(piece) ? S.PieceEdge : S.PieceInner,
            others == 0 ? S.PieceAlone : Format(S.PieceJoined, others),
        };
        if (selected)
        {
            parts.Add(S.PieceSelected);
        }

        return string.Join(", ", parts);
    }

    /// <summary>"4 right, 2 up" in the steps of the move buttons, or an empty text when it is close enough.</summary>
    public static string WayOf(Vector way, double step)
    {
        var (x, y) = ((int)Math.Round(way.X / step), (int)Math.Round(way.Y / step));
        var parts = new List<string>();
        if (x != 0)
        {
            parts.Add(Format(x > 0 ? S.WayRight : S.WayLeft, Math.Abs(x)));
        }

        if (y != 0)
        {
            parts.Add(Format(y > 0 ? S.WayDown : S.WayUp, Math.Abs(y)));
        }

        return string.Join(", ", parts);
    }

    public static string Of(LibraryError error) => Of<LibraryError>(error);
}
