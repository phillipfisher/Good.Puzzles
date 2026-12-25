using System.Collections.Immutable;

namespace Good.Puzzles.Core;

public enum Appearance
{
    System,
    Light,
    Dark,
}

public enum Mat
{
    Default,
    HighContrast,
}

/// <summary>Follow the difficulty, or always the same.</summary>
public enum Choice
{
    Preset,
    On,
    Off,
}

public sealed record PlayerPreferences
{
    public bool Sound { get; init; } = true;

    public bool Haptics { get; init; } = true;

    public Appearance Appearance { get; init; }

    public Mat Mat { get; init; }

    public bool ShowMoveCount { get; init; }

    public Difficulty DefaultDifficulty { get; init; } = Difficulty.Easy;

    public Choice SlidingNumberOverlay { get; init; }

    public bool JigsawRotation { get; init; }

    public Choice JigsawBoardAssist { get; init; }

    public static bool Resolve(Choice choice, bool preset) => choice switch
    {
        Choice.On => true,
        Choice.Off => false,
        _ => preset,
    };
}

/// <summary>How often a configuration was solved. Playing it again never removes this.</summary>
public sealed record CompletionRecord(PuzzleMode Mode, ContentKey? Content, int Rows, int Columns, bool Rotation, int Count, DateTimeOffset First, DateTimeOffset Last, Guid LastAttempt, int? BestMoves)
{
    public PuzzleKey Key => new(Mode, Content?.Id, Content?.Version, Rows, Columns, Rotation);
}

/// <summary>The avatar frames that can be earned.</summary>
public static class Rewards
{
    public const string FirstSliding = "first-sliding";
    public const string FirstJigsaw = "first-jigsaw";
    public const string BothWays = "both-ways";
    public const string TenPictures = "ten-pictures";
    public const int ManyPictures = 10;

    public static IReadOnlyList<string> All { get; } = [FirstSliding, FirstJigsaw, BothWays, TenPictures];

    public static IEnumerable<string> EarnedBy(IReadOnlyCollection<CompletionRecord> records)
    {
        if (records.Any(r => r.Mode != PuzzleMode.Jigsaw))
        {
            yield return FirstSliding;
        }

        if (records.Any(r => r.Mode == PuzzleMode.Jigsaw))
        {
            yield return FirstJigsaw;
        }

        var pictures = records.Where(r => r.Content is not null).ToLookup(r => r.Content!.Id, r => r.Mode);
        if (pictures.Any(p => p.Contains(PuzzleMode.Jigsaw) && p.Contains(PuzzleMode.SlidingPicture)))
        {
            yield return BothWays;
        }

        if (pictures.Count >= ManyPictures)
        {
            yield return TenPictures;
        }
    }
}

/// <summary>Everything Good Puzzles knows about one player. It is always saved as a whole.</summary>
public sealed record Profile
{
    public int Revision { get; init; }

    public PlayerPreferences Preferences { get; init; } = new();

    /// <summary>Unfinished attempts, and at most the one that was just finished.</summary>
    public ImmutableArray<Attempt> Attempts { get; init; } = [];

    public ImmutableArray<CompletionRecord> Records { get; init; } = [];

    public ImmutableArray<string> EarnedFrames { get; init; } = [];

    public string? EquippedFrame { get; init; }

    /// <summary>Earned but not shown to the player yet.</summary>
    public ImmutableArray<string> PendingRewards { get; init; } = [];

    /// <summary>The unfinished attempt that was played last.</summary>
    public Attempt? ToContinue => Attempts.Where(a => !a.IsCompleted).OrderByDescending(a => a.Updated).ThenByDescending(a => a.Created).FirstOrDefault();

    public Attempt? Find(Guid id) => Attempts.FirstOrDefault(a => a.Id == id);

    public Attempt? ActiveOf(PuzzleKey key) => Attempts.FirstOrDefault(a => !a.IsCompleted && a.Key == key);

    public CompletionRecord? RecordOf(PuzzleKey key) => Records.FirstOrDefault(r => r.Key == key);

    /// <summary>Adds a new attempt. An unfinished one of the same configuration is replaced, so ask before.</summary>
    public Profile Start(Attempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return this with { Attempts = [.. Attempts.Where(a => !a.IsCompleted && a.Key != attempt.Key), attempt] };
    }

