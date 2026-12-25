using System.Collections.Immutable;

namespace Good.Puzzles.Core;

/// <summary>
/// Pieces that move as one: a point p of the solved picture lies at Turn(p, Q) + Offset. The number of the group is its
/// smallest piece. Placed groups lie on the board and no longer move.
/// </summary>
public sealed record JigsawGroup(int Id, ImmutableArray<int> Members, int Q, Vector Offset, bool Placed, int Z)
{
    public Vector ToWorld(Vector solved) => solved.Turn(Q) + Offset;

    public Vector ToSolved(Vector world) => (world - Offset).Turn(-Q);
}

public sealed record JigsawState(JigsawGeometry Geometry, ulong GeometrySeed, ImmutableArray<JigsawGroup> Groups, Box Workspace, int ShakeCounter, bool ShowEdgesOnly, bool BoardAssist)
{
    public bool IsComplete => Groups.Length == 1 || Groups.All(g => g.Placed);

    /// <summary>Pieces that are joined to another one or lie on the board.</summary>
    public int ConnectedPieces => Groups.Where(g => g.Placed || g.Members.Length > 1).Sum(g => g.Members.Length);

    public JigsawGroup? Find(int id) => Groups.FirstOrDefault(g => g.Id == id);

    public JigsawGroup GroupOf(int piece) => Groups.First(g => g.Members.BinarySearch(piece) >= 0);

    /// <summary>Edges Only hides groups that are neither placed nor touch the border. A joined group is never split.</summary>
    public bool IsHidden(JigsawGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return ShowEdgesOnly && !group.Placed && !group.Members.Any(Geometry.IsEdge);
    }

    public Box BoundsOf(JigsawGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var cells = group.Members.Select(Geometry.CellOf).Aggregate((a, b) => a.Union(b)).Inflate(Geometry.Reach);
        var (a, b) = (group.ToWorld(new(cells.Left, cells.Top)), group.ToWorld(new(cells.Right, cells.Bottom)));
        return new Box(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    }

    /// <summary>The board and everything visible around it.</summary>
    public Box VisibleBounds() => Groups.Where(g => !IsHidden(g)).Select(BoundsOf).Aggregate(new Box(0, 0, 1, 1), (a, b) => a.Union(b));
}

/// <param name="State">The state afterwards.</param>
/// <param name="Group">The moved group, under the number it has now.</param>
/// <param name="Moved">True when it lies differently than before.</param>
/// <param name="Joined">True when it was joined to others or placed on the board.</param>
public sealed record DropResult(JigsawState State, int Group, bool Moved, bool Joined);

/// <summary>The rules of jigsaws. Every function returns a new state.</summary>
public static class Jigsaw
{
    /// <summary>Nothing can lie farther from the board than this.</summary>
    public const double Limit = 8;
    private const double Same = 1e-6;
    private const double Tie = 1e-12;
    private const double BoardMargin = 0.06;
    private const ulong ScatterStream = 0xD1B54A32D192ED03;
    private static readonly Box Board = new(0, 0, 1, 1);
    private static readonly Box StartWorkspace = new(-1.2, -1.2, 2.2, 2.2);

    /// <param name="preset">The size.</param>
    /// <param name="seed">Decides shapes, places and rotations.</param>
    /// <param name="rotation">Whether pieces start turned.</param>
    /// <param name="boardAssist">Whether pieces dropped at their place stay there.</param>
    /// <param name="aspect">Width by height of the screen area, so that the pieces use its space.</param>
    public static JigsawState Create(Preset preset, ulong seed, bool rotation, bool boardAssist, double aspect = 1)
    {
        ArgumentNullException.ThrowIfNull(preset);
        var geometry = JigsawGeometry.Generate(preset.JigsawRows, preset.JigsawColumns, seed);
        var random = new SplitMix64(seed ^ ScatterStream);
        var groups = Enumerable.Range(0, geometry.Count).Select(i => new JigsawGroup(i, [i], rotation ? random.Below(4) : 0, default, false, i)).ToImmutableArray();
        var state = new JigsawState(geometry, seed, groups, StartWorkspace, 0, false, boardAssist);
        return Scatter(state, random, aspect, 0);
    }

