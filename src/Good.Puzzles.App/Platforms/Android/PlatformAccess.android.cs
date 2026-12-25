namespace Good.Puzzles.App.Infrastructure;

public static partial class PlatformAccess
{
    /// <summary>True while a screen reader or similar service controls the screen, so that canvases offer real buttons.</summary>
    public static bool NeedsButtons => ((Android.Views.Accessibility.AccessibilityManager?)Platform.AppContext.GetSystemService(Android.Content.Context.AccessibilityService))?.IsTouchExplorationEnabled == true;
}
