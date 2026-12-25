using System.Globalization;
using Good.Puzzles.Content;
using Good.Puzzles.Core;

namespace Good.Puzzles.Play;

public enum LoadProblem
{
    /// <summary>Neither the save nor its backup can be read. Both are kept as they are.</summary>
    Damaged,

    /// <summary>The save was made by a newer version. It is kept as it is.</summary>
    NewerVersion,
}

/// <summary>A saved game that could not be opened. Nothing was changed.</summary>
public sealed class StateLoadException(LoadProblem problem, Exception? inner = null)
    : Exception(problem == LoadProblem.NewerVersion ? "The saved game needs a newer version of Good Puzzles." : "The saved game could not be read.", inner)
{
    public LoadProblem Problem { get; } = problem;
}

public enum LoadKind
{
    /// <summary>The latest save.</summary>
    Current,

    /// <summary>A new player without any earlier data.</summary>
    New,

    /// <summary>The save was damaged and its backup is used. The very last steps may be missing.</summary>
    Recovered,
}

public sealed record LoadedProfile(Profile Profile, LoadKind Kind);

/// <summary>
/// One player's save folder: profile.json, its backup and a temporary file. A new save is written completely beside the old
/// one, then the old one becomes the backup and the new one takes its place, using only renames. At every moment at least
/// one complete save exists.
/// </summary>
public sealed class ProfileStore
{
    public const string FileName = "profile.json";
    public const int MaxRecoveryFiles = 5;
    private const string RecoveryFolder = "recovery";
    private readonly IStateFiles _files;
    private readonly string _folder;
    private readonly string _primary;
    private readonly string _backup;
    private readonly string _temp;
    private readonly string _recovery;

    public ProfileStore(string folder, IStateFiles? files = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        _files = files ?? DiskStateFiles.Instance;
        _folder = folder;
        _primary = Path.Combine(folder, FileName);
        _backup = _primary + ".bak";
        _temp = _primary + ".tmp";
        _recovery = Path.Combine(folder, RecoveryFolder);
    }

    /// <summary>Reads the best save without changing or creating anything, for summaries. Null when there is none.</summary>
    public Profile? Peek()
    {
        var primary = Examine(_primary);
        return primary.State ?? Examine(_backup).State;
    }

    /// <summary>Opens the save of this player and repairs what an interrupted or damaged write left behind.</summary>
    public LoadedProfile Load()
    {
        var primary = Examine(_primary);
        var backup = Examine(_backup);
        if (primary.Newer || backup.Newer)
        {
            // Going on would sooner or later overwrite the newer file.
            throw new StateLoadException(LoadProblem.NewerVersion, primary.Error ?? backup.Error);
        }

        if (primary.State is { } current && (backup.State is null || backup.State.Revision <= current.Revision))
        {
            TryDeleteTemp();
            return new LoadedProfile(current, LoadKind.Current);
        }

        if (backup.State is { } older)
        {
            // Without a primary the write stopped between its two renames: that save was never confirmed, so nothing is lost.
            var interrupted = !primary.Exists;
            if (primary.Exists)
            {
                KeepForRecovery(_primary);
            }

            WriteTemp(older);
            _files.Replace(_temp, _primary);
            _files.SyncFolder(_folder);
            return new LoadedProfile(older, interrupted ? LoadKind.Current : LoadKind.Recovered);
        }

        if (primary.Exists || backup.Exists || _files.List(_recovery).Count > 0)
        {
            throw new StateLoadException(LoadProblem.Damaged, primary.Error ?? backup.Error);
        }

        // An incomplete first write never held anything that was confirmed to the player.
        return new LoadedProfile(new Profile(), LoadKind.New);
    }

    /// <summary>Stores a state durably or throws. After an exception the previous save is still complete on disk.</summary>
    public void Save(Profile state)
    {
        _files.CreateFolder(_folder);
        WriteTemp(state);
        if (_files.Exists(_primary))
        {
            _files.Replace(_primary, _backup);
        }

        _files.Replace(_temp, _primary);
        _files.SyncFolder(_folder);
    }

    private void WriteTemp(Profile state) => _files.WriteDurable(_temp, ProfileJson.Write(state));

    private (bool Exists, Profile? State, bool Newer, Exception? Error) Examine(string path)
    {
        if (!_files.Exists(path))
        {
            return default;
        }

        try
        {
            return (true, ProfileJson.Parse(_files.Read(path, StrictJson.MaxBytes)), false, null);
        }
        catch (UnsupportedVersionException ex)
        {
            return (true, null, true, ex);
        }
        catch (InvalidDataFormatException ex)
        {
            return (true, null, false, ex);
        }
    }

    /// <summary>Moves a damaged save aside. With too many of them the oldest goes; they are evidence, not saves.</summary>
    private void KeepForRecovery(string path)
    {
        _files.CreateFolder(_recovery);
        var kept = _files.List(_recovery).OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (var old in kept.Take(Math.Max(0, kept.Count - MaxRecoveryFiles + 1)))
        {
            _files.Delete(old);
        }

        var last = kept.Count == 0 ? 0 : int.TryParse(Path.GetFileNameWithoutExtension(kept[^1]), CultureInfo.InvariantCulture, out var n) ? n : kept.Count;
        _files.Replace(path, Path.Combine(_recovery, string.Create(CultureInfo.InvariantCulture, $"{last + 1:D6}.json")));
    }

    private void TryDeleteTemp()
    {
        try
        {
            if (_files.Exists(_temp))
            {
                _files.Delete(_temp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is ignored anyway and replaced by the next save.
        }
    }
}