    /// <summary>How close is close enough, in board units, when one board unit is this many device-independent pixels.</summary>
    public static double SnapDistance(JigsawGeometry geometry, double pixelsPerUnit)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        var cell = geometry.ShorterCell * pixelsPerUnit;
        return Math.Min(Math.Clamp(0.16 * cell, 5, 22), 0.35 * cell) / pixelsPerUnit;
    }

    public static JigsawState BringToFront(JigsawState state, int id)
    {
        ArgumentNullException.ThrowIfNull(state);
        var top = state.Groups.Max(g => g.Z);
        return state.Find(id) is { Placed: false } group && group.Z < top ? Replace(state, group, group with { Z = top + 1 }) : state;
    }

    /// <summary>
    /// Puts a group down and joins it to what it fits. The dropped group moves to the closest fitting neighbor, never the
    /// other way around, and then takes in everything that lies exactly right.
    /// </summary>
    public static DropResult Drop(JigsawState state, int id, Vector offset, double snapDistance, int? rotation = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Find(id) is not { Placed: false } original || !double.IsFinite(offset.X) || !double.IsFinite(offset.Y))
        {
            return new DropResult(state, id, false, false);
        }

        var geometry = state.Geometry;
        var group = KeepReachable(state, original with { Offset = offset, Q = (rotation ?? original.Q) & 3 });
        var owner = new JigsawGroup[geometry.Count];
        foreach (var other in state.Groups)
        {
            foreach (var piece in other.Members)
            {
                owner[piece] = other;
            }
        }

        var best = (Distance: double.PositiveInfinity, Placed: false, Id: int.MaxValue, Cut: int.MaxValue, Offset: default(Vector));
        foreach (var piece in group.Members)
        {
            foreach (var (neighbor, cut) in geometry.Neighbors(piece))
            {
                var other = owner[neighbor];
                if (other.Id != id && other.Q == group.Q && !state.IsHidden(other))
                {
                    Consider(((group.Offset - other.Offset).Length, other.Placed, other.Id, cut, other.Offset));
                }
            }
        }

        if (state.BoardAssist && group.Q == 0)
        {
            Consider((group.Offset.Length, true, -1, -1, default));
        }

        var placed = false;
        if (best.Distance <= snapDistance)
        {
            group = group with { Offset = best.Offset };
            placed = best.Placed;
        }

        // Everything that now lies exactly right belongs together, also on the other side of what was just joined.
        var joined = new Dictionary<int, JigsawGroup>();
        var waiting = new Queue<int>(group.Members);
        while (waiting.TryDequeue(out var piece))
        {
            foreach (var (neighbor, _) in geometry.Neighbors(piece))
            {
                var other = owner[neighbor];
                if (other.Id != id && !joined.ContainsKey(other.Id) && other.Q == group.Q && !state.IsHidden(other) && (other.Offset - group.Offset).Length <= Same)
                {
                    joined.Add(other.Id, other);
                    placed |= other.Placed;
                    foreach (var member in other.Members)
                    {
                        waiting.Enqueue(member);
                    }
                }
            }
        }

        placed |= state.BoardAssist && group.Q == 0 && group.Offset.Length <= Same;
        var members = joined.Values.SelectMany(g => g.Members).Concat(group.Members).Order().ToImmutableArray();
        var result = new JigsawGroup(members[0], members, placed ? 0 : group.Q, placed ? default : group.Offset, placed, joined.Values.Select(g => g.Z).Append(group.Z).Max());
        var next = state with { Groups = [.. state.Groups.Where(g => g.Id != id && !joined.ContainsKey(g.Id)).Append(result).OrderBy(g => g.Id)] };
        next = next with { Workspace = Grow(next.Workspace, next.BoundsOf(result)) };
        var moved = result.Offset != original.Offset || result.Q != original.Q;
        return new DropResult(moved || placed || joined.Count > 0 ? next : state, result.Id, moved, placed || joined.Count > 0);

