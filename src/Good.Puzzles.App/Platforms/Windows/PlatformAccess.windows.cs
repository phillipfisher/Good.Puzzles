namespace Good.Puzzles.App.Infrastructure;

public static partial class PlatformAccess
{
    /// <summary>True while a screen reader or similar service controls the screen, so that canvases offer real buttons.</summary>
    public static bool NeedsButtons => SystemParametersInfo(0x0046, 0, out var on, 0) && on != 0;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}
