using System.Collections.Immutable;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;
using SkiaSharp;

namespace Good.Puzzles.Tests;

public sealed class TableTests : IDisposable
{
    private readonly PuzzleImage _image = Load("sunflower-farm");
    private readonly List<IDisposable> _open = [];

    public static TheoryData<Difficulty> All => [.. Enum.GetValues<Difficulty>()];

    public void Dispose()
    {
        foreach (var item in _open)
        {
            item.Dispose();
        }

        _image.Dispose();
    }

    [Theory]
    [MemberData(nameof(All))]
    public void The_pieces_tile_the_picture_without_gaps_or_overlap(Difficulty difficulty)
    {
        var state = Placed(difficulty);
        var loose = state with { Groups = [.. state.Groups.Select(g => g with { Placed = false })], ShowEdgesOnly = false };
        using var table = Jigsaws(loose, 1000, 1000);
        table.Look(new Camera(0.5, 0.5, 1));
        var random = new SplitMix64(1);
        for (var i = 0; i < 1500; i++)
        {
            // Every point of the board belongs to a piece, and taking that piece away leaves nothing there.
            var point = new SKPoint((float)random.Between(1, 999), (float)random.Between(1, 999));
            var hit = table.GroupAt(point);
            Assert.NotNull(hit);
            var cell = state.Geometry.CellOf(hit.Id).Inflate(state.Geometry.Reach);
            Assert.True(cell.Contains(table.ToWorld(point)));
        }

        var covered = new int[600 * 600];
        foreach (var piece in Enumerable.Range(0, state.Geometry.Count))
        {
            using var mask = Mask(state.Geometry, piece, 600);
            var pixels = mask.GetPixelSpan();
            for (var i = 0; i < covered.Length; i++)
            {
                covered[i] += pixels[i] > 127 ? 1 : 0;
            }
        }

        // Without smoothing every pixel is painted by exactly one piece, apart from ties of rounding on the cuts.
        Assert.True(covered.Count(c => c != 1) < covered.Length / 500, $"{covered.Count(c => c == 0)} gaps, {covered.Count(c => c > 1)} overlaps");
    }

    [Theory]
    [MemberData(nameof(All))]
    public void A_joined_picture_looks_like_the_original(Difficulty difficulty)
    {
        var state = Placed(difficulty);
        while (state.Groups.Length > 1)
        {
            var id = state.Groups[1].Id;
            state = state with { Groups = state.Groups.SetItem(1, state.Groups[1] with { Placed = false }) };
            state = Jigsaw.Drop(state, id, default, 0.001).State;
        }

        Assert.True(state.IsComplete);
        using var table = Jigsaws(state, 512, 512);
        table.Look(new Camera(0.5, 0.5, 1));
        AssertSame(_image, Draw(table));
    }

    [Fact]
    public void Pieces_have_tabs_that_show_the_picture_beyond_their_cell()
    {
        var state = Placed(Difficulty.Beginner);
        var alone = state with { Groups = [state.Groups[0], .. state.Groups.Skip(1).Select(g => g with { Placed = false, Offset = new Vector(6, 6) })] };
        using var table = Jigsaws(alone, 512, 512);
        table.Look(new Camera(0.5, 0.5, 1));
        using var drawn = Draw(table);
        using var whole = Original(_image);
        // The first piece covers a quarter; a tab adds to it or a socket takes away from it at the middle of its right side.
        var beyond = Enumerable.Range(0, 60).Count(i => Close(drawn.GetPixel(256 + i, 128), whole.GetPixel(256 + i, 128)));
        var missing = Enumerable.Range(1, 60).Count(i => !Close(drawn.GetPixel(256 - i, 128), whole.GetPixel(256 - i, 128)));
        Assert.True(beyond > 35 || missing > 35, $"{beyond} {missing}");
        Assert.True(Close(drawn.GetPixel(500, 500), TableColors.Light.Board));
    }

