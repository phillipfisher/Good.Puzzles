using Good.Puzzles.Core;
using SkiaSharp;

namespace Good.Puzzles.Play;

/// <summary>The colors around the picture. The picture itself is never tinted.</summary>
public sealed record TableColors(SKColor Mat, SKColor Board, SKColor Line, SKColor Edge, SKColor Accent, SKColor OnAccent, SKColor Tile, SKColor TileText)
{
    public static TableColors Light { get; } = new(Of("#EFE8DA"), Of("#E1D7C3"), Of("#8C7F68"), Of("#90332C22"), Of("#5B2BC7"), SKColors.White, Of("#7A45E0"), SKColors.White);

    public static TableColors Dark { get; } = new(Of("#2A2926"), Of("#383632"), Of("#A39C8E"), Of("#B0100F0E"), Of("#CDB6FF"), Of("#101344"), Of("#B797FF"), Of("#101344"));

    public static TableColors LightContrast { get; } = new(SKColors.White, Of("#E6E6E6"), SKColors.Black, SKColors.Black, Of("#3A0CA3"), SKColors.White, Of("#101344"), SKColors.White);

    public static TableColors DarkContrast { get; } = new(SKColors.Black, Of("#262626"), SKColors.White, SKColors.White, Of("#FFE14D"), SKColors.Black, SKColors.White, SKColors.Black);

    public static TableColors Of(bool dark, Mat mat) => mat == Core.Mat.HighContrast ? dark ? DarkContrast : LightContrast : dark ? Dark : Light;

    private static SKColor Of(string hex) => SKColor.Parse(hex);
}

/// <summary>A picture decoded once and shared by all pieces and tiles.</summary>
public sealed class PuzzleImage : IDisposable
{
    private PuzzleImage(SKImage image) => Image = image;

    public SKImage Image { get; }

    public static PuzzleImage Decode(ReadOnlyMemory<byte> jpeg)
    {
        using var data = SKData.CreateCopy(jpeg.Span);
        using var bitmap = SKBitmap.Decode(data) ?? throw new Content.InvalidDataFormatException("The picture could not be decoded.");
        bitmap.SetImmutable();
        return new PuzzleImage(SKImage.FromBitmap(bitmap));
    }

    public void Dispose() => Image.Dispose();
}

/// <summary>
/// What a player sees and touches, in device-independent pixels. It decides what the fingers mean: tapping, dragging an
/// object, moving the view, or zooming with two fingers. A second finger always cancels a drag without dropping anything.
/// </summary>
public abstract class Table : IDisposable
{
    private const double CameraSeconds = 0.35;
    private readonly Dictionary<long, SKPoint> _fingers = [];
    private Gesture _gesture;
    private SKPoint _start;
    private SKPoint _last;
    private Vector _anchor;
    private float _distance;
    private double _zoom;
    private (Camera From, double Start)? _flight;

    private enum Gesture
    {
        None,
        Undecided,
        Drag,
        Pan,
        Pinch,

        /// <summary>Everything until all fingers are lifted belongs to something that is already over.</summary>
        Over,
    }

    protected enum Grip
    {
        Nothing,
        Thing,
        View,
    }

    /// <summary>Raised when something has to be drawn again.</summary>
    public event Action? Invalidated;

    /// <summary>Raised when the player moved or zoomed the view.</summary>
    public event Action<Camera>? CameraMoved;

    public TableColors Colors { get; set; } = TableColors.Light;

    public bool ReduceMotion { get; set; }

    public bool AcceptsInput { get; set; } = true;

    /// <summary>Shows everything as soon as the size is known, for a puzzle that was never looked at.</summary>
    public bool StartFitted { get; set; }

    public Camera Camera { get; private set; } = Camera.Default;

    public float Width { get; private set; }

    public float Height { get; private set; }

    /// <summary>Pixels per board width.</summary>
    public double Scale => Math.Max(1, Math.Min(Width, Height)) * Camera.Zoom;

    public bool IsTouched => _fingers.Count > 0;

    protected abstract float Slop { get; }

    protected abstract (double Min, double Max) ZoomRange { get; }

    protected bool IsDragging => _gesture == Gesture.Drag;

