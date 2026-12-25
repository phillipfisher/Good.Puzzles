using Good.Puzzles.Core;
using SkiaSharp;

namespace Good.Puzzles.Play;

/// <summary>A jigsaw on its mat: drag pieces, or tap one and then the place where it should go.</summary>
public sealed class JigsawTable : Table
{
    // Skia compares path points with a fixed tolerance, so shapes are not drawn in units from 0 to 1.
    private const float Unit = 1024;
    private const double ShakeSeconds = 0.4;
    private const double FlashSeconds = 0.45;
    private const double RevealSeconds = 0.6;
    private const float FingerReach = 11;
    private const int SmallSteps = 4;

    /// <summary>What a moving view keeps ready beyond each side, as a part of its size.</summary>
    private const float StillRoom = 0.2f;
    private readonly PuzzleImage _image;
    private readonly SKShader _shader;
    private readonly SKPaint _fill = new() { IsAntialias = true };
    private readonly SKPaint _line = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPaint _shade = new() { IsAntialias = true };
    private readonly Dictionary<(int Id, int Count), Shape> _shapes = [];
    private readonly Dictionary<int, Vector> _shaken = [];
    private JigsawGroup[] _order = [];
    private (int Id, Vector From, Vector By)? _drag;
    private double _shakeStart;
    private (int Piece, double Start)? _flash;
    private double? _revealed;
    private int? _selectedPiece;
    private SKImage? _still;
    private object? _stillKey;
    private Camera _stillCamera = Camera.Default;

