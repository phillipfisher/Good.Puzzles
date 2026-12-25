using AVFoundation;
using Foundation;

namespace Good.Puzzles.App.Services;

public static class PlatformSound
{
    public static ISoundOutput Create() => new IosSound();
}

/// <summary>Ambient session: mixes with other audio and follows the silent switch.</summary>
internal sealed class IosSound : ISoundOutput
{
    private readonly Dictionary<SoundKind, AVAudioPlayer> _players = [];

    public void Prepare(IReadOnlyDictionary<SoundKind, string> files)
    {
        AVAudioSession.SharedInstance().SetCategory(AVAudioSessionCategory.Ambient, AVAudioSessionCategoryOptions.MixWithOthers, out _);
        foreach (var (kind, path) in files)
        {
            if (AVAudioPlayer.FromUrl(NSUrl.FromFilename(path), out _) is { } player)
            {
                player.Volume = 0.8f;
                player.PrepareToPlay();
                _players[kind] = player;
            }
        }
    }

    public void Play(SoundKind kind)
    {
        if (_players.TryGetValue(kind, out var player))
        {
            player.CurrentTime = 0;
            player.Play();
        }
    }
}
