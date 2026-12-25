using Windows.Media.Core;
using Windows.Media.Playback;

namespace Good.Puzzles.App.Services;

public static class PlatformSound
{
    public static ISoundOutput Create() => new WindowsSound();
}

internal sealed class WindowsSound : ISoundOutput
{
    private readonly Dictionary<SoundKind, MediaPlayer> _players = [];

    public void Prepare(IReadOnlyDictionary<SoundKind, string> files)
    {
        foreach (var (kind, path) in files)
        {
            var player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.GameEffects, AutoPlay = false, Volume = 0.8, Source = MediaSource.CreateFromUri(new Uri(path)) };

            // Without this the game would answer the keyboard's media keys.
            player.CommandManager.IsEnabled = false;
            _players[kind] = player;
        }
    }

    public void Play(SoundKind kind)
    {
        if (_players.TryGetValue(kind, out var player))
        {
            player.PlaybackSession.Position = TimeSpan.Zero;
            player.Play();
        }
    }
}