    /// <summary>True while the view itself moves or zooms.</summary>
    protected bool IsViewMoving => _flight is not null || _gesture is Gesture.Pan or Gesture.Pinch;

    /// <summary>Starts with a saved view.</summary>
    public void Look(Camera camera)
    {
        _flight = null;
        Camera = Limit(camera);
        Invalidate();
    }

    /// <summary>Shows everything.</summary>
    public void Fit()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        var bounds = FitBounds();
        const double Padding = 14;
        var zoom = Math.Min(Math.Max(40, Width - (2 * Padding)) / bounds.Width, Math.Max(40, Height - (2 * Padding)) / bounds.Height) / Math.Min(Width, Height);
        var target = Limit(new Camera(bounds.Center.X, bounds.Center.Y, zoom));
        _flight = ReduceMotion ? null : (Camera, double.NaN);
        Camera = target;
        CameraMoved?.Invoke(Camera);
        Invalidate();
    }

    public void ZoomBy(double factor)
    {
        _flight = null;
        ZoomAt(new SKPoint(Width / 2, Height / 2), Camera.Zoom * factor);
        CameraMoved?.Invoke(Camera);
    }

    public Vector ToWorld(SKPoint point) => new(((point.X - (Width / 2)) / Scale) + Camera.CenterX, ((point.Y - (Height / 2)) / Scale) + Camera.CenterY);

    public SKPoint ToScreen(Vector world) => new((float)((world.X - Camera.CenterX) * Scale) + (Width / 2), (float)((world.Y - Camera.CenterY) * Scale) + (Height / 2));

    /// <param name="id">The finger or mouse.</param>
    /// <param name="point">Where.</param>
    /// <param name="pan">True for the right or middle mouse button, which always moves the view.</param>
    public void Press(long id, SKPoint point, bool pan = false)
    {
        if (!AcceptsInput)
        {
            return;
        }

        _flight = null;
        _fingers[id] = point;
        switch (_fingers.Count)
        {
            case 1:
                _start = _last = point;
                _gesture = pan ? Gesture.Pan : Gesture.Undecided;
                break;
            case 2:
                if (_gesture == Gesture.Drag)
                {
                    CancelDrag();
                }

                StartPinch();
                break;
            default:
                _gesture = Gesture.Over;
                break;
        }
    }

    public void MoveTo(long id, SKPoint point)
    {
        if (!_fingers.ContainsKey(id))
        {
            return;
        }

        _fingers[id] = point;
        if (_gesture == Gesture.Undecided && SKPoint.Distance(_start, point) > Slop)
        {
            _gesture = Begin(_start, point) switch
            {
                Grip.Thing => Gesture.Drag,
                Grip.View => Gesture.Pan,
                _ => Gesture.Over,
            };
        }

        switch (_gesture)
        {
            case Gesture.Drag:
                Drag(ToWorld(point) - ToWorld(_start));
                Invalidate();
                break;
            case Gesture.Pan:
                var by = ToWorld(_last) - ToWorld(point);
                _last = point;
                Camera = Limit(Camera with { CenterX = Camera.CenterX + by.X, CenterY = Camera.CenterY + by.Y });
                Invalidate();
                break;
            case Gesture.Pinch:
                var (center, distance) = Spread();
                Camera = Camera with { Zoom = Math.Clamp(_zoom * distance / _distance, ZoomRange.Min, ZoomRange.Max) };
                KeepUnder(center, _anchor);
                Invalidate();
                break;
        }

        if (_gesture != Gesture.Pan)
        {
            _last = point;
        }
    }

    public void Release(long id, SKPoint point)
    {
        if (!_fingers.ContainsKey(id))
        {
            return;
        }

        MoveTo(id, point);
        _fingers.Remove(id);
        var gesture = _gesture;
        _gesture = _fingers.Count == 0 ? Gesture.None : Gesture.Over;
        switch (gesture)
        {
            case Gesture.Undecided:
                Tap(point);
                break;
            case Gesture.Drag:
                EndDrag();
                break;
            case Gesture.Pan or Gesture.Pinch:
                CameraMoved?.Invoke(Camera);
                break;
        }

        Invalidate();
    }

    /// <summary>Ends every gesture as if it had never started. The view stays.</summary>
    public void Cancel()
    {
        if (_gesture == Gesture.Drag)
        {
            CancelDrag();
        }

        _fingers.Clear();
        _gesture = Gesture.None;
        Invalidate();
    }

    public void Wheel(SKPoint point, double steps)
    {
        if (AcceptsInput && _gesture == Gesture.None)
        {
            _flight = null;
            ZoomAt(point, Camera.Zoom * Math.Pow(1.15, steps));
            CameraMoved?.Invoke(Camera);
        }
    }

    /// <summary>Draws one frame. True while something still moves.</summary>
    public bool Render(SKCanvas canvas, float width, float height, double now)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (width != Width || height != Height)
        {
            // Rotating the device keeps the middle of the view; a gesture would jump.
            var first = Width <= 0;
            (Width, Height) = (width, height);
            if (!first)
            {
                Cancel();
            }

            Camera = Limit(Camera);
            if (first && StartFitted)
            {
                Fit();
                _flight = null;
            }
        }

        var target = Camera;
        if (_flight is { } flight)
        {
            if (double.IsNaN(flight.Start))
            {
                flight = (flight.From, now);
                _flight = flight;
            }

            var t = Ease((now - flight.Start) / CameraSeconds);
            Camera = new Camera(Mix(flight.From.CenterX, target.CenterX, t), Mix(flight.From.CenterY, target.CenterY, t), Math.Exp(Mix(Math.Log(flight.From.Zoom), Math.Log(target.Zoom), t)));
            if (t >= 1)
            {
                _flight = null;
            }
        }

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, width, height));
        canvas.Clear(Colors.Mat);
        var again = Draw(canvas, now);
        canvas.Restore();
        Camera = target;
        return again || _flight is not null;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected static double Ease(double t) => 1 - Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    protected static double Mix(double from, double to, double t) => from + ((to - from) * t);

    protected virtual void Dispose(bool disposing)
    {
    }

    protected void Invalidate() => Invalidated?.Invoke();

    protected abstract bool Draw(SKCanvas canvas, double now);

    protected abstract Box FitBounds();

    /// <summary>Keeps the view where there is something to see.</summary>
    protected abstract Camera Limit(Camera camera);

    protected abstract void Tap(SKPoint point);

    /// <summary>Decides what a finger that started to move holds.</summary>
    protected abstract Grip Begin(SKPoint start, SKPoint now);

    protected virtual void Drag(Vector by)
    {
    }

    protected virtual void EndDrag()
    {
    }

    protected virtual void CancelDrag()
    {
    }

    /// <summary>For content that is exactly the board: centered when it fits, otherwise never past its border.</summary>
    protected Camera LimitToBoard(Camera camera)
    {
        var zoom = Math.Clamp(camera.Zoom, ZoomRange.Min, ZoomRange.Max);
        var scale = Math.Max(1, Math.Min(Width, Height)) * zoom;
        return new Camera(Within(camera.CenterX, Width / scale), Within(camera.CenterY, Height / scale), zoom);

        static double Within(double center, double view) => view >= 1 ? 0.5 : Math.Clamp(center, view / 2, 1 - (view / 2));
    }

    private void StartPinch()
    {
        _gesture = Gesture.Pinch;
        (var center, _distance) = Spread();
        _anchor = ToWorld(center);
        _zoom = Camera.Zoom;
    }

    private (SKPoint Center, float Distance) Spread()
    {
        var points = _fingers.Values.Take(2).ToArray();
        return (new SKPoint((points[0].X + points[1].X) / 2, (points[0].Y + points[1].Y) / 2), Math.Max(20, SKPoint.Distance(points[0], points[1])));
    }

    private void ZoomAt(SKPoint point, double zoom)
    {
        var world = ToWorld(point);
        Camera = Camera with { Zoom = Math.Clamp(zoom, ZoomRange.Min, ZoomRange.Max) };
        KeepUnder(point, world);
        Invalidate();
    }

    private void KeepUnder(SKPoint point, Vector world)
    {
        var by = world - ToWorld(point);
        Camera = Limit(Camera with { CenterX = Camera.CenterX + by.X, CenterY = Camera.CenterY + by.Y });
    }
}