    public JigsawTable(PuzzleImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        _image = image;
        _shader = image.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, BoxTopTable.Smooth, SKMatrix.CreateScale(Unit / image.Image.Width, Unit / image.Image.Height));
    }

    /// <summary>The player put something down. The page stores the state and answers with <see cref="Show"/>.</summary>
    public event Action<DropResult>? Dropped;

    /// <summary>Raised when another piece was chosen, or none.</summary>
    public event Action? SelectionChanged;

    public JigsawState? State { get; private set; }

    /// <summary>The chosen piece. It stays the same when its group grows.</summary>
    public int? SelectedPiece
    {
        get => _selectedPiece;
        set
        {
            var piece = value is { } p && State is { IsComplete: false } state && state.GroupOf(p) is { Placed: false } group && !state.IsHidden(group) ? value : null;
            if (piece != _selectedPiece)
            {
                _selectedPiece = piece;
                SelectionChanged?.Invoke();
                Invalidate();
            }
        }
    }

    public JigsawGroup? Selected => SelectedPiece is { } piece ? State!.GroupOf(piece) : null;

    /// <summary>Drawing passes that covered everything, for performance checks.</summary>
    public int FullDraws { get; private set; }

    protected override float Slop => 8;

    protected override (double Min, double Max) ZoomRange => (0.05, 14);

    /// <summary>How close a dropped group must be, for the current zoom.</summary>
    public double SnapDistance => Jigsaw.SnapDistance(State!.Geometry, Scale);

    public void Show(JigsawState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var before = State;
        State = state;
        _drag = null;
        _shaken.Clear();
        if (before is not null && before.ShakeCounter != state.ShakeCounter && !ReduceMotion)
        {
            foreach (var group in state.Groups)
            {
                if (before.Find(group.Id) is { } old && old.Offset != group.Offset)
                {
                    _shaken[group.Id] = old.Offset;
                }
            }

            _shakeStart = double.NaN;
        }

        // Ordered once here, not in every frame: what lies on the board is always below the rest.
        _order = [.. state.Groups.Where(g => !state.IsHidden(g)).OrderBy(g => !g.Placed).ThenBy(g => g.Z).ThenBy(g => g.Id)];
        var alive = state.Groups.Select(KeyOf).ToHashSet();
        foreach (var key in _shapes.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            _shapes.Remove(key, out var shape);
            shape!.Dispose();
        }

        if (state.IsComplete != (_revealed is not null))
        {
            _revealed = state.IsComplete ? (ReduceMotion || before is null ? 0 : double.NaN) : null;
        }

        SelectedPiece = _selectedPiece;
        Invalidate();
    }

    /// <summary>Lights up the group of a piece for a moment.</summary>
    public void Flash(int piece)
    {
        _flash = ReduceMotion ? null : (piece, double.NaN);
        Invalidate();
    }

    /// <summary>Moves the chosen group one step without joining anything: a whole piece while the way is long, otherwise a quarter.</summary>
    public void Nudge(int x, int y)
    {
        if (Selected is { } group)
        {
            var way = WayToFit() ?? default;
            var step = SmallStep * ((way.X * x) + (way.Y * y) > (SmallSteps - 0.5) * SmallStep ? SmallSteps : 1);
            Finish(group.Id, group.Offset + new Vector(x * step, y * step), 0);
        }
    }

    /// <summary>How often each arrow has to be pressed until the chosen group fits. Negative is left and up.</summary>
    public (int X, int Y)? StepsToFit()
    {
        return WayToFit() is { } way ? (Presses(way.X), Presses(way.Y)) : null;

        int Presses(double length)
        {
            var (large, small) = Math.DivRem((int)Math.Round(Math.Abs(length) / SmallStep), SmallSteps);
            return Math.Sign(length) * (large + small);
        }
    }

    /// <summary>Puts the chosen group down where it is, so that it can join.</summary>
    public void Place()
    {
        if (Selected is { } group)
        {
            Finish(group.Id, group.Offset, GenerousSnap);
        }
    }

    public void Rotate()
    {
        if (Selected is { } group && SelectedPiece is { } piece)
        {
            var state = Jigsaw.BringToFront(State!, group.Id);
            Dropped?.Invoke(Jigsaw.Rotate(state, group.Id, group.ToWorld(state.Geometry.CellOf(piece).Center), SnapDistance));
        }
    }

    /// <summary>Where the chosen group would have to go to fit the closest group it belongs to. Null when none is upright with it.</summary>
    public Vector? WayToFit()
    {
        if (State is not { } state || Selected is not { } group)
        {
            return null;
        }

        var targets = group.Members.SelectMany(state.Geometry.Neighbors).Select(n => state.GroupOf(n.Piece)).Where(o => o.Id != group.Id && o.Q == group.Q && !state.IsHidden(o)).Select(o => o.Offset - group.Offset);
        if (state.BoardAssist && group.Q == 0)
        {
            targets = targets.Append(default(Vector) - group.Offset);
        }

        return targets.OrderBy(w => w.Length).Select(w => (Vector?)w).FirstOrDefault();
    }

    /// <summary>The loose group whose shape is under a point, the front one first.</summary>
    public JigsawGroup? GroupAt(SKPoint point)
    {
        var exact = Hit(ToWorld(point));
        for (var i = 0; exact is null && i < 8; i++)
        {
            // Fingers are less exact than small pieces.
            var (sin, cos) = Math.SinCos(i * Math.PI / 4);
            exact = Hit(ToWorld(point + new SKPoint((float)(cos * FingerReach), (float)(sin * FingerReach))));
        }

        return exact;
    }

    public void Reveal(int piece)
    {
        var center = State!.GroupOf(piece).ToWorld(State.Geometry.CellOf(piece).Center);
        var at = ToScreen(center);
        if (at.X < 40 || at.Y < 40 || at.X > Width - 40 || at.Y > Height - 40)
        {
            Look(Camera with { CenterX = center.X, CenterY = center.Y });
        }
    }

    protected override bool Draw(SKCanvas canvas, double now)
    {
        if (State is not { } state)
        {
            return false;
        }

        var again = false;
        var reveal = 0.0;
        if (_revealed is { } start)
        {
            if (double.IsNaN(start))
            {
                _revealed = start = now;
            }

            reveal = Ease((now - start) / RevealSeconds);
            again |= reveal < 1;
        }

        var shake = 1.0;
        if (_shaken.Count > 0)
        {
            _shakeStart = double.IsNaN(_shakeStart) ? now : _shakeStart;
            shake = Ease((now - _shakeStart) / ShakeSeconds);
            if (shake >= 1)
            {
                _shaken.Clear();
            }

            again = true;
        }

        if (_drag is { } drag && state.Find(drag.Id) is { } held)
        {
            // Everything except the dragged group stands still, so it is drawn once and then only copied.
            DrawStill(canvas, state, held.Id);
            DrawGroup(canvas, state, held with { Offset = drag.From + drag.By }, lifted: true);
        }
        else if (reveal == 0 && _shaken.Count == 0 && IsViewMoving)
        {
            DrawStill(canvas, state, null);
        }
        else if (reveal < 1)
        {
            DropStill();
            DrawBoard(canvas);
            DrawGroups(canvas, state, null, shake, 0, 0);
        }

        if (Selected is { } selected && _drag is null)
        {
            Outline(canvas, state, selected, Colors.OnAccent, 6);
            Outline(canvas, state, selected, Colors.Accent, 3);
        }

        if (_flash is { } flash)
        {
            flash.Start = double.IsNaN(flash.Start) ? now : flash.Start;
            var t = (now - flash.Start) / FlashSeconds;
            _flash = t < 1 ? flash : null;
            if (t < 1 && !state.IsComplete)
            {
                Outline(canvas, state, state.GroupOf(flash.Piece), Colors.Accent.WithAlpha((byte)(255 * (1 - t))), 4);
                again = true;
            }
        }

        if (reveal > 0)
        {
            var (a, b) = (ToScreen(new(0, 0)), ToScreen(new(1, 1)));
            _fill.Shader = null;
            _fill.Color = SKColors.White.WithAlpha((byte)(255 * reveal));
            canvas.DrawImage(_image.Image, new SKRect(a.X, a.Y, b.X, b.Y), BoxTopTable.Smooth, _fill);
        }

        return again;
    }

    protected override Box FitBounds() => State is { IsComplete: false } state ? state.VisibleBounds() : new Box(0, 0, 1, 1);

    protected override Camera Limit(Camera camera)
    {
        // The middle of the view stays above the board or a piece's surroundings, so nobody gets lost on an empty mat.
        var area = State?.VisibleBounds() ?? new Box(0, 0, 1, 1);
        return new Camera(Math.Clamp(camera.CenterX, area.Left, area.Right), Math.Clamp(camera.CenterY, area.Top, area.Bottom), Math.Clamp(camera.Zoom, ZoomRange.Min, ZoomRange.Max));
    }

    protected override void Tap(SKPoint point)
    {
        if (State is not { IsComplete: false } state)
        {
            return;
        }

        var world = ToWorld(point);
        var hit = GroupAt(point);
        if (hit is not null && hit.Id != Selected?.Id)
        {
            SelectedPiece = PieceAt(state, hit, world);
        }
        else if (hit is not null)
        {
            SelectedPiece = null;
        }
        else if (Selected is { } group && SelectedPiece is { } piece)
        {
            // A tap is less exact than a drag, so it may be a third of a piece off.
            Finish(group.Id, world - state.Geometry.CellOf(piece).Center.Turn(group.Q), GenerousSnap);
            SelectedPiece = null;
        }
    }

    protected override Grip Begin(SKPoint start, SKPoint now)
    {
        if (State is not { IsComplete: false } state || GroupAt(start) is not { } group)
        {
            return Grip.View;
        }

        if (Selected is { } selected && selected.Id != group.Id)
        {
            SelectedPiece = null;
        }

        _shaken.Clear();
        _drag = (group.Id, group.Offset, default);
        return Grip.Thing;
    }

    protected override void Drag(Vector by)
    {
        if (_drag is { } drag)
        {
            _drag = drag with { By = by };
        }
    }

    protected override void EndDrag()
    {
        if (_drag is { } drag)
        {
            Finish(drag.Id, drag.From + drag.By, SnapDistance);
        }

        CancelDrag();
    }

    protected override void CancelDrag()
    {
        _drag = null;
        DropStill();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DropStill();
            foreach (var shape in _shapes.Values)
            {
                shape.Dispose();
            }

            _shapes.Clear();
            _shader.Dispose();
            _fill.Dispose();
            _line.Dispose();
            _shade.Dispose();
        }

        base.Dispose(disposing);
    }

    private double SmallStep => State!.Geometry.ShorterCell / SmallSteps;

    private double GenerousSnap => 0.35 * State!.Geometry.ShorterCell;

    private static (int Id, int Count) KeyOf(JigsawGroup group) => (group.Id, group.Members.Length);

    private static int PieceAt(JigsawState state, JigsawGroup group, Vector world)
    {
        var solved = group.ToSolved(world);
        return group.Members.MinBy(m => (state.Geometry.CellOf(m).Center - solved).Length);
    }

    private void Finish(int id, Vector offset, double snap) => Dropped?.Invoke(Jigsaw.Drop(Jigsaw.BringToFront(State!, id), id, offset, snap));

    private JigsawGroup? Hit(Vector world)
    {
        for (var i = _order.Length - 1; i >= 0 && !_order[i].Placed; i--)
        {
            var group = _order[i];
            var solved = group.ToSolved(world);
            var shape = ShapeOf(State!, group);
            if (shape.Bounds.Contains(solved) && shape.Outline.Contains((float)(solved.X * Unit), (float)(solved.Y * Unit)))
            {
                return group;
            }
        }

        return null;
    }

    private Shape ShapeOf(JigsawState state, JigsawGroup group)
    {
        // Groups only ever grow, so the number and size of a group name its shape.
        var key = KeyOf(group);
        if (!_shapes.TryGetValue(key, out var shape))
        {
            _shapes[key] = shape = new Shape(state.Geometry, group);
        }

        return shape;
    }

    private void DrawBoard(SKCanvas canvas)
    {
        var (a, b) = (ToScreen(new(0, 0)), ToScreen(new(1, 1)));
        _fill.Shader = null;
        _fill.Color = Colors.Board;
        canvas.DrawRect(a.X, a.Y, b.X - a.X, b.Y - a.Y, _fill);
        _line.Color = Colors.Line;
        _line.StrokeWidth = 1.5f;
        canvas.DrawRect(a.X, a.Y, b.X - a.X, b.Y - a.Y, _line);
    }

    /// <summary>
    /// Everything except the held group, drawn once with some room around the view and then only copied. A moving view shows
    /// the same picture elsewhere until it leaves that room or the zoom has changed enough to look soft.
    /// </summary>
    private void DrawStill(SKCanvas canvas, JigsawState state, int? held)
    {
        var pixels = canvas.TotalMatrix.ScaleX;
        var room = held is null ? StillRoom : 0;
        var (left, top) = (Width * room, Height * room);
        var size = new SKImageInfo((int)Math.Ceiling((Width + (2 * left)) * pixels), (int)Math.Ceiling((Height + (2 * top)) * pixels), SKImageInfo.PlatformColorType, SKAlphaType.Opaque);
        var key = (state, held, Colors, size);
        if (_still is null || !key.Equals(_stillKey) || !Covers(_stillCamera, left, top))
        {
            DropStill();
            using var surface = SKSurface.Create(size);
            surface.Canvas.Clear(Colors.Mat);
            surface.Canvas.Scale(pixels);
            surface.Canvas.Translate(left, top);
            DrawBoard(surface.Canvas);
            DrawGroups(surface.Canvas, state, held, 1, left, top);
            // An image, because drawing a surface would copy all of it for every frame.
            _still = surface.Snapshot();
            _stillKey = key;
            _stillCamera = Camera;
        }

        var zoom = (float)(Camera.Zoom / _stillCamera.Zoom);
        var x = ((float)((_stillCamera.CenterX - Camera.CenterX) * Scale) + (Width / 2) - (((Width / 2) + left) * zoom)) * pixels;
        var y = ((float)((_stillCamera.CenterY - Camera.CenterY) * Scale) + (Height / 2) - (((Height / 2) + top) * zoom)) * pixels;
        var matrix = canvas.TotalMatrix;
        canvas.Save();
        // Not scaled back by 1 / pixels, because the rounding would make Skia calculate every pixel instead of copying.
        canvas.SetMatrix(SKMatrix.CreateTranslation(MathF.Round(matrix.TransX), MathF.Round(matrix.TransY)));
        if (zoom == 1)
        {
            // On whole pixels it stays sharp and is only a copy.
            canvas.DrawImage(_still, MathF.Round(x), MathF.Round(y), new SKSamplingOptions(SKFilterMode.Nearest));
        }
        else
        {
            canvas.Translate(x, y);
            canvas.Scale(zoom);
            canvas.DrawImage(_still, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        }

        canvas.Restore();
    }

    private bool Covers(Camera drawn, float left, float top)
    {
        var zoom = Camera.Zoom / drawn.Zoom;
        if (Camera != drawn && zoom is < 0.75 or > 1.5)
        {
            return false;
        }

        // How far the picture reaches beyond the view on every side, in pixels of the current zoom.
        const double Rounding = 0.01;
        return Math.Abs(drawn.CenterX - Camera.CenterX) * Scale <= (((Width / 2) + left) * zoom) - (Width / 2) + Rounding
            && Math.Abs(drawn.CenterY - Camera.CenterY) * Scale <= (((Height / 2) + top) * zoom) - (Height / 2) + Rounding;
    }

    private void DropStill()
    {
        _still?.Dispose();
        _still = null;
        _stillKey = null;
    }

    private void DrawGroups(SKCanvas canvas, JigsawState state, int? except, double shake, float left, float top)
    {
        FullDraws++;
        var (a, b) = (ToWorld(new SKPoint(-left, -top)), ToWorld(new SKPoint(Width + left, Height + top)));
        var view = new Box(a.X, a.Y, b.X, b.Y);
        foreach (var group in _order)
        {
            if (group.Id == except)
            {
                continue;
            }

            var shown = shake < 1 && _shaken.TryGetValue(group.Id, out var from) ? group with { Offset = new Vector(Mix(from.X, group.Offset.X, shake), Mix(from.Y, group.Offset.Y, shake)) } : group;
            if (view.Overlaps(ShapeOf(state, group).WorldBounds(shown)))
            {
                DrawGroup(canvas, state, shown, lifted: false);
            }
        }
    }

    private void DrawGroup(SKCanvas canvas, JigsawState state, JigsawGroup group, bool lifted)
    {
        var shape = ShapeOf(state, group);
        var pixel = Unit / (float)Scale;
        canvas.Save();
        Transform(canvas, group);
        if (!group.Placed)
        {
            // The shadow falls down and to the right however the piece is turned.
            var by = new Vector(lifted ? 4 : 1, lifted ? 6 : 1.6).Turn(-group.Q);
            _shade.Color = SKColors.Black.WithAlpha(lifted ? (byte)70 : (byte)80);
            canvas.Save();
            canvas.Translate((float)by.X * pixel, (float)by.Y * pixel);
            canvas.DrawPath(shape.Outline, _shade);
            canvas.Restore();
        }

        _fill.Shader = _shader;
        _fill.Color = SKColors.White;
        canvas.DrawPath(shape.Outline, _fill);
        _fill.Shader = null;
        _line.Color = Colors.Edge;
        _line.StrokeWidth = pixel * 1.1f;
        canvas.DrawPath(shape.Outline, _line);
        if (shape.Seams is not null)
        {
            _line.Color = Colors.Edge.WithAlpha((byte)(Colors.Edge.Alpha / 3));
            _line.StrokeWidth = pixel;
            canvas.DrawPath(shape.Seams, _line);
        }

        canvas.Restore();
    }

    private void Outline(SKCanvas canvas, JigsawState state, JigsawGroup group, SKColor color, float width)
    {
        canvas.Save();
        Transform(canvas, group);
        _line.Color = color;
        _line.StrokeWidth = width * Unit / (float)Scale;
        canvas.DrawPath(ShapeOf(state, group).Outline, _line);
        canvas.Restore();
    }

    private void Transform(SKCanvas canvas, JigsawGroup group)
    {
        var at = ToScreen(group.Offset);
        canvas.Translate(at.X, at.Y);
        canvas.RotateDegrees(90 * group.Q);
        canvas.Scale((float)(Scale / Unit));
    }

    /// <summary>The outer line of a group, and the cuts between its joined pieces.</summary>
    private sealed class Shape : IDisposable
    {
        public Shape(JigsawGeometry geometry, JigsawGroup group)
        {
            using var outline = new SKPathBuilder();
            foreach (var loop in geometry.Outline(group.Members))
            {
                outline.MoveTo(Point(loop[0].Start));
                foreach (var path in loop)
                {
                    Add(outline, path);
                }

                outline.Close();
            }

            Outline = outline.Detach();
            Bounds = group.Members.Select(geometry.CellOf).Aggregate((a, b) => a.Union(b)).Inflate(geometry.Reach);
            var inside = group.Members.ToHashSet();
            var cuts = group.Members.SelectMany(m => geometry.Neighbors(m).Where(n => n.Piece > m && inside.Contains(n.Piece))).Select(n => n.Cut).ToList();
            if (cuts.Count > 0)
            {
                using var seams = new SKPathBuilder();
                foreach (var cut in cuts)
                {
                    seams.MoveTo(Point(geometry.Cuts[cut].Start));
                    Add(seams, geometry.Cuts[cut]);
                }

                Seams = seams.Detach();
            }
        }

        public SKPath Outline { get; }

        public SKPath? Seams { get; }

        public Box Bounds { get; }

        public Box WorldBounds(JigsawGroup group)
        {
            var (a, b) = (group.ToWorld(new(Bounds.Left, Bounds.Top)), group.ToWorld(new(Bounds.Right, Bounds.Bottom)));
            return new Box(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }

        public void Dispose()
        {
            Outline.Dispose();
            Seams?.Dispose();
        }

        private static SKPoint Point(Vector p) => new((float)(p.X * Unit), (float)(p.Y * Unit));

        private static void Add(SKPathBuilder builder, CutPath path)
        {
            foreach (var curve in path.Segments)
            {
                builder.CubicTo(Point(curve.Control1), Point(curve.Control2), Point(curve.End));
            }
        }
    }
}