    /// <summary>
    /// Stores the next step of an attempt. The step that solves it also counts the result and earns frames, all in one
    /// change, and never twice.
    /// </summary>
    public Profile Advance(Attempt next, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (Find(next.Id) is not { IsCompleted: false } current)
        {
            return this;
        }

        // Where the player looks is stored on its own, so a step made from an older copy must not undo it.
        next = next with { BoardCamera = current.BoardCamera, PreviewCamera = current.PreviewCamera, Revision = current.Revision + 1, Updated = now > current.Updated ? now : current.Updated };
        var profile = this with { Attempts = Attempts.Replace(current, next) };
        return next.IsCompleted ? profile.Count(next) : profile;
    }

    /// <summary>Removes one unfinished attempt. Only after asking.</summary>
    public Profile Discard(Guid attempt) => this with { Attempts = Attempts.RemoveAll(a => a.Id == attempt) };

    /// <summary>Forgets the results but keeps unfinished puzzles and frames. Only after asking.</summary>
    public Profile ClearRecords() => this with { Records = [], Attempts = Attempts.RemoveAll(a => a.IsCompleted) };

    /// <summary>Forgets everything except the preferences. Only after asking.</summary>
    public Profile Reset() => new() { Revision = Revision, Preferences = Preferences };

    public Profile Equip(string? frame) => frame is null || EarnedFrames.Contains(frame) ? this with { EquippedFrame = frame } : this;

    public Profile Announce(string frame) => this with { PendingRewards = PendingRewards.Remove(frame) };

    /// <summary>Throws unless everything fits together.</summary>
    public void Validate()
    {
        InvalidStateException.Check(Revision >= 0, "The revision is not valid.");
        foreach (var attempt in Attempts)
        {
            attempt.Validate();
        }

        InvalidStateException.Check(Attempts.Select(a => a.Id).Distinct().Count() == Attempts.Length, "An attempt is repeated.");
        var active = Attempts.Where(a => !a.IsCompleted).Select(a => a.Key).ToList();
        InvalidStateException.Check(active.Distinct().Count() == active.Count, "A puzzle has two unfinished attempts.");
        foreach (var record in Records)
        {
            InvalidStateException.Check(Preset.Find(record.Mode, record.Rows, record.Columns) is not null, "A result has an unsupported size.");
            InvalidStateException.Check((record.Content is null) == (record.Mode == PuzzleMode.SlidingNumber) && (record.Mode == PuzzleMode.Jigsaw || !record.Rotation), "A result does not fit its mode.");
            InvalidStateException.Check(record.Count >= 1 && record.Last >= record.First && record.BestMoves is null or >= 0, "A result has impossible values.");
        }

        InvalidStateException.Check(Records.Select(r => r.Key).Distinct().Count() == Records.Length, "A result is repeated.");
        InvalidStateException.Check(Attempts.Where(a => a.IsCompleted).All(a => RecordOf(a.Key) is not null), "A finished attempt has no result.");
        InvalidStateException.Check(EarnedFrames.Distinct().Count() == EarnedFrames.Length && PendingRewards.Distinct().Count() == PendingRewards.Length, "A frame is repeated.");
        InvalidStateException.Check(PendingRewards.All(f => EarnedFrames.Contains(f)) && (EquippedFrame is null || EarnedFrames.Contains(EquippedFrame)), "A frame was never earned.");
    }

    private Profile Count(Attempt attempt)
    {
        var old = RecordOf(attempt.Key);
        if (old?.LastAttempt == attempt.Id)
        {
            return this;
        }

        var record = old is null
            ? new CompletionRecord(attempt.Mode, attempt.Content, attempt.Rows, attempt.Columns, attempt.Rotation, 1, attempt.Updated, attempt.Updated, attempt.Id, attempt.MoveCount)
            : old with { Count = old.Count + 1, Last = attempt.Updated > old.Last ? attempt.Updated : old.Last, LastAttempt = attempt.Id, BestMoves = Math.Min(old.BestMoves ?? int.MaxValue, attempt.MoveCount) };
        var records = old is null ? Records.Add(record) : Records.Replace(old, record);
        var earned = Rewards.EarnedBy(records).Where(f => !EarnedFrames.Contains(f)).ToList();
        return this with { Records = records, EarnedFrames = EarnedFrames.AddRange(earned), PendingRewards = PendingRewards.AddRange(earned) };
    }
}