    [Fact]
    public void Dragging_joins_and_a_second_finger_cancels()
    {
        var state = Spread();
        using var table = Jigsaws(state, 600, 600);
        table.Look(new Camera(0.5, 0.5, 0.5));
        DropResult? drop = null;
        table.Dropped += d => drop = d;
        var (one, zero) = (Center(table, 1), Center(table, 0));
        var cell = (float)(table.Scale / 4);

        table.Press(1, one);
        table.MoveTo(1, new SKPoint(one.X + 30, one.Y));
        table.Press(2, new SKPoint(5, 5));
        table.MoveTo(2, new SKPoint(50, 50));
        table.Release(2, new SKPoint(50, 50));
        table.Release(1, new SKPoint(one.X + 30, one.Y));
        Assert.Null(drop);
        Assert.Same(state, table.State);

        table.Look(new Camera(0.5, 0.5, 0.5));
        table.Press(1, one);
        table.MoveTo(1, new SKPoint(300, 300));
        table.Release(1, new SKPoint(zero.X + cell + 3, zero.Y + 2));
        Assert.NotNull(drop);
        Assert.True(drop.Joined);
        Assert.Equal([0, 1], drop.State.GroupOf(0).Members);
        Assert.Equal(state.GroupOf(0).Offset, drop.State.GroupOf(0).Offset);
    }

    [Fact]
    public void Tapping_chooses_a_piece_and_then_its_place()
    {
        var state = Spread();
        using var table = Jigsaws(state, 600, 600);
        table.Look(new Camera(0.5, 0.5, 0.5));
        DropResult? drop = null;
        table.Dropped += d =>
        {
            drop = d;
            table.Show(d.State);
        };
        Tap(table, Center(table, 5));
        Assert.Equal(5, table.SelectedPiece);
        Assert.NotNull(table.WayToFit());
        Tap(table, Center(table, 1));
        Assert.Equal(1, table.SelectedPiece);
        Tap(table, Center(table, 1));
        Assert.Null(table.SelectedPiece);
        Tap(table, Center(table, 1));
        var zero = Center(table, 0);
        Tap(table, new SKPoint(zero.X + (float)(table.Scale / 4) + 5, zero.Y - 4));
        Assert.True(drop!.Joined);
        Assert.Null(table.SelectedPiece);

        // Small steps and Place do the same without a pointer.
        table.SelectedPiece = 2;
        for (var i = 0; i < 200 && table.WayToFit() is { } way && way.Length > 0.35 * state.Geometry.ShorterCell; i++)
        {
            table.Nudge(Math.Abs(way.X) > Math.Abs(way.Y) ? Math.Sign(way.X) : 0, Math.Abs(way.X) > Math.Abs(way.Y) ? 0 : Math.Sign(way.Y));
        }

        table.Place();
        Assert.Equal([0, 1, 2], table.State!.GroupOf(2).Members);
        Assert.Equal(2, table.SelectedPiece);
    }

    [Fact]
    public void The_view_pans_zooms_and_never_touches_the_pieces()
    {
        var state = Spread();
        using var table = Jigsaws(state, 600, 400);
        table.Dropped += _ => Assert.Fail("Nothing was dropped.");
        table.Look(new Camera(0.5, 0.5, 1));
        var under = table.ToWorld(new SKPoint(200, 150));
        table.Press(1, new SKPoint(200, 150));
        table.Press(2, new SKPoint(200, 150));
        table.MoveTo(2, new SKPoint(320, 150));
        table.MoveTo(1, new SKPoint(80, 150));
        Assert.True(table.Camera.Zoom > 1.5);
        Assert.True((table.ToWorld(new SKPoint(200, 150)) - under).Length < 0.02);
        table.Release(1, new SKPoint(80, 150));
        table.Release(2, new SKPoint(320, 150));

        table.Look(new Camera(0.5, 0.5, 1));
        var corner = table.ToWorld(new SKPoint(300, 200));
        table.Press(1, new SKPoint(300, 200), pan: true);
        table.MoveTo(1, new SKPoint(340, 230));
        table.Release(1, new SKPoint(340, 230));
        Assert.True((table.ToWorld(new SKPoint(340, 230)) - corner).Length < 1e-6);
        var before = table.ToWorld(new SKPoint(100, 100));
        table.Wheel(new SKPoint(100, 100), 3);
        Assert.True((table.ToWorld(new SKPoint(100, 100)) - before).Length < 1e-6);
        Assert.Same(state, table.State);

        table.ReduceMotion = true;
        table.Fit();
        var all = state.VisibleBounds();
        var (a, b) = (table.ToScreen(new(all.Left, all.Top)), table.ToScreen(new(all.Right, all.Bottom)));
        Assert.True(a.X >= 10 && a.Y >= 10 && b.X <= 590 && b.Y <= 390, $"{a} {b}");
    }

