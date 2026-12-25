using Good.Family.Client;
using Good.Family.Core;
using Good.Frame;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;

namespace Good.Puzzles.App.Services;

/// <summary>Good Puzzles as Good.Frame sees it, and what the pages share: the pictures, the frames and the current player's game.</summary>
public sealed class PuzzleGame : PlayerHost, IGoodGame
{
    private IReadOnlyList<AvatarFrame>? _frames;

    public PuzzleGame()
        : base(Path.Combine(FileSystem.Current.AppDataDirectory, "players-data"))
    {
        Current = this;
        // Only the official address answers, so an answer that points elsewhere is refused.
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(2) };
        Library = new PuzzleLibrary(new LibraryDevice(
            Path.Combine(FileSystem.Current.AppDataDirectory, "library"),
            path => FileSystem.Current.OpenAppPackageFileAsync("puzzles/" + path),
            Connect,
            http,
            ReadProtected,
            TimeProvider.System));
    }

    public static PuzzleGame Current { get; private set; } = null!;

    public PuzzleLibrary Library { get; }

    public Feedback Feedback { get; } = new();

    public IReadOnlyList<AvatarFrame> Frames => _frames ??= [.. Rewards.All.Select(id => new AvatarFrame(id, Text.FrameName(id), ImageSource.FromStream(_ => FileSystem.Current.OpenAppPackageFileAsync($"frames/{id}.png"))))];

    public PlayerPreferences Preferences => Game?.Profile.Preferences ?? new PlayerPreferences();

    public bool ReduceMotion => PlatformMotion.IsReduceMotionEnabled();

    /// <summary>True once after a damaged save was replaced by its backup.</summary>
    public bool HasRecoveryNotice { get; set; }

    /// <summary>The name of the picture of a save, also when an older version of it is used.</summary>
    public string TitleOf(ContentKey? content) => content is null ? S.NumberPuzzle : Library.Pictures.FirstOrDefault(p => p.Entry.Info.Id == content.Id)?.Entry.Info.Title ?? S.PictureProblem;

    public override async Task LoadAsync(ProfileSummary profile, CancellationToken cancellationToken)
    {
        try
        {
            await Library.InitializeAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataFormatException or IOException)
        {
            Tell(S.ContentDamagedTitle, S.ContentDamagedText);
            throw;
        }

        await base.LoadAsync(profile, cancellationToken);
        HasRecoveryNotice = Game?.Kind == LoadKind.Recovered;
        _ = Feedback.PrepareAsync();
    }

    public Page CreateMainPage(ProfileSummary player)
    {
        Theme.Apply(Preferences.Appearance);
        return App.CreateRoot();
    }

    protected override string? Describe(int solved) => solved switch
    {
        0 => null,
        1 => S.ProgressOne,
        _ => Text.Format(S.ProgressMany, solved),
    };

    protected override AvatarFrame? FrameOf(string? id) => id is null ? null : Frames.FirstOrDefault(f => f.Id == id);

    protected override void OnLoadFailed(LoadProblem problem) => Tell(S.SaveDamagedTitle, problem == LoadProblem.NewerVersion ? S.SaveNewerText : S.SaveDamagedText);

    protected override void OnGameChanged()
    {
        if (Game is null)
        {
            MainThread.BeginInvokeOnMainThread(() => Theme.Apply(Appearance.System));
        }
    }

    private static Connection Connect()
    {
        if (Connectivity.Current.NetworkAccess is not (NetworkAccess.Internet or NetworkAccess.ConstrainedInternet))
        {
            return Connection.None;
        }

        // Anything unknown may cost money.
        return Connectivity.Current.ConnectionProfiles.Any(p => p is ConnectionProfile.WiFi or ConnectionProfile.Ethernet) ? Connection.Free : Connection.Cellular;
    }

    /// <summary>Explains above the shared screen, which itself only knows that opening failed. Does not wait.</summary>
    private static void Tell(string title, string message) => MainThread.BeginInvokeOnMainThread(async () =>
    {
        if (Application.Current?.Windows.FirstOrDefault()?.Page is { } page)
        {
            await page.DisplayAlertAsync(title, message, S.Ok);
        }
    });
}
