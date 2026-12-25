namespace Good.Puzzles.App.Infrastructure;

public enum AppKey
{
    Back,
    Up,
    Right,
    Down,
    Left,
    Place,
    Rotate,
    BoxTop,
    Fit,
    ZoomIn,
    ZoomOut,
}

/// <summary>Keyboard commands from the platforms for the visible page.</summary>
public static class AppKeys
{
    public static Func<AppKey, bool>? Handler { get; set; }

    public static bool Send(AppKey key) => Handler?.Invoke(key) == true;
}
