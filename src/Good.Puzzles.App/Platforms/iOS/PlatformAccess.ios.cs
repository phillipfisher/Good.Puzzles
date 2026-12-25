namespace Good.Puzzles.App.Infrastructure;

public static partial class PlatformAccess
{
    /// <summary>True while a screen reader or similar service controls the screen, so that canvases offer real buttons.</summary>
    public static bool NeedsButtons => UIKit.UIAccessibility.IsVoiceOverRunning || UIKit.UIAccessibility.IsSwitchControlRunning;
}
