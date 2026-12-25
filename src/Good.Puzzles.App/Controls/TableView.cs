using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Core;
using Good.Puzzles.Play;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace Good.Puzzles.App.Controls;

/// <summary>
/// The puzzle for eyes and fingers and, for sliding puzzles, real buttons at the same places for screen readers and the
/// keyboard. Jigsaw pieces are chosen from a list instead.
/// </summary>
public sealed class TableView : Grid
{
    private readonly Canvas _canvas;
    private readonly AbsoluteLayout _buttons = [];
    private Table? _table;

    public TableView()
    {
        _canvas = new Canvas(this);
        // The canvas lies above and takes every touch. The buttons below still get the focus and spoken commands.
        Add(_buttons);
        Add(_canvas);
    }

    public Mat Mat { get; set; }

    /// <summary>What is shown. Tables are owned by the page.</summary>
    public Table? Table
    {
        get => _table;
        set
        {
            if (_table is not null)
            {
                _table.Cancel();
                _table.Invalidated -= Redraw;
            }

            _table = value;
            if (value is not null)
            {
                value.Invalidated += Redraw;
            }

            UpdateButtons();
            Redraw();
        }
    }

    public void Redraw() => _canvas.InvalidateSurface();

    /// <summary>Keeps one button for each cell, so that the focus stays where it was after a move.</summary>
    public void UpdateButtons()
    {
        if (_table is not SlidingTable { IsSolved: false } table || table.Width <= 0)
        {
            _buttons.Clear();
            return;
        }

        while (_buttons.Count > table.Board.Length)
        {
            _buttons.RemoveAt(_buttons.Count - 1);
        }

        for (var cell = 0; cell < table.Board.Length; cell++)
        {
            if (cell == _buttons.Count)
            {
                _buttons.Add(CreateButton(cell));
            }

            var button = (Button)_buttons[cell];
            var description = Text.DescribeCell(table.Board, cell);
            if (SemanticProperties.GetDescription(button) != description)
            {
                SemanticProperties.SetDescription(button, description);
            }

            var at = table.BoundsOf(cell);
            var bounds = new Rect(at.Left, at.Top, at.Width, at.Height);
            if (AbsoluteLayout.GetLayoutBounds(button) != bounds)
            {
                AbsoluteLayout.SetLayoutBounds(button, bounds);
            }
        }
    }

    private Button CreateButton(int cell)
    {
        var button = new Button { BackgroundColor = Colors.Transparent, BorderWidth = 0, Padding = 0, MinimumHeightRequest = 0, MinimumWidthRequest = 0, AutomationId = $"cell-{cell}" };
        button.Clicked += (_, _) =>
        {
            if (_table is SlidingTable { AcceptsInput: true } table)
            {
                table.Choose(cell);
            }
        };
        button.Focused += (_, _) => SetFocus(cell);
        button.Unfocused += (_, _) => SetFocus(null);
        return button;
    }

    private void SetFocus(int? cell)
    {
        if (_table is SlidingTable table)
        {
            table.Focus = cell;
            Redraw();
        }
    }

    private sealed class Canvas : SceneCanvas
    {
        private readonly TableView _view;
        private (Table?, float, float, Camera) _shown;

        public Canvas(TableView view)
        {
            _view = view;
            EnableTouchEvents = true;
            Touch += OnTouch;
        }

        protected override bool Draw(SKCanvas canvas, float width, float height)
        {
            if (_view._table is not { } table)
            {
                return false;
            }

            table.Colors = TableColors.Of(Theme.IsDark, _view.Mat);
            table.ReduceMotion = PlatformMotion.IsReduceMotionEnabled();
            var again = table.Render(canvas, width, height, Now);
            var shown = (table, width, height, table.Camera);
            if (shown != _shown && !table.IsTouched)
            {
                _shown = shown;
                Dispatcher.Dispatch(_view.UpdateButtons);
            }

            return again;
        }

        private void OnTouch(object? sender, SKTouchEventArgs e)
        {
            e.Handled = true;
            if (_view._table is not { } table || Width <= 0 || CanvasSize.Width <= 0)
            {
                return;
            }

            var density = CanvasSize.Width / (float)Width;
            var point = new SKPoint(e.Location.X / density, e.Location.Y / density);
            switch (e.ActionType)
            {
                case SKTouchAction.Pressed:
                    table.Press(e.Id, point, e.MouseButton is SKMouseButton.Right or SKMouseButton.Middle);
                    break;
                case SKTouchAction.Moved:
                    table.MoveTo(e.Id, point);
                    break;
                case SKTouchAction.Released:
                    table.Release(e.Id, point);
                    break;
                case SKTouchAction.Cancelled:
                    table.Cancel();
                    break;
                case SKTouchAction.WheelChanged:
                    table.Wheel(point, e.WheelDelta / 120.0);
                    break;
            }
        }
    }
}
