using Good.Frame;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Pages;

namespace Good.Puzzles.App;

public partial class App : Application
{
    private readonly GoodFrameShell _shell;

    public App(GoodFrameShell shell)
    {
        InitializeComponent();
        _shell = shell;
    }

    /// <summary>The main menu of the player whose game was just opened.</summary>
    public static Page CreateRoot()
    {
        var navigation = new NavigationPage(new HomePage());
        navigation.SetAppThemeColor(NavigationPage.BarBackgroundColorProperty, Theme.Light.Background, Theme.Dark.Background);
        navigation.SetAppThemeColor(VisualElement.BackgroundColorProperty, Theme.Light.Background, Theme.Dark.Background);
#if IOS
        // Dragging pieces must never turn into a swipe back. Back is always the button.
        navigation.HandlerChanged += (_, _) => DisableSwipeBack(navigation);
        navigation.Pushed += (_, _) => navigation.Dispatcher.Dispatch(() => DisableSwipeBack(navigation));
#endif
        return navigation;
    }

    protected override Window CreateWindow(Microsoft.Maui.IActivationState? activationState) => _shell.CreateWindow(S.AppName);

#if IOS
    private static void DisableSwipeBack(NavigationPage navigation)
    {
        var controller = navigation.Handler as UIKit.UINavigationController
            ?? (navigation.Handler as IPlatformViewHandler)?.ViewController as UIKit.UINavigationController
            ?? (navigation.CurrentPage?.Handler as IPlatformViewHandler)?.ViewController?.NavigationController;
        if (controller?.InteractivePopGestureRecognizer is { } edge)
        {
            edge.Enabled = false;
        }

        // iOS 26 also goes back on a swipe that starts anywhere.
        if (OperatingSystem.IsIOSVersionAtLeast(26) && controller?.InteractiveContentPopGestureRecognizer is { } content)
        {
            content.Enabled = false;
        }
    }
#endif
}
