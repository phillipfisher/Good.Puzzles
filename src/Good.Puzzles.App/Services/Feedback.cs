namespace Good.Puzzles.App.Services;

public enum SoundKind
{
    Slide,
    Snap,
    Shake,
    Complete,
}

/// <summary>Plays short sounds without ever stopping music from other apps.</summary>
public interface ISoundOutput
{
    /// <param name="files">A file for every kind.</param>
    void Prepare(IReadOnlyDictionary<SoundKind, string> files);

    void Play(SoundKind kind);
}

/// <summary>Sounds and vibration for what the player just did. Never needed to play, and never a reason to interrupt play.</summary>
public sealed class Feedback
{
    private ISoundOutput? _output;
    private bool _started;

    /// <summary>Puts the sounds where the platforms can read them. Runs once, in the background.</summary>
    public async Task PrepareAsync()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        try
        {
            var folder = Path.Combine(FileSystem.Current.CacheDirectory, "sounds-" + AppInfo.Current.BuildString);
            Directory.CreateDirectory(folder);
            var files = new Dictionary<SoundKind, string>();
            foreach (var kind in Enum.GetValues<SoundKind>())
            {
#pragma warning disable CA1308 // File names are lowercase.
                var name = kind.ToString().ToLowerInvariant() + ".wav";
#pragma warning restore CA1308
                files[kind] = Path.Combine(folder, name);
                await using var from = await FileSystem.Current.OpenAppPackageFileAsync("sounds/" + name);
                await using var to = File.Create(files[kind]);
                await from.CopyToAsync(to);
            }

            var output = PlatformSound.Create();
            output.Prepare(files);
            _output = output;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Silent, but playable.
        }
    }

    public void Play(SoundKind kind)
    {
        var preferences = PuzzleGame.Current.Preferences;
        if (preferences.Sound)
        {
            _output?.Play(kind);
        }

        if (preferences.Haptics && kind != SoundKind.Slide)
        {
            Tap(strong: kind == SoundKind.Complete);
        }
    }

    private static void Tap(bool strong)
    {
#if ANDROID
        // Through the window: this follows the system's touch feedback setting and, unlike MAUI's API, needs no permission.
        Platform.CurrentActivity?.Window?.DecorView.PerformHapticFeedback(strong ? Android.Views.FeedbackConstants.LongPress : Android.Views.FeedbackConstants.KeyboardTap);
#else
        try
        {
            if (HapticFeedback.Default.IsSupported)
            {
                HapticFeedback.Default.Perform(strong ? HapticFeedbackType.LongPress : HapticFeedbackType.Click);
            }
        }
        catch (FeatureNotSupportedException)
        {
            // Nothing vibrates here.
        }
#endif
    }
}