        void Consider((double Distance, bool Placed, int Id, int Cut, Vector Offset) candidate)
        {
            var difference = candidate.Distance - best.Distance;
            if (difference < -Tie || (difference <= Tie && (candidate.Placed, -candidate.Id, -candidate.Cut).CompareTo((best.Placed, -best.Id, -best.Cut)) > 0))
            {
                best = candidate;
            }
        }
    }

    /// <summary>A quarter turn clockwise around a point of the workspace.</summary>
    public static DropResult Rotate(JigsawState state, int id, Vector pivot, double snapDistance)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Find(id) is { Placed: false } group
            ? Drop(state, id, (group.Offset - pivot).Turn(1) + pivot, snapDistance, group.Q + 1)
            : new DropResult(state, id, false, false);
    }

    /// <summary>
    /// Spreads the loose single pieces out again, also hidden ones. Placed and joined groups stay exactly as they are.
    /// Returns the same state when nothing is loose.
    /// </summary>
    public static JigsawState Shake(JigsawState state, double aspect = 1)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Groups.Any(IsLoose))
        {
            return state;
        }

        var counter = state.ShakeCounter + 1;
        var random = new SplitMix64(unchecked((state.GeometrySeed ^ ScatterStream) + ((ulong)counter * 0x632BE59BD9B4E019)));
        // A few places more than needed, so that even a single piece visibly moves.
        return Scatter(state with { ShakeCounter = counter }, random, aspect, state.Groups.Count(IsLoose) <= 3 ? 2 : 0);
    }

    /// <summary>Throws unless the groups are a possible state of this jigsaw.</summary>
    public static void Validate(JigsawState state, bool rotation)
    {
        ArgumentNullException.ThrowIfNull(state);
        var geometry = state.Geometry;
        var seen = new bool[geometry.Count];
        foreach (var group in state.Groups)
        {
            InvalidStateException.Check(!group.Members.IsDefaultOrEmpty && group.Members[0] == group.Id, "A group has the wrong number.");
            for (var i = 0; i < group.Members.Length; i++)
            {
                var piece = group.Members[i];
                InvalidStateException.Check(piece >= 0 && piece < seen.Length && !seen[piece] && (i == 0 || group.Members[i - 1] < piece), "A piece is missing or repeated.");
                seen[piece] = true;
            }

            InvalidStateException.Check(group.Q is >= 0 and <= 3 && (rotation || group.Q == 0) && group.Z >= 0, "A group has an impossible rotation or order.");
            InvalidStateException.Check(double.IsFinite(group.Offset.X) && double.IsFinite(group.Offset.Y) && Math.Abs(group.Offset.X) <= 16 && Math.Abs(group.Offset.Y) <= 16, "A group is out of reach.");
            InvalidStateException.Check(!group.Placed || (group.Q == 0 && group.Offset == default), "A placed group is not at its place.");
            InvalidStateException.Check(IsConnected(geometry, group.Members), "A group is not connected.");
        }

        InvalidStateException.Check(seen.All(s => s), "A piece is missing.");
        var area = state.Workspace;
        InvalidStateException.Check(area.Left <= 0 && area.Top <= 0 && area.Right >= 1 && area.Bottom >= 1 && state.ShakeCounter >= 0, "The workspace is not valid.");
    }

    private static bool IsLoose(JigsawGroup group) => !group.Placed && group.Members.Length == 1;

    private static bool IsConnected(JigsawGeometry geometry, ImmutableArray<int> members)
    {
        var left = members.ToHashSet();
        var waiting = new Queue<int>([members[0]]);
        left.Remove(members[0]);
        while (waiting.TryDequeue(out var piece))
        {
            foreach (var (neighbor, _) in geometry.Neighbors(piece))
            {
                if (left.Remove(neighbor))
                {
                    waiting.Enqueue(neighbor);
                }
            }
        }

        return left.Count == 0;
    }

    private static JigsawState Replace(JigsawState state, JigsawGroup old, JigsawGroup group) => state with { Groups = state.Groups.Replace(old, group) };

    private static Box Grow(Box workspace, Box bounds) => workspace.Union(bounds.Inflate(0.2).Limit(Limit));

    /// <summary>Only a group that would be completely out of reach is pulled back.</summary>
    private static JigsawGroup KeepReachable(JigsawState state, JigsawGroup group)
    {
        var bounds = state.BoundsOf(group);
        var rim = Limit - state.Geometry.ShorterCell;
        var x = bounds.Right < -rim ? -rim - bounds.Right : bounds.Left > rim ? rim - bounds.Left : 0;
        var y = bounds.Bottom < -rim ? -rim - bounds.Bottom : bounds.Top > rim ? rim - bounds.Top : 0;
        return x == 0 && y == 0 ? group : group with { Offset = group.Offset + new Vector(x, y) };
    }

    private static JigsawState Scatter(JigsawState state, SplitMix64 random, double aspect, int spare)
    {
        var geometry = state.Geometry;
        var loose = state.Groups.Where(IsLoose).ToList();
        var turned = loose.Any(g => g.Q % 2 == 1);
        var (halfWidth, halfHeight) = ((geometry.CellWidth / 2) + geometry.Reach, (geometry.CellHeight / 2) + geometry.Reach);
        if (turned)
        {
            halfWidth = halfHeight = Math.Max(halfWidth, halfHeight);
        }

        var gap = 0.12 * geometry.ShorterCell;
        var others = state.Groups.Where(g => !IsLoose(g)).Select(state.BoundsOf).ToList();
        var wanted = loose.Count + spare;
        List<Vector> slots = [];
        foreach (var range in (ReadOnlySpan<double>)[2.2, 4, Limit])
        {
            slots = Slots(halfWidth, halfHeight, gap, Math.Clamp(aspect, 0.45, 2.2), range)
                .Where(s => !others.Exists(o => o.Overlaps(Box.Around(s, halfWidth, halfHeight).Inflate(gap / 2)))).Take(wanted).ToList();
            if (slots.Count == wanted)
            {
                break;
            }
        }

        if (slots.Count < loose.Count)
        {
            // Joined groups fill all the space. Loose pieces then lie above the ones that cover the least.
            var taken = slots.ToHashSet();
            slots.AddRange(Slots(halfWidth, halfHeight, gap, Math.Clamp(aspect, 0.45, 2.2), Limit).Where(s => !taken.Contains(s))
                .OrderBy(s => others.Count(o => o.Overlaps(Box.Around(s, halfWidth, halfHeight)))).Take(loose.Count - slots.Count));
        }

        random.Shuffle(slots);
        var groups = state.Groups.ToBuilder();
        var workspace = state.Workspace;
        for (var i = 0; i < loose.Count; i++)
        {
            var jitter = new Vector(random.Between(-0.4, 0.4) * gap, random.Between(-0.4, 0.4) * gap);
            var center = geometry.CellOf(loose[i].Id).Center.Turn(loose[i].Q);
            var moved = loose[i] with { Offset = slots[i] + jitter - center };
            groups[groups.IndexOf(loose[i])] = moved;
            workspace = Grow(workspace, state.BoundsOf(moved));
        }

        return state with { Groups = groups.MoveToImmutable(), Workspace = workspace };
    }

    /// <summary>Centers of a grid around the board, the ones that need the least zooming out first.</summary>
    private static IEnumerable<Vector> Slots(double halfWidth, double halfHeight, double gap, double aspect, double range)
    {
        var (stepX, stepY) = ((2 * halfWidth) + gap, (2 * halfHeight) + gap);
        var result = new List<Vector>();
        for (var y = Board.Bottom + BoardMargin + halfHeight; y + halfHeight <= range; y += stepY)
        {
            for (var x = 0.5 + (stepX / 2); x + halfWidth <= range; x += stepX)
            {
                result.AddRange([new(x, y), new(1 - x, y), new(x, 1 - y), new(1 - x, 1 - y)]);
            }
        }

        var beside = (int)Math.Floor((1 + (2 * BoardMargin) + gap) / stepY);
        for (var x = Board.Right + BoardMargin + halfWidth; x + halfWidth <= range; x += stepX)
        {
            for (var i = 0; i < beside; i++)
            {
                var y = 0.5 + ((i - ((beside - 1) / 2.0)) * stepY);
                result.AddRange([new(x, y), new(1 - x, y)]);
            }
        }

        return result.OrderBy(s => Math.Max((Math.Abs(s.X - 0.5) + halfWidth) / aspect, Math.Abs(s.Y - 0.5) + halfHeight));
    }
}