    [Fact]
    public void Dragging_draws_the_other_pieces_only_once()
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Master), 1, false, false);
        using var table = Jigsaws(state, 400, 700);
        table.ReduceMotion = true;
        table.Fit();
        Draw(table).Dispose();
        var start = Center(table, 100);
        table.Press(1, start);
        table.MoveTo(1, new SKPoint(start.X + 20, start.Y));
        Draw(table).Dispose();
        var draws = table.FullDraws;
        for (var i = 0; i < 20; i++)
        {
            table.MoveTo(1, new SKPoint(start.X + 20 + i, start.Y + i));
            Draw(table).Dispose();
        }

        Assert.Equal(draws, table.FullDraws);
        table.Cancel();
        Draw(table).Dispose();
        Assert.Equal(draws + 1, table.FullDraws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Moving_the_view_shows_the_same_as_drawing_it_again(bool isPinching)
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Master), 1, false, false);
        using var table = Jigsaws(state, 400, 700);
        using var fresh = Jigsaws(state, 400, 700);
        table.ReduceMotion = fresh.ReduceMotion = true;
        table.Look(new Camera(0.5, 0.5, 1.5));
        Draw(table).Dispose();
        var draws = table.FullDraws;
        table.Press(1, new SKPoint(200, 350), pan: !isPinching);
        if (isPinching)
        {
            table.Press(2, new SKPoint(260, 350));
        }

        const int Frames = 60;
        for (var i = 1; i <= Frames; i++)
        {
            table.MoveTo(1, new SKPoint(200 - (2 * i), 350 + (3 * i)));
            using var shown = Draw(table);
            if (i % 15 == 0)
            {
                fresh.Look(table.Camera);
                using var expected = Draw(fresh);
                Assert.InRange(Difference(expected, shown), 0, 6);
            }
        }

        Assert.InRange(table.FullDraws - draws, 1, 12);
        draws = table.FullDraws;
        table.Release(1, new SKPoint(80, 530));
        table.Release(2, new SKPoint(260, 350));
        Draw(table).Dispose();
        Assert.Equal(draws + 1, table.FullDraws);
    }

    [Fact]
    public void Hidden_pieces_can_not_be_touched_and_the_front_one_is_first()
    {
        var state = Spread();
        state = state with { Groups = [.. state.Groups.Select(g => g.Id == 5 ? g with { Offset = Under(state, 5, 1), Z = 500 } : g)] };
        using var table = Jigsaws(state, 600, 600);
        table.Look(new Camera(0.5, 0.5, 0.5));
        Assert.Equal(5, table.GroupAt(Center(table, 1))!.Id);
        table.Show(state with { ShowEdgesOnly = true });
        Assert.Equal(1, table.GroupAt(Center(table, 1))!.Id);

        static Vector Under(JigsawState s, int piece, int other) => s.GroupOf(other).ToWorld(s.Geometry.CellOf(other).Center) - s.Geometry.CellOf(piece).Center;
    }

    [Theory]
    [MemberData(nameof(All))]
    public void Sliding_tiles_show_their_part_and_the_solved_picture_is_whole(Difficulty difficulty)
    {
        var preset = Preset.Of(difficulty);
        for (var tile = 1; tile < preset.SlidingSize * preset.SlidingSize; tile++)
        {
            var part = SlidingTable.SourceOf(tile, preset.SlidingSize, 1021);
            Assert.Equal(tile % preset.SlidingSize == 0 ? 1021 : SlidingTable.SourceOf(tile + 1, preset.SlidingSize, 1021).Left, part.Right);
        }

        using var table = new SlidingTable(_image) { ReduceMotion = true };
        table.Show(SlidingBoard.Solved(preset.SlidingSize));
        AssertSame(_image, Draw(table, 512, 512));

        var board = SlidingBoard.Shuffle(preset, 5);
        table.Show(board);
        using var drawn = Draw(table, 512, 512);
        using var whole = Original(_image);
        for (var cell = 0; cell < board.Length; cell++)
        {
            var at = table.BoundsOf(cell);
            var color = Average(drawn, at);
            if (board[cell] == 0)
            {
                Assert.True(Close(color, TableColors.Light.Board));
            }
            else
            {
                var goal = table.BoundsOf(board[cell] - 1);
                Assert.True(Close(color, Average(whole, goal)), $"Tile {board[cell]}");
            }
        }
    }

    [Fact]
    public void Tiles_move_by_tap_or_swipe_once_per_gesture()
    {
        using var table = new SlidingTable(null) { ReduceMotion = true };
        ImmutableArray<int> board = [1, 2, 3, 4, 0, 5, 7, 8, 6];
        table.Show(board);
        Draw(table, 300, 300).Dispose();
        var moves = new List<int>();
        table.Moved += moves.Add;
        Tap(table, new SKPoint(150, 50));
        Assert.Equal([1], moves);
        Tap(table, new SKPoint(50, 50));
        Tap(table, new SKPoint(150, 150));
        Tap(table, new SKPoint(-5, 50));
        Swipe(table, new SKPoint(250, 150), new SKPoint(255, 250));
        Assert.Equal([1], moves);
        Swipe(table, new SKPoint(250, 150), new SKPoint(120, 155));
        Assert.Equal([1, 5], moves);
        table.Press(1, new SKPoint(150, 50));
        table.Cancel();
        table.Release(1, new SKPoint(150, 50));
        table.AcceptsInput = false;
        Tap(table, new SKPoint(150, 50));
        Assert.Equal([1, 5], moves);
    }

    [Fact]
    public void Slow_and_finished_animations_end()
    {
        using var table = new SlidingTable(_image);
        table.Show([1, 2, 3, 0]);
        table.Show([1, 2, 0, 3]);
        using var surface = SKSurface.Create(new SKImageInfo(100, 100));
        Assert.True(table.Render(surface.Canvas, 100, 100, 5));
        Assert.True(table.Render(surface.Canvas, 100, 100, 5.05));
        table.Render(surface.Canvas, 100, 100, 6);
        Assert.False(table.Render(surface.Canvas, 100, 100, 6.1));

        using var jigsaw = Jigsaws(Jigsaw.Create(Preset.Of(Difficulty.Medium), 1, true, true), 100, 100, still: false);
        jigsaw.Show(Jigsaw.Shake(jigsaw.State!));
        jigsaw.Fit();
        jigsaw.Flash(3);
        Assert.True(jigsaw.Render(surface.Canvas, 100, 100, 1));
        jigsaw.Render(surface.Canvas, 100, 100, 3);
        Assert.False(jigsaw.Render(surface.Canvas, 100, 100, 3.1));
    }

    /// <summary>Not a check but a look: writes pictures where GOODPUZZLES_LOOK says.</summary>
    [Fact]
    public void Pictures_for_people()
    {
        if (Environment.GetEnvironmentVariable("GOODPUZZLES_LOOK") is not { Length: > 0 } folder)
        {
            return;
        }

        foreach (var (difficulty, dark, contrast) in new[] { (Difficulty.Easy, false, false), (Difficulty.Medium, true, false), (Difficulty.Master, false, false), (Difficulty.Medium, false, true) })
        {
            var state = Jigsaw.Create(Preset.Of(difficulty), 7, false, true, 390 / 640.0);
            state = Jigsaw.Drop(state, 0, default, 0.01).State;
            state = Jigsaw.Drop(state, 1, default, 0.01).State;
            state = Jigsaw.Drop(state, state.Geometry.Columns + 2, state.GroupOf(state.Geometry.Columns + 1).Offset, 0.01).State;
            using var table = Jigsaws(state, 390, 640);
            table.Colors = TableColors.Of(dark, contrast ? Mat.HighContrast : Mat.Default);
            table.ReduceMotion = true;
            table.Fit();
            table.SelectedPiece = 3;
            Save(table, $"jigsaw-{difficulty}-{dark}-{contrast}");
        }

        foreach (var numbers in new[] { false, true })
        {
            using var table = new SlidingTable(numbers ? null : _image) { ReduceMotion = true, ShowNumbers = true, Focus = 2 };
            table.Show(SlidingBoard.Shuffle(Preset.Of(Difficulty.Medium), 3));
            Draw(table, 390, 390).Dispose();
            Save(table, $"sliding-{numbers}");
        }

        void Save(Table table, string name)
        {
            using var bitmap = Draw(table, (int)table.Width, (int)table.Height, 2);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder, name + ".png"), data.ToArray());
        }
    }

    private static PuzzleImage Load(string id)
    {
        var catalog = Catalog.Parse(File.ReadAllBytes(Path.Combine(TestData.Bundled, "catalog.json")));
        var entry = catalog.Entries.Single(e => e.Info.Id == id);
        return PuzzleImage.Decode(PuzzlePackage.Read(File.ReadAllBytes(Path.Combine(TestData.Bundled, entry.PackagePath)), entry.Key, decode: true).Image);
    }

    /// <summary>All pieces at their place but not joined.</summary>
    private static JigsawState Placed(Difficulty difficulty)
    {
        var state = Jigsaw.Create(Preset.Of(difficulty), 21, false, false);
        return state with { Groups = [.. state.Groups.Select(g => g with { Offset = default, Placed = true })] };
    }

    private static JigsawState Spread() => Jigsaw.Create(Preset.Of(Difficulty.Easy), 4, false, false);

    private static SKPoint Center(JigsawTable table, int piece) => table.ToScreen(table.State!.GroupOf(piece).ToWorld(table.State.Geometry.CellOf(piece).Center));

    private static void Tap(Table table, SKPoint point)
    {
        table.Press(1, point);
        table.Release(1, new SKPoint(point.X + 2, point.Y));
    }

    private static void Swipe(Table table, SKPoint from, SKPoint to)
    {
        table.Press(1, from);
        for (var i = 1; i <= 10; i++)
        {
            table.MoveTo(1, new SKPoint(from.X + ((to.X - from.X) * i / 10), from.Y + ((to.Y - from.Y) * i / 10)));
        }

        table.Release(1, to);
    }

    private static SKBitmap Draw(Table table, int width = 0, int height = 0, int pixels = 1)
    {
        var (w, h) = (width > 0 ? width : (int)table.Width, height > 0 ? height : (int)table.Height);
        var bitmap = new SKBitmap(new SKImageInfo(w * pixels, h * pixels, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(pixels);
        table.Render(canvas, w, h, 1000);
        return bitmap;
    }

    private static SKBitmap Mask(JigsawGeometry geometry, int piece, int size)
    {
        using var builder = new SKPathBuilder();
        var loop = geometry.Outline([piece])[0];
        builder.MoveTo(P(loop[0].Start));
        foreach (var curve in loop.SelectMany(l => l.Segments))
        {
            builder.CubicTo(P(curve.Control1), P(curve.Control2), P(curve.End));
        }

        builder.Close();
        using var path = builder.Detach();
        var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Alpha8, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { IsAntialias = false, Color = SKColors.White };
        canvas.DrawPath(path, paint);
        return bitmap;

        SKPoint P(Vector v) => new((float)(v.X * size), (float)(v.Y * size));
    }

    private static SKBitmap Original(PuzzleImage image)
    {
        var small = new SKBitmap(new SKImageInfo(512, 512, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(small);
        canvas.DrawImage(image.Image, new SKRect(0, 0, 512, 512), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return small;
    }

    /// <summary>The middle of a tile, so that a fraction of a pixel does not matter.</summary>
    private static SKColor Average(SKBitmap bitmap, SKRect bounds)
    {
        var (r, g, b) = (0, 0, 0);
        for (var y = -10; y <= 10; y++)
        {
            for (var x = -10; x <= 10; x++)
            {
                var color = bitmap.GetPixel((int)bounds.MidX + x, (int)bounds.MidY + y);
                (r, g, b) = (r + color.Red, g + color.Green, b + color.Blue);
            }
        }

        return new SKColor((byte)(r / 441), (byte)(g / 441), (byte)(b / 441));
    }

    private static bool Close(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue) < 40;

    private static void AssertSame(PuzzleImage image, SKBitmap drawn)
    {
        using (drawn)
        {
            using var expected = new SKBitmap(drawn.Info);
            using var canvas = new SKCanvas(expected);
            canvas.DrawImage(image.Image, new SKRect(0, 0, drawn.Width, drawn.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            canvas.Flush();
            var a = expected.GetPixelSpan();
            var b = drawn.GetPixelSpan();
            var worst = 0;
            for (var i = 0; i < a.Length; i++)
            {
                worst = Math.Max(worst, Math.Abs(a[i] - b[i]));
            }

            Assert.True(worst <= 2, $"A pixel differs by {worst}.");
        }
    }

    [Fact]
    public void The_view_cannot_be_moved_to_where_nothing_is()
    {
        var state = TestData.Pieces(Difficulty.Easy).Jigsaw!;
        var table = Jigsaws(state, 400, 700);
        table.Fit();
        for (var i = 0; i < 20; i++)
        {
            table.Press(1, new SKPoint(200, 690), pan: true);
            table.MoveTo(1, new SKPoint(200, 10));
            table.Release(1, new SKPoint(200, 10));
        }

        var (view, things) = (table.ToWorld(new SKPoint(200, 350)), state.VisibleBounds());
        Assert.InRange(view.Y, things.Top, things.Bottom);
        Assert.Contains(state.Groups, g => table.ToScreen(state.BoundsOf(g).Center) is { X: > 0 and < 400, Y: > 0 and < 700 });
    }

    [Theory]
    [InlineData(Difficulty.Easy)]
    [InlineData(Difficulty.Master)]
    public void Arrow_buttons_bring_a_piece_to_its_place_in_the_announced_number_of_steps(Difficulty difficulty)
    {
        var table = Jigsaws(TestData.Pieces(difficulty).Jigsaw!, 400, 700);
        table.Dropped += d => table.Show(d.State);
        table.SelectedPiece = 7;
        var pressed = 0;
        while (table.StepsToFit() is { } way && way != (0, 0))
        {
            Assert.True(pressed++ < 60);
            table.Nudge(Math.Sign(way.X), way.X == 0 ? Math.Sign(way.Y) : 0);
        }

        var before = table.State!.Groups.Length;
        table.Place();
        Assert.True(table.State.Groups.Length < before || table.State.GroupOf(7).Placed);
    }

    private JigsawTable Jigsaws(JigsawState state, int width, int height, bool still = true)
    {
        var table = new JigsawTable(_image) { ReduceMotion = still };
        _open.Add(table);
        table.Show(state);
        Draw(table, width, height).Dispose();
        table.ReduceMotion = false;
        return table;
    }

    /// <summary>How far the colors are apart on average, from 0 to 255.</summary>
    private static double Difference(SKBitmap a, SKBitmap b) =>
        a.GetPixelSpan().ToArray().Zip(b.GetPixelSpan().ToArray(), (x, y) => Math.Abs(x - y)).Average();
}
