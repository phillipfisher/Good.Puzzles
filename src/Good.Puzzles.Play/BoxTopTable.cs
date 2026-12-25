using Good.Puzzles.Core;
using SkiaSharp;

namespace Good.Puzzles.Play;

/// <summary>The whole picture with a view of its own. Nothing that happens here reaches the game.</summary>
public sealed class BoxTopTable(PuzzleImage image) : Table
{
    protected override float Slop => 8;

    protected override (double Min, double Max) ZoomRange => (1, 8);

    public bool IsZoomed => Camera.Zoom > 1.01;

    internal static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    protected override bool Draw(SKCanvas canvas, double now)
    {
        var (a, b) = (ToScreen(new(0, 0)), ToScreen(new(1, 1)));
        canvas.DrawImage(image.Image, new SKRect(a.X, a.Y, b.X, b.Y), Smooth);
        return false;
    }

    protected override Box FitBounds() => new(0, 0, 1, 1);

    protected override Camera Limit(Camera camera) => LimitToBoard(camera);

    protected override void Tap(SKPoint point)
    {
    }

    protected override Grip Begin(SKPoint start, SKPoint now) => Grip.View;
}
