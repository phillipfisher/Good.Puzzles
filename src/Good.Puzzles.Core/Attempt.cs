using System.Collections.Immutable;

namespace Good.Puzzles.Core;

/// <summary>The exact picture of a puzzle. Another version of the same picture never replaces it.</summary>
public sealed record ContentKey(string Id, string Version, string Sha256);

/// <summary>What the screen looks at. With zoom 1 the board is as wide as the shorter side of the view.</summary>
public readonly record struct Camera(double CenterX, double CenterY, double Zoom)
{
    public static Camera Default { get; } = new(0.5, 0.5, 1);

    public bool IsValid => double.IsFinite(CenterX) && double.IsFinite(CenterY) && Math.Abs(CenterX) <= 16 && Math.Abs(CenterY) <= 16 && Zoom is > 0 and <= 4096;
}

public sealed record SlidingState(ImmutableArray<int> Board, bool NumberOverlay);

/// <summary>A puzzle with these properties is one configuration: at most one unfinished attempt and one result.</summary>
public sealed record PuzzleKey(PuzzleMode Mode, string? ContentId, string? ContentVersion, int Rows, int Columns, bool Rotation)
{
    public Difficulty Difficulty => Preset.Find(Mode, Rows, Columns)?.Difficulty ?? throw new InvalidStateException("The size is not supported.");
}

/// <summary>One try at one puzzle, from the first shuffle until it is solved.</summary>
public sealed record Attempt
{
    public const int RulesVersion = 1;

    public required Guid Id { get; init; }

    public int Revision { get; init; }

    public required PuzzleMode Mode { get; init; }

    /// <summary>Null for number puzzles.</summary>
    public required ContentKey? Content { get; init; }

    public required int Rows { get; init; }

    public required int Columns { get; init; }

    public bool Rotation { get; init; }

    public required ulong Seed { get; init; }

    public required DateTimeOffset Created { get; init; }

    public required DateTimeOffset Updated { get; init; }

    public bool IsCompleted { get; init; }

    public int MoveCount { get; init; }

    public Camera BoardCamera { get; init; } = Camera.Default;

    public Camera PreviewCamera { get; init; } = Camera.Default;

    public SlidingState? Sliding { get; init; }

    public JigsawState? Jigsaw { get; init; }

    public PuzzleKey Key => new(Mode, Content?.Id, Content?.Version, Rows, Columns, Rotation);

    public static Attempt CreateSliding(Preset preset, ContentKey? content, ulong seed, bool numberOverlay, Guid id, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return new Attempt
        {
            Id = id,
            Mode = content is null ? PuzzleMode.SlidingNumber : PuzzleMode.SlidingPicture,
            Content = content,
            Rows = preset.SlidingSize,
            Columns = preset.SlidingSize,
            Seed = seed,
            Created = now,
            Updated = now,
            Sliding = new SlidingState(SlidingBoard.Shuffle(preset, seed), numberOverlay),
        };
    }

    public static Attempt CreateJigsaw(Preset preset, ContentKey content, ulong seed, bool rotation, bool boardAssist, double aspect, Guid id, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return new Attempt
        {
            Id = id,
            Mode = PuzzleMode.Jigsaw,
            Content = content,
            Rows = preset.JigsawRows,
            Columns = preset.JigsawColumns,
            Rotation = rotation,
            Seed = seed,
            Created = now,
            Updated = now,
            Jigsaw = Core.Jigsaw.Create(preset, seed, rotation, boardAssist, aspect),
        };
    }

    /// <summary>The attempt after a legal move of a tile, which may solve it.</summary>
    public Attempt With(ImmutableArray<int> board) => this with { Sliding = Sliding! with { Board = board }, MoveCount = MoveCount + 1, IsCompleted = SlidingBoard.IsSolved(board) };

    /// <summary>The attempt after pieces were put down, which may solve it.</summary>
    public Attempt With(DropResult drop)
    {
        ArgumentNullException.ThrowIfNull(drop);
        return this with { Jigsaw = drop.State, MoveCount = MoveCount + (drop.Moved ? 1 : 0), IsCompleted = drop.State.IsComplete };
    }

    /// <summary>Throws unless everything in this attempt fits together.</summary>
    public void Validate()
    {
        InvalidStateException.Check(Preset.Find(Mode, Rows, Columns) is not null, "The size is not supported.");
        InvalidStateException.Check(Revision >= 0 && MoveCount >= 0 && BoardCamera.IsValid && PreviewCamera.IsValid && Updated >= Created, "The attempt has impossible values.");
        InvalidStateException.Check((Content is null) == (Mode == PuzzleMode.SlidingNumber), "The picture does not fit the mode.");
        if (Mode == PuzzleMode.Jigsaw)
        {
            InvalidStateException.Check(Jigsaw is not null && Sliding is null && Jigsaw.Geometry.Rows == Rows && Jigsaw.Geometry.Columns == Columns, "The jigsaw is missing.");
            Core.Jigsaw.Validate(Jigsaw!, Rotation);
            InvalidStateException.Check(Jigsaw!.IsComplete == IsCompleted, "The status does not fit the pieces.");
        }
        else
        {
            InvalidStateException.Check(Sliding is not null && Jigsaw is null && !Rotation, "The board is missing.");
            SlidingBoard.Validate(Sliding!.Board, Rows);
            InvalidStateException.Check(SlidingBoard.IsSolved(Sliding.Board) == IsCompleted, "The status does not fit the board.");
        }
    }
}
