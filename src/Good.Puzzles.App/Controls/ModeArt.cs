using System.Collections.Immutable;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Core;
using Good.Puzzles.Play;
using SkiaSharp;

namespace Good.Puzzles.App.Controls;

/// <summary>A small real puzzle of each kind for the menu. It only decorates.</summary>
public sealed class ModeArt : SceneCanvas
{
    public static readonly BindableProperty IsJigsawProperty = BindableProperty.Create(nameof(IsJigsaw), typeof(bool), typeof(ModeArt), false);
    private PuzzleImage? _image;
    private Table? _table;
    private bool _loading;

    public ModeArt() => InputTransparent = true;

    public bool IsJigsaw
    {
        get => (bool)GetValue(IsJigsawProperty);
        set => SetValue(IsJigsawProperty, value);
    }

    protected override async void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler is null)
        {
            _table?.Dispose();
            _image?.Dispose();
            (_table, _image) = (null, null);
            return;
        }

        if (_table is not null || _loading)
        {
            return;
        }

        _loading = true;
        var library = PuzzleGame.Current.Library;
        var picture = library.Pictures.FirstOrDefault(p => p.IsInstalled && p.Entry.Info.Id == (IsJigsaw ? "kitten-wagon" : "happy-duck")) ?? library.Pictures.FirstOrDefault(p => p.IsInstalled);
        var thumbnail = picture is null ? null : await library.ThumbnailAsync(picture.Entry.Key);
        _loading = false;
        if (Handler is not null && thumbnail is { } jpeg)
        {
            _image = PuzzleImage.Decode(jpeg);
            _table = IsJigsaw ? CreateJigsaw(_image) : CreateSliding(_image);
            InvalidateSurface();
        }
    }

    protected override bool Draw(SKCanvas canvas, float width, float height)
    {
        if (_table is { } table)
        {
            table.Colors = TableColors.Of(Theme.IsDark, Mat.Default) with { Mat = SKColors.Transparent };
            table.Render(canvas, width, height, Now);
        }

        return false;
    }

    private static SlidingTable CreateSliding(PuzzleImage image)
    {
        var table = new SlidingTable(image) { ReduceMotion = true };
        ImmutableArray<int> board = [1, 2, 3, 4, 0, 5, 7, 8, 6];
        table.Show(board);
        return table;
    }

    private static JigsawTable CreateJigsaw(PuzzleImage image)
    {
        var state = Jigsaw.Create(Preset.Of(Difficulty.Easy), 12, false, true);
        // Every piece a little away from the middle, so that the shapes are easy to see.
        for (var piece = 0; piece < state.Geometry.Count; piece++)
        {
            var center = state.Geometry.CellOf(piece).Center;
            state = Jigsaw.Drop(state, piece, new Vector((center.X - 0.5) * 0.22, (center.Y - 0.5) * 0.22), 0).State;
        }

        var table = new JigsawTable(image) { ReduceMotion = true, StartFitted = true };
        table.Show(state);
        return table;
    }
}
