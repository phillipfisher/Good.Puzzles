using System.Collections.Immutable;
using System.Globalization;

namespace Good.Puzzles.Core;

public readonly record struct Vector(double X, double Y)
{
    public static Vector operator +(Vector a, Vector b) => new(a.X + b.X, a.Y + b.Y);

    public static Vector operator -(Vector a, Vector b) => new(a.X - b.X, a.Y - b.Y);

    public double Length => Math.Sqrt((X * X) + (Y * Y));

    /// <summary>Quarter turns clockwise, with y pointing down.</summary>
    public Vector Turn(int quarters) => (quarters & 3) switch
    {
        0 => this,
        1 => new(-Y, X),
        2 => new(-X, -Y),
        _ => new(Y, -X),
    };

    public static Vector Add(Vector left, Vector right) => left + right;

    public static Vector Subtract(Vector left, Vector right) => left - right;
}

public readonly record struct Box(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;

    public double Height => Bottom - Top;

    public Vector Center => new((Left + Right) / 2, (Top + Bottom) / 2);

    public static Box Around(Vector center, double halfWidth, double halfHeight) => new(center.X - halfWidth, center.Y - halfHeight, center.X + halfWidth, center.Y + halfHeight);

    public Box Inflate(double by) => new(Left - by, Top - by, Right + by, Bottom + by);

    public Box Union(Box other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public Box Limit(double limit) => new(Math.Max(Left, -limit), Math.Max(Top, -limit), Math.Min(Right, limit), Math.Min(Bottom, limit));

    public bool Overlaps(Box other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    public bool Contains(Vector point) => point.X >= Left && point.X <= Right && point.Y >= Top && point.Y <= Bottom;
}

/// <summary>One cubic curve that continues from the end of the previous one.</summary>
public readonly record struct Cubic(Vector Control1, Vector Control2, Vector End);

/// <summary>A line of the cut, either stored in its canonical direction or exactly reversed for the piece on the other side.</summary>
public sealed record CutPath(Vector Start, ImmutableArray<Cubic> Segments)
{
    public Vector End => Segments[^1].End;

    public CutPath Reverse()
    {
        var reversed = ImmutableArray.CreateBuilder<Cubic>(Segments.Length);
        for (var i = Segments.Length - 1; i >= 0; i--)
        {
            reversed.Add(new Cubic(Segments[i].Control2, Segments[i].Control1, i == 0 ? Start : Segments[i - 1].End));
        }

        return new CutPath(End, reversed.MoveToImmutable());
    }
}

/// <summary>
/// The cut of one jigsaw, version 1: every inner edge is one path shared by the two pieces beside it, in board coordinates
/// from 0 to 1. A saved puzzle keeps its paths, so a later version of this code cannot change its shapes.
/// </summary>
public sealed class JigsawGeometry
{
    public const int Version = 1;
    public const double MaxReach = 0.24;
    private const int Precision = 6;

    // First control point, second control point and end of each curve of the tab, along the edge and across it.
    private static readonly Cubic[] Tab =
    [
        new(new(.36, 0), new(.42, .02), new(.42, .07)),
        new(new(.42, .11), new(.35, .10), new(.35, .15)),
        new(new(.35, .21), new(.43, .24), new(.50, .24)),
        new(new(.57, .24), new(.65, .21), new(.65, .15)),
        new(new(.65, .10), new(.58, .11), new(.58, .07)),
        new(new(.58, .02), new(.64, 0), new(.70, 0)),
    ];

    private readonly ImmutableArray<CutPath> _cuts;

    private JigsawGeometry(int rows, int columns, ImmutableArray<CutPath> cuts)
    {
        Rows = rows;
        Columns = columns;
        _cuts = cuts;
    }

    public int Rows { get; }

    public int Columns { get; }

    public int Count => Rows * Columns;

    public double CellWidth => 1.0 / Columns;

    public double CellHeight => 1.0 / Rows;

    public double ShorterCell => Math.Min(CellWidth, CellHeight);

    /// <summary>How far a tab can stand out of its cell.</summary>
    public double Reach => MaxReach * ShorterCell;

    /// <summary>Horizontal cuts row by row, then vertical cuts row by row.</summary>
    public ImmutableArray<CutPath> Cuts => _cuts;

    private int HorizontalCount => (Rows - 1) * Columns;

    public static int CutCount(int rows, int columns) => ((rows - 1) * columns) + (rows * (columns - 1));

    public static JigsawGeometry Generate(int rows, int columns, ulong seed)
    {
        CheckSize(rows, columns);
        var random = new SplitMix64(seed);
        var cuts = ImmutableArray.CreateBuilder<CutPath>(CutCount(rows, columns));
        for (var r = 1; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                cuts.Add(Cut(rows, columns, r, c, vertical: false, random));
            }
        }

        for (var r = 0; r < rows; r++)
        {
            for (var c = 1; c < columns; c++)
            {
                cuts.Add(Cut(rows, columns, r, c, vertical: true, random));
            }
        }

        return new JigsawGeometry(rows, columns, cuts.MoveToImmutable());
    }

    /// <summary>Uses the paths of a save. They must start and end at the right corners and stay close to their edge.</summary>
    public static JigsawGeometry FromCuts(int rows, int columns, IReadOnlyList<CutPath> cuts)
    {
        ArgumentNullException.ThrowIfNull(cuts);
        CheckSize(rows, columns);
        InvalidStateException.Check(cuts.Count == CutCount(rows, columns), "The number of cuts is wrong.");
        var geometry = new JigsawGeometry(rows, columns, [.. cuts]);
        for (var i = 0; i < cuts.Count; i++)
        {
            var (row, column, vertical) = PlaceOf(rows, columns, i);
            var start = Corner(rows, columns, row, column);
            var end = vertical ? Corner(rows, columns, row + 1, column) : Corner(rows, columns, row, column + 1);
            InvalidStateException.Check(!cuts[i].Segments.IsDefaultOrEmpty && cuts[i].Start == start && cuts[i].End == end, "A cut does not connect its corners.");
            var limit = new Box(start.X, start.Y, end.X, end.Y).Inflate(0.25 * geometry.ShorterCell);
            InvalidStateException.Check(cuts[i].Segments.All(s => limit.Contains(s.Control1) && limit.Contains(s.Control2) && limit.Contains(s.End)), "A cut leaves its edge.");
        }

        return geometry;
    }

    /// <summary>The name of a cut in saves: direction, row and column.</summary>
    public static string IdOf(int rows, int columns, int cut)
    {
        var (row, column, vertical) = PlaceOf(rows, columns, cut);
        return string.Create(CultureInfo.InvariantCulture, $"{(vertical ? 'v' : 'h')}-{(vertical ? row : row - 1)}-{(vertical ? column - 1 : column)}");
    }

    public Box CellOf(int piece) => new(piece % Columns * CellWidth, piece / Columns * CellHeight, ((piece % Columns) + 1) * CellWidth, ((piece / Columns) + 1) * CellHeight);

    public bool IsEdge(int piece) => piece < Columns || piece >= Count - Columns || piece % Columns == 0 || piece % Columns == Columns - 1;

    /// <summary>The pieces beside this one in the solved picture, each with the cut between them.</summary>
    public IEnumerable<(int Piece, int Cut)> Neighbors(int piece)
    {
        var (row, column) = (piece / Columns, piece % Columns);
        if (row > 0)
        {
            yield return (piece - Columns, HorizontalCut(row, column));
        }

        if (column < Columns - 1)
        {
            yield return (piece + 1, VerticalCut(row, column + 1));
        }

        if (row < Rows - 1)
        {
            yield return (piece + Columns, HorizontalCut(row + 1, column));
        }

        if (column > 0)
        {
            yield return (piece - 1, VerticalCut(row, column));
        }
    }

    /// <summary>The closed outlines, clockwise, around connected pieces. Holes run the other way. Cuts inside are left out.</summary>
    public IReadOnlyList<IReadOnlyList<CutPath>> Outline(IReadOnlyCollection<int> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        var inside = members as ISet<int> ?? members.ToHashSet();
        var open = new SortedDictionary<int, Stack<(CutPath Path, int To)>>();
        foreach (var piece in members)
        {
            var (row, column) = (piece / Columns, piece % Columns);
            Add(row > 0 ? piece - Columns : -1, (row, column), (row, column + 1), () => HorizontalCut(row, column), false);
            Add(column < Columns - 1 ? piece + 1 : -1, (row, column + 1), (row + 1, column + 1), () => VerticalCut(row, column + 1), false);
            Add(row < Rows - 1 ? piece + Columns : -1, (row + 1, column + 1), (row + 1, column), () => HorizontalCut(row + 1, column), true);
            Add(column > 0 ? piece - 1 : -1, (row + 1, column), (row, column), () => VerticalCut(row, column), true);
        }

        var loops = new List<IReadOnlyList<CutPath>>();
        while (open.Count > 0)
        {
            var start = open.First().Key;
            var loop = new List<CutPath>();
            var at = start;
            do
            {
                var (path, to) = open[at].Pop();
                if (open[at].Count == 0)
                {
                    open.Remove(at);
                }

                loop.Add(path);
                at = to;
            }
            while (at != start);
            loops.Add(loop);
        }

        return loops;

        void Add(int neighbor, (int Row, int Column) from, (int Row, int Column) to, Func<int> cut, bool reverse)
        {
            if (neighbor >= 0 && inside.Contains(neighbor))
            {
                return;
            }

            CutPath path;
            if (neighbor < 0)
            {
                var (a, b) = (Corner(Rows, Columns, from.Row, from.Column), Corner(Rows, Columns, to.Row, to.Column));
                path = new CutPath(a, [new Cubic(a, b, b)]);
            }
            else
            {
                path = reverse ? _cuts[cut()].Reverse() : _cuts[cut()];
            }

            var key = (from.Row * (Columns + 1)) + from.Column;
            if (!open.TryGetValue(key, out var stack))
            {
                open[key] = stack = new Stack<(CutPath, int)>();
            }

            stack.Push((path, (to.Row * (Columns + 1)) + to.Column));
        }
    }

    private static void CheckSize(int rows, int columns) => InvalidStateException.Check(Preset.Find(PuzzleMode.Jigsaw, rows, columns) is not null, "The jigsaw size is not supported.");

    private static double Round(double value) => Math.Round(value, Precision, MidpointRounding.AwayFromZero);

    private static Vector Corner(int rows, int columns, int row, int column) => new(Round((double)column / columns), Round((double)row / rows));

    /// <summary>The cut from this corner to the right, or downwards.</summary>
    private static CutPath Cut(int rows, int columns, int row, int column, bool vertical, SplitMix64 random)
    {
        var sign = (random.Next() & 1) == 0 ? 1 : -1;
        var shift = random.Between(-0.04, 0.04);
        var height = random.Between(0.18, MaxReach) / MaxReach * sign * Math.Min(1.0 / rows, 1.0 / columns);
        var length = vertical ? 1.0 / rows : 1.0 / columns;
        var origin = new Vector((double)column / columns, (double)row / rows);
        var start = Corner(rows, columns, row, column);
        var end = vertical ? Corner(rows, columns, row + 1, column) : Corner(rows, columns, row, column + 1);
        var first = Map(new Vector(.30, 0));
        var segments = ImmutableArray.CreateBuilder<Cubic>(Tab.Length + 2);
        segments.Add(new Cubic(start, first, first));
        foreach (var curve in Tab)
        {
            segments.Add(new Cubic(Map(curve.Control1), Map(curve.Control2), Map(curve.End)));
        }

        segments.Add(new Cubic(segments[^1].End, end, end));
        return new CutPath(start, segments.MoveToImmutable());

        Vector Map(Vector p)
        {
            var along = (p.X + shift) * length;
            var across = p.Y * height;
            return vertical ? new(Round(origin.X + across), Round(origin.Y + along)) : new(Round(origin.X + along), Round(origin.Y + across));
        }
    }

    private int HorizontalCut(int row, int column) => ((row - 1) * Columns) + column;

    private int VerticalCut(int row, int column) => HorizontalCount + (row * (Columns - 1)) + column - 1;

    /// <summary>The corner where a cut starts.</summary>
    private static (int Row, int Column, bool Vertical) PlaceOf(int rows, int columns, int cut)
    {
        var horizontal = (rows - 1) * columns;
        return cut < horizontal
            ? ((cut / columns) + 1, cut % columns, false)
            : ((cut - horizontal) / (columns - 1), ((cut - horizontal) % (columns - 1)) + 1, true);
    }
}
