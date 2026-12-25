using System.Diagnostics;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace Good.Puzzles.App.Controls;

/// <summary>A canvas in logical pixels that draws again only while something moves.</summary>
public abstract class SceneCanvas : SKCanvasView
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private bool _scheduled;

    protected SceneCanvas() => AutomationProperties.SetIsInAccessibleTree(this, false);

    public static double Now => Clock.Elapsed.TotalSeconds;

    /// <summary>Draws one frame. True while another one is needed.</summary>
    protected abstract bool Draw(SKCanvas canvas, float width, float height);

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        canvas.Save();
        canvas.Scale((float)(e.Info.Width / Width));
        var again = Draw(canvas, (float)Width, (float)Height);
        canvas.Restore();
        if (again && !_scheduled)
        {
            _scheduled = true;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(12), () =>
            {
                _scheduled = false;
                if (Handler is not null && IsVisible)
                {
                    InvalidateSurface();
                }
            });
        }
    }
}
