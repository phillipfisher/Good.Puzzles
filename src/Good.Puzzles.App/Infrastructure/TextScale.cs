namespace Good.Puzzles.App.Infrastructure;

/// <summary>The text size chosen in the system's settings, where 1 is normal. Layouts with short words side by side need it.</summary>
public static class TextScale
{
    public static double Current =>
#if ANDROID
        Platform.AppContext.Resources?.Configuration?.FontScale ?? 1;
#elif IOS
        UIKit.UIFontMetrics.DefaultMetrics.GetScaledValue(100) / 100;
#elif WINDOWS
        new Windows.UI.ViewManagement.UISettings().TextScaleFactor;
#else
        1;
#endif
}
