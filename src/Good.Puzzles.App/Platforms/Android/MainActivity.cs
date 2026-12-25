using Android.App;
using Android.Content.PM;
using Android.Views;
using Good.Puzzles.App.Infrastructure;

namespace Good.Puzzles.App;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
public class MainActivity : MauiAppCompatActivity
{
    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        AppKey? key = keyCode switch
        {
            Keycode.Escape => AppKey.Back,
            Keycode.DpadUp => AppKey.Up,
            Keycode.DpadRight => AppKey.Right,
            Keycode.DpadDown => AppKey.Down,
            Keycode.DpadLeft => AppKey.Left,
            Keycode.P => AppKey.Place,
            Keycode.R => AppKey.Rotate,
            Keycode.B => AppKey.BoxTop,
            Keycode.F => AppKey.Fit,
            Keycode.Plus or Keycode.Equals => AppKey.ZoomIn,
            Keycode.Minus => AppKey.ZoomOut,
            _ => null,
        };
        return (key is { } command && AppKeys.Send(command)) || base.OnKeyDown(keyCode, e);
    }
}
