using Good.Puzzles.Content;
using Good.Puzzles.Core;

namespace Good.Puzzles.Play;

/// <summary>
/// The running game of one player. Every action changes <see cref="Profile"/> at once and is written shortly after,
/// together with the ones that follow quickly. A solved puzzle is written immediately. Use it from one thread; writing
/// happens elsewhere.
/// </summary>
public sealed class PlayerGame : IDisposable
{
    public static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan Checkpoint = TimeSpan.FromSeconds(60);
    private readonly ProfileStore _store;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private Profile _saved;
    private bool _waiting;

    private PlayerGame(ProfileStore store, LoadedProfile loaded, TimeProvider time)
    {
        _store = store;
        _time = time;
        _saved = Profile = loaded.Profile;
        Kind = loaded.Kind;
        _ = CheckpointAsync();
    }

    /// <summary>Raised when a write failed, worked again, or play stopped.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>What the player sees.</summary>
    public Profile Profile { get; private set; }

    public LoadKind Kind { get; }

    public bool IsSaved => ReferenceEquals(_saved, Profile);

    /// <summary>The disk refused the last write. Nothing more is accepted until <see cref="FlushAsync"/> succeeds.</summary>
    public bool SaveFailed { get; private set; }

    /// <summary>True after the session ended. Late input is dropped.</summary>
    public bool IsClosed { get; private set; }

    public bool AcceptsInput => !IsClosed && !SaveFailed;

    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Opens a player's game. A new player gets a first save at once.</summary>
    public static async Task<PlayerGame> OpenAsync(ProfileStore store, TimeProvider? time = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        var loaded = await Task.Run(
            () =>
            {
                var result = store.Load();
                if (result.Kind == LoadKind.New)
                {
                    store.Save(result.Profile);
                }

                return result;
            },
            cancellationToken);
        return new PlayerGame(store, loaded, time ?? TimeProvider.System);
    }

    /// <summary>Changes the profile, or returns false when play has stopped or the last change could not be saved.</summary>
    public bool Change(Func<Profile, Profile> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        bool urgent, wait;
        lock (_lock)
        {
            if (!AcceptsInput)
            {
                return false;
            }

            var next = change(Profile);
            if (ReferenceEquals(next, Profile))
            {
                return true;
            }

            urgent = !next.Records.Equals(Profile.Records);
            Profile = next with { Revision = Profile.Revision + 1 };
            wait = !_waiting && !urgent;
            _waiting |= wait;
        }

        if (urgent)
        {
            _ = WriteAsync();
        }
        else if (wait)
        {
            _ = SaveSoonAsync();
        }

        return true;
    }

    public bool Advance(Attempt attempt) => Change(p => p.Advance(attempt, Now));

    /// <summary>Remembers where the player looks. This alone is only written with the next change, checkpoint or pause.</summary>
    public void Look(Guid attemptId, Camera? board, Camera? preview)
    {
        lock (_lock)
        {
            if (AcceptsInput && Profile.Find(attemptId) is { } attempt && (board ?? attempt.BoardCamera, preview ?? attempt.PreviewCamera) != (attempt.BoardCamera, attempt.PreviewCamera))
            {
                var next = attempt with { BoardCamera = board ?? attempt.BoardCamera, PreviewCamera = preview ?? attempt.PreviewCamera };
                Profile = Profile with { Attempts = Profile.Attempts.Replace(attempt, next), Revision = Profile.Revision + 1 };
            }
        }
    }

    /// <summary>Returns when everything is on the disk, and throws when that is not possible. Nothing is lost by a failure.</summary>
    public async Task FlushAsync()
    {
        if (!await WriteAsync())
        {
            throw new IOException("The game could not be saved.");
        }
    }

    /// <summary>Stops play for good and saves. Can be called again after it failed.</summary>
    public async Task CloseAsync()
    {
        if (!IsClosed)
        {
            lock (_lock)
            {
                IsClosed = true;
            }

            await _closing.CancelAsync();
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }

        await FlushAsync();
    }

    public void Dispose()
    {
        _closing.Dispose();
        _writing.Dispose();
    }

    private async Task SaveSoonAsync()
    {
        try
        {
            await Task.Delay(SaveDelay, _time, _closing.Token);
        }
        catch (OperationCanceledException)
        {
            // Closing writes everything itself.
            return;
        }

        lock (_lock)
        {
            _waiting = false;
        }

        await WriteAsync();
    }

    private async Task CheckpointAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(Checkpoint, _time, _closing.Token);
                await WriteAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Closed.
        }
    }

    private async Task<bool> WriteAsync()
    {
        bool failed;
        var before = SaveFailed;
        await _writing.WaitAsync();
        try
        {
            Profile next;
            lock (_lock)
            {
                next = Profile;
            }

            failed = !ReferenceEquals(next, _saved) && !await Task.Run(() => TrySave(next));
            lock (_lock)
            {
                _saved = failed ? _saved : next;
                SaveFailed = failed;
            }
        }
        finally
        {
            _writing.Release();
        }

        if (failed != before)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }

        return !failed;
    }

    private bool TrySave(Profile profile)
    {
        try
        {
            _store.Save(profile);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            return false;
        }
    }
}
