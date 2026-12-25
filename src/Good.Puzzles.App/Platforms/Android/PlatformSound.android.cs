using Android.Content;
using Android.Media;

namespace Good.Puzzles.App.Services;

public static class PlatformSound
{
    public static ISoundOutput Create() => new AndroidSound();
}

/// <summary>Game usage without audio focus, so podcasts and music from other apps keep playing.</summary>
internal sealed class AndroidSound : ISoundOutput
{
    private readonly Dictionary<SoundKind, int> _ids = [];
    private SoundPool? _pool;

    public void Prepare(IReadOnlyDictionary<SoundKind, string> files)
    {
        var attributes = new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Game)!.SetContentType(AudioContentType.Sonification)!.Build()!;
        _pool = new SoundPool.Builder()!.SetMaxStreams(3)!.SetAudioAttributes(attributes)!.Build()!;
        foreach (var (kind, path) in files)
        {
            _ids[kind] = _pool.Load(path, 1);
        }
    }

    public void Play(SoundKind kind)
    {
        if (_pool is not null && _ids.TryGetValue(kind, out var id) && ((AudioManager?)Platform.AppContext.GetSystemService(Context.AudioService))?.RingerMode is null or RingerMode.Normal)
        {
            _pool.Play(id, 0.8f, 0.8f, 1, 0, 1f);
        }
    }
}
