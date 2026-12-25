namespace Good.Puzzles.Core;

public enum PuzzleMode
{
    SlidingPicture,
    SlidingNumber,
    Jigsaw,
}

public enum Difficulty
{
    Beginner,
    Easy,
    Medium,
    Hard,
    Expert,
    Master,
}

/// <summary>Size and starting options of each difficulty.</summary>
public sealed record Preset(Difficulty Difficulty, int SlidingSize, int JigsawRows, int JigsawColumns, int ShuffleSteps)
{
    public static IReadOnlyList<Preset> All { get; } =
    [
        new(Difficulty.Beginner, 2, 2, 2, 8),
        new(Difficulty.Easy, 3, 3, 4, 50),
        new(Difficulty.Medium, 4, 5, 6, 140),
        new(Difficulty.Hard, 5, 8, 10, 300),
        new(Difficulty.Expert, 6, 12, 12, 500),
        new(Difficulty.Master, 8, 16, 16, 1000),
    ];

    public int Pieces => JigsawRows * JigsawColumns;

    /// <summary>Board placement helps in the two smallest jigsaws unless the player decided otherwise.</summary>
    public bool DefaultBoardAssist => Difficulty <= Difficulty.Easy;

    public bool DefaultNumberOverlay => Difficulty == Difficulty.Beginner;

    public static Preset Of(Difficulty difficulty) => All[(int)difficulty];

    public static Preset? Find(PuzzleMode mode, int rows, int columns) => All.FirstOrDefault(p => p.Size(mode) == (rows, columns));

    public (int Rows, int Columns) Size(PuzzleMode mode) => mode == PuzzleMode.Jigsaw ? (JigsawRows, JigsawColumns) : (SlidingSize, SlidingSize);
}

/// <summary>A state that breaks the rules. It is reported and never repaired silently.</summary>
public sealed class InvalidStateException(string message) : Exception(message)
{
    internal static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidStateException(message);
        }
    }
}
