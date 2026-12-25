using System.Collections.Immutable;
using System.Globalization;
using Good.Puzzles.Core;
using SkiaSharp;

namespace Good.Puzzles.Play;

/// <summary>A sliding puzzle: tap a tile next to the empty place, or swipe it there.</summary>
public sealed class SlidingTable(PuzzleImage? image) : Table
{
    private const double SlideSeconds = 0.12;
    private const double RevealSeconds = 0.5;
    private const float Swipe = 12;
    private readonly SKPaint _paint = new() { IsAntialias = true };
    private readonly SKFont _font = new(SKTypeface.FromFamilyName(null, SKFontStyle.Bold) ?? SKTypeface.Default) { Subpixel = true };
    private readonly SKShader? _shader = image?.Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, BoxTopTable.Smooth);
    private (int Tile, int From, int To, double Start)? _slide;
    private double? _revealed;

    /// <summary>The player moved the tile of this cell. The page answers with <see cref="Show"/>.</summary>
    public event Action<int>? Moved;

    public ImmutableArray<int> Board { get; private set; } = [];

    public int Size { get; private set; }

    public bool ShowNumbers { get; set; }

    public bool IsSolved { get; private set; }

    /// <summary>The cell with the keyboard focus, or null.</summary>
    public int? Focus { get; set; }

    public bool IsZoomed => Camera.Zoom > 1.01;

    protected override float Slop => Swipe;

    protected override (double Min, double Max) ZoomRange => (1, 6);

    /// <summary>Shows a board. When it is one move away from the last one, the tile slides.</summary>
    public void Show(ImmutableArray<int> board)
    {
        var before = Board;
        Board = board;
        Size = SlidingBoard.SizeOf(board);
        _slide = null;
        if (before.Length == board.Length && !ReduceMotion && before.IndexOf(0) is var to && board.IndexOf(0) is var from && from != to && SlidingBoard.Move(before, from) is { } moved && moved.SequenceEqual(board))
        {
            _slide = (board[to], from, to, double.NaN);
        }

        var solved = SlidingBoard.IsSolved(board);
        if (solved != IsSolved)
        {
            IsSolved = solved;
            _revealed = solved && !ReduceMotion && before.Length > 0 ? double.NaN : null;
        }

        Invalidate();
    }

    /// <summary>Moves the tile of a cell if it can move, as a tap does.</summary>
    public void Choose(int cell) => TryMove(cell, null);

    public int CellAt(SKPoint point)
    {
        var world = ToWorld(point);
        return world.X is < 0 or >= 1 || world.Y is < 0 or >= 1 ? -1 : ((int)(world.Y * Size) * Size) + (int)(world.X * Size);
    }

    public SKRect BoundsOf(int cell)
    {
        var (a, side) = (ToScreen(new((double)(cell % Size) / Size, (double)(cell / Size) / Size)), (float)(Scale / Size));
        return new SKRect(a.X, a.Y, a.X + side, a.Y + side);
    }

    /// <summary>The part of the picture on a tile, in whole pixels, so that neighbors share their border exactly.</summary>
    public static SKRectI SourceOf(int tile, int size, int width)
    {
        var (row, column) = ((tile - 1) / size, (tile - 1) % size);
        return new SKRectI(column * width / size, row * width / size, (column + 1) * width / size, (row + 1) * width / size);
    }

    protected override bool Draw(SKCanvas canvas, double now)
    {
        if (Size == 0)
        {
            return false;
        }

        var (a, b) = (ToScreen(new(0, 0)), ToScreen(new(1, 1)));
        var frame = new SKRect(a.X, a.Y, b.X, b.Y);
        _paint.Shader = null;
        _paint.Style = SKPaintStyle.Fill;
        _paint.Color = Colors.Board;
        canvas.DrawRoundRect(frame, 6, 6, _paint);
        var again = false;
        (int Tile, SKRect Bounds)? moving = null;
        if (_slide is { } slide)
        {
            if (double.IsNaN(slide.Start))
            {
                slide.Start = now;
                _slide = slide;
            }

            var t = (float)Ease((now - slide.Start) / SlideSeconds);
            var (from, to) = (BoundsOf(slide.From), BoundsOf(slide.To));
            moving = (slide.Tile, new SKRect(from.Left + ((to.Left - from.Left) * t), from.Top + ((to.Top - from.Top) * t), from.Right + ((to.Right - from.Right) * t), from.Bottom + ((to.Bottom - from.Bottom) * t)));
            again = true;
            if (t >= 1)
            {
                _slide = null;
            }
        }

        var view = new SKRect(0, 0, Width, Height);
        for (var cell = 0; cell < Board.Length; cell++)
        {
            if (Board[cell] is var tile and not 0)
            {
                var bounds = moving?.Tile == tile ? moving.Value.Bounds : BoundsOf(cell);
                if (bounds.IntersectsWith(view))
                {
                    DrawTile(canvas, tile, bounds);
                }
            }
        }

        if (IsSolved && moving is null)
        {
            var t = 1f;
            if (_revealed is { } start)
            {
                if (double.IsNaN(start))
                {
                    _revealed = start = now;
                }

                t = (float)Ease((now - start) / RevealSeconds);
                again |= t < 1;
            }

            if (image is not null)
            {
                // The missing corner appears and all lines between the tiles disappear.
                _paint.Color = SKColors.White.WithAlpha((byte)(255 * t));
                canvas.DrawImage(image.Image, frame, BoxTopTable.Smooth, _paint);
            }
        }
        else if (Focus is { } focus && focus < Board.Length)
        {
            var bounds = BoundsOf(focus);
            bounds.Inflate(-3, -3);
            _paint.Style = SKPaintStyle.Stroke;
            _paint.StrokeWidth = 6;
            _paint.Color = Colors.OnAccent;
            canvas.DrawRoundRect(bounds, 8, 8, _paint);
            _paint.StrokeWidth = 3;
            _paint.Color = Colors.Accent;
            canvas.DrawRoundRect(bounds, 8, 8, _paint);
        }

        return again;
    }

    protected override Box FitBounds() => new(0, 0, 1, 1);

    protected override Camera Limit(Camera camera) => LimitToBoard(camera);

    protected override void Tap(SKPoint point) => TryMove(CellAt(point), null);

    protected override Grip Begin(SKPoint start, SKPoint now)
    {
        var (x, y) = (now.X - start.X, now.Y - start.Y);
        var direction = Math.Abs(x) > Math.Abs(y) ? x > 0 ? Direction.Right : Direction.Left : y > 0 ? Direction.Down : Direction.Up;
        return !TryMove(CellAt(start), direction) && IsZoomed ? Grip.View : Grip.Nothing;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _paint.Dispose();
            _font.Dispose();
            _shader?.Dispose();
        }

        base.Dispose(disposing);
    }

    private bool TryMove(int cell, Direction? swipe)
    {
        if (cell < 0 || IsSolved || SlidingBoard.DirectionToBlank(Board, cell) is not { } direction || (swipe is { } wanted && wanted != direction))
        {
            return false;
        }

        Moved?.Invoke(cell);
        return true;
    }

    private void DrawTile(SKCanvas canvas, int tile, SKRect bounds)
    {
        var side = bounds.Width;
        var gap = Math.Min(1.2f, side * 0.02f);
        var inner = new SKRect(bounds.Left + gap, bounds.Top + gap, bounds.Right - gap, bounds.Bottom - gap);
        var radius = Math.Min(7, side * 0.08f);
        _paint.Style = SKPaintStyle.Fill;
        _paint.Color = SKColors.White;
        if (_shader is not null && image is not null)
        {
            var source = SourceOf(tile, Size, image.Image.Width);
            var matrix = SKMatrix.CreateScale(side / source.Width, side / source.Height);
            matrix.TransX = bounds.Left - (source.Left * matrix.ScaleX);
            matrix.TransY = bounds.Top - (source.Top * matrix.ScaleY);
            using var shader = _shader.WithLocalMatrix(matrix);
            _paint.Shader = shader;
            canvas.DrawRoundRect(inner, radius, radius, _paint);
            _paint.Shader = null;
        }
        else
        {
            _paint.Color = Colors.Tile;
            canvas.DrawRoundRect(inner, radius, radius, _paint);
        }

        var text = tile.ToString(CultureInfo.InvariantCulture);
        if (image is null)
        {
            _font.Size = side * (text.Length > 1 ? 0.44f : 0.5f);
            _paint.Color = Colors.TileText;
            DrawCentered(canvas, text, bounds.MidX, bounds.MidY);
        }
        else if (ShowNumbers)
        {
            var size = Math.Clamp(side * 0.3f, 13, 34);
            var badge = new SKRect(inner.Left + 3, inner.Top + 3, inner.Left + 3 + (size * 1.15f), inner.Top + 3 + size);
            _paint.Color = new SKColor(16, 19, 68, 225);
            canvas.DrawRoundRect(badge, size * 0.35f, size * 0.35f, _paint);
            _font.Size = size * 0.72f;
            _paint.Color = SKColors.White;
            DrawCentered(canvas, text, badge.MidX, badge.MidY);
        }
    }

    private void DrawCentered(SKCanvas canvas, string text, float x, float y)
    {
        var metrics = _font.Metrics;
        canvas.DrawText(text, x, y + (metrics.CapHeight / 2), SKTextAlign.Center, _font, _paint);
    }
}
