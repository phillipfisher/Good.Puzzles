using Good.Frame;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using SkiaSharp.Views.Maui.Controls.Hosting;
#if WINDOWS
using Microsoft.Maui.LifecycleEvents;
#endif

namespace Good.Puzzles.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
#if WINDOWS && DEBUG
        // Tests with real players use a family database of their own.
        if (Environment.GetEnvironmentVariable("GOODFAMILY_TEST_STORE") is { Length: > 0 } store)
        {
            Good.Family.Client.FamilyClientServices.UseTestStore(store);
        }
#endif
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseSkiaSharp()
            .UseGoodFrame<PuzzleGame>("good-puzzles", Theme.Family);
#if WINDOWS
        builder.ConfigureLifecycleEvents(events => events.AddWindows(windows => windows.OnWindowCreated(WindowsWindowing.Configure)));
#endif
#if IOS
        // Texts of two lines would start at the left edge of the longer one.
        Microsoft.Maui.Handlers.ButtonHandler.Mapper.AppendToMapping("CenteredLines", (handler, _) => handler.PlatformView.TitleLabel.TextAlignment = UIKit.UITextAlignment.Center);
#endif
        return builder.Build();
    }
}
