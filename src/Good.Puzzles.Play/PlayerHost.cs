using Good.Family.Client;
using Good.Family.Core;
using Good.Frame.Players;
using Good.Puzzles.Content;
using Good.Puzzles.Core;

namespace Good.Puzzles.Play;

/// <summary>
/// Connects Good Puzzles to the shared players. Good Family owns who may play and for how long; this class only opens,
/// saves and closes the save that belongs to a player's permanent ID.
/// </summary>
/// <param name="root">A folder owned by this app.</param>
/// <param name="time">Clock for saves.</param>
/// <param name="files">Only for tests that make the disk fail.</param>
public class PlayerHost(string root, TimeProvider? time = null, IStateFiles? files = null) : IGameProfileHost
{
    private readonly PlayerFolders _folders = new(root, null, time);
    private Guid? _playerId;

    /// <summary>The running game, or null while nobody is playing.</summary>
    public PlayerGame? Game { get; private set; }

    /// <summary>Text for a player's card, for example "12 puzzles solved".</summary>
    protected virtual string? Describe(int solved) => solved == 0 ? null : $"{solved}";

    protected virtual AvatarFrame? FrameOf(string? id) => null;

    /// <summary>Called when a save could not be opened, to explain more than the shared screen can.</summary>
    protected virtual void OnLoadFailed(LoadProblem problem)
    {
    }

    /// <summary>Called when the game of a player was opened or closed.</summary>
    protected virtual void OnGameChanged()
    {
    }

    /// <summary>The pictures that any player on this device still needs, or null when a save cannot be read.</summary>
    public ProtectedPictures? ReadProtected()
    {
        var unfinished = new HashSet<ContentKey>();
        var solved = new HashSet<ContentKey>();
        try
        {
            // Also saves that were set aside when players were connected: they may come back.
            var folder = Path.GetFullPath(root);
            var saves = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, ProfileStore.FileName + "*", SearchOption.AllDirectories).Select(f => Path.GetDirectoryName(f)!).Distinct().ToList() : [];
            foreach (var profile in saves.Select(s => new ProfileStore(s, files).Peek()).Append(Game?.Profile ?? new Profile()))
            {
                if (profile is null)
                {
                    return null;
                }

                unfinished.UnionWith(profile.Attempts.Select(a => a.Content).OfType<ContentKey>());
                solved.UnionWith(profile.Records.Select(r => r.Content).OfType<ContentKey>());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return new ProtectedPictures(unfinished, solved);
    }

    public Task<GameProfileInfo> GetInfoAsync(Guid profileId, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            // Never creates anything, and a damaged save is simply not described here.
            var profile = _folders.Find(profileId) is { } folder ? new ProfileStore(folder, files).Peek() : null;
            return profile is null ? new GameProfileInfo() : new GameProfileInfo(Describe(profile.Records.Length), FrameOf(profile.EquippedFrame));
        },
        cancellationToken);

    public virtual async Task LoadAsync(ProfileSummary profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (Game is { } open)
        {
            await open.CloseAsync();
            Release();
        }

        try
        {
            Game = await PlayerGame.OpenAsync(new ProfileStore(_folders.Open(profile.Id), files), time, cancellationToken);
            _playerId = profile.Id;
            OnGameChanged();
        }
        catch (StateLoadException ex)
        {
            OnLoadFailed(ex.Problem);
            throw;
        }
    }

    public Task SaveAsync(Guid profileId, CancellationToken cancellationToken) =>
        Game is { } game && _playerId == profileId ? game.FlushAsync() : Task.CompletedTask;

    public async Task SaveAndCloseAsync(Guid profileId, SessionEndReason reason, CancellationToken cancellationToken)
    {
        // A repeated call after success has nothing left to do, and another player's game is never touched.
        if (Game is not { } game || _playerId != profileId)
        {
            return;
        }

        await game.CloseAsync();
        Release();
    }

    /// <summary>Good Puzzles never had saves without a player.</summary>
    public Task<bool> HasPreProfileDataAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<MigrationResult> MigrateAsync(MigrationRequest request, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            try
            {
                return _folders.Migrate(request);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new FamilyStoreException(FamilyStoreError.StorageFailure, "The saved puzzles could not be moved to this player yet. Nothing was changed.", ex);
            }
        },
        cancellationToken);

    private void Release()
    {
        Game?.Dispose();
        Game = null;
        _playerId = null;
        OnGameChanged();
    }
}
