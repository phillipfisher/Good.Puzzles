using Good.Puzzles.App.Infrastructure;
using SkiaSharp;

namespace Good.Puzzles.App.Controls;

public enum Icon
{
    None,
    Back,
    BoxTop,
    Shake,
    Edges,
    Fit,
    Settings,
    Rotate,
    Up,
    Right,
    Down,
    Left,
    Place,
    Find,
    Close,
    Choose,
}

/// <summary>A real button with a drawn icon and, unless it is compact, its name below.</summary>
public sealed class IconButton : Grid
{
    public static readonly BindableProperty IconProperty = BindableProperty.Create(nameof(Icon), typeof(Icon), typeof(IconButton), Icon.None, propertyChanged: (b, _, value) => ((IconButton)b).SetIcon((Icon)value));
    public static readonly BindableProperty TextProperty = BindableProperty.Create(nameof(Text), typeof(string), typeof(IconButton), string.Empty, propertyChanged: (b, _, _) => ((IconButton)b).Update());
    public static readonly BindableProperty IsCompactProperty = BindableProperty.Create(nameof(IsCompact), typeof(bool), typeof(IconButton), false, propertyChanged: (b, _, _) => ((IconButton)b).Update());

    public static readonly BindableProperty IsOnProperty = BindableProperty.Create(nameof(IsOn), typeof(bool), typeof(IconButton), false, propertyChanged: (b, _, _) => ((IconButton)b).Update());

    private readonly IconView _icon = new() { WidthRequest = 26, HeightRequest = 26, HorizontalOptions = LayoutOptions.Center };
    private readonly Label _label = new() { FontSize = 13, HorizontalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.WordWrap, InputTransparent = true };
    private readonly Button _button = new() { Padding = 0 };

    public IconButton()
    {
        MinimumHeightRequest = 52;
        MinimumWidthRequest = 52;
        _button.SetDynamicResource(StyleProperty, "Secondary");
        AutomationProperties.SetIsInAccessibleTree(_label, false);
        Add(_button);
        Add(new VerticalStackLayout { Spacing = 1, Margin = new Thickness(2, 6), VerticalOptions = LayoutOptions.Center, InputTransparent = true, Children = { _icon, _label } });
        _button.Clicked += (_, _) => Clicked?.Invoke(this, EventArgs.Empty);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEnabled))
            {
                _button.IsEnabled = IsEnabled;
                Opacity = IsEnabled ? 1 : 0.45;
            }
        };
    }

    public event EventHandler? Clicked;

    public Icon Icon
    {
        get => (Icon)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>A pressed toggle: another color, a thicker border and a word for screen readers.</summary>
    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>More for screen readers. On the button itself, because iOS hides everything inside a described container.</summary>
    public void SetHint(string hint) => SemanticProperties.SetHint(_button, hint);

    /// <summary>The icon also names the button for tests, and is chosen only once.</summary>
    private void SetIcon(Icon icon)
    {
        _icon.Icon = icon;
        _button.AutomationId = "button-" + icon;
    }

    private void Update()
    {
        _label.Text = Text;
        _label.IsVisible = !IsCompact;
        if (IsCompact)
        {
            VerticalOptions = LayoutOptions.Center;
        }

        if (_icon.IsOn != IsOn)
        {
            _icon.IsOn = IsOn;
            _button.SetDynamicResource(StyleProperty, IsOn ? "Primary" : "Secondary");
            _label.SetAppThemeColor(Label.TextColorProperty, IsOn ? Theme.Light.OnAccent : Theme.Light.Text, IsOn ? Theme.Dark.OnAccent : Theme.Dark.Text);
            _icon.InvalidateSurface();
        }

        SemanticProperties.SetDescription(_button, Text);
    }
}

/// <summary>One of the drawn icons. It only decorates.</summary>
public sealed class IconView : SceneCanvas
{
    private Icon _icon;

    public IconView() => InputTransparent = true;

    public bool IsOn { get; set; }

    public Icon Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            InvalidateSurface();
        }
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnThemeChanged;
            if (Handler is not null)
            {
                app.RequestedThemeChanged += OnThemeChanged;
            }
        }
    }

    protected override bool Draw(SKCanvas canvas, float width, float height)
    {
        var palette = Theme.IsDark ? Theme.Dark : Theme.Light;
        var color = IsOn ? palette.OnAccent : palette.Text;
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round, Color = new SKColor((byte)(color.Red * 255), (byte)(color.Green * 255), (byte)(color.Blue * 255)) };
        canvas.Scale(width / 24, height / 24);
        switch (_icon)
        {
            case Icon.Back:
                Lines(canvas, line, (14.5f, 5), (7.5f, 12), (14.5f, 19));
                break;
            case Icon.BoxTop:
                canvas.DrawRoundRect(new SKRect(3, 4.5f, 21, 19.5f), 2, 2, line);
                canvas.DrawCircle(8.2f, 9.3f, 1.5f, line);
                Lines(canvas, line, (4, 18), (10, 12.8f), (13.5f, 16), (16.5f, 12.5f), (20.5f, 16.5f));
                break;
            case Icon.Shake:
                // Three pieces that fly apart.
                canvas.DrawRoundRect(new SKRect(9, 9.5f, 15, 15.5f), 1, 1, line);
                canvas.DrawRoundRect(new SKRect(2.5f, 2.8f, 7, 7.3f), 1, 1, line);
                canvas.DrawRoundRect(new SKRect(17, 16.8f, 21.5f, 21.3f), 1, 1, line);
                Lines(canvas, line, (16.2f, 8.2f), (20.5f, 3.9f));
                Lines(canvas, line, (16.8f, 3.6f), (20.8f, 3.6f), (20.8f, 7.6f));
                Lines(canvas, line, (7.8f, 16.6f), (3.6f, 20.8f));
                Lines(canvas, line, (3.2f, 17), (3.2f, 21), (7.2f, 21));
                break;
            case Icon.Edges:
                canvas.DrawRoundRect(new SKRect(3, 3, 21, 21), 2, 2, line);
                canvas.DrawRoundRect(new SKRect(8.5f, 8.5f, 15.5f, 15.5f), 1, 1, line);
                canvas.DrawLine(12, 3, 12, 8.5f, line);
                canvas.DrawLine(12, 15.5f, 12, 21, line);
                canvas.DrawLine(3, 12, 8.5f, 12, line);
                canvas.DrawLine(15.5f, 12, 21, 12, line);
                break;
            case Icon.Fit:
                Lines(canvas, line, (3.5f, 9), (3.5f, 3.5f), (9, 3.5f));
                Lines(canvas, line, (15, 3.5f), (20.5f, 3.5f), (20.5f, 9));
                Lines(canvas, line, (20.5f, 15), (20.5f, 20.5f), (15, 20.5f));
                Lines(canvas, line, (9, 20.5f), (3.5f, 20.5f), (3.5f, 15));
                break;
            case Icon.Settings:
                canvas.DrawLine(3.5f, 7, 20.5f, 7, line);
                canvas.DrawLine(3.5f, 17, 20.5f, 17, line);
                using (var dot = new SKPaint { IsAntialias = true, Color = line.Color })
                {
                    canvas.DrawCircle(9, 7, 3.2f, dot);
                    canvas.DrawCircle(15.5f, 17, 3.2f, dot);
                }

                break;
            case Icon.Rotate:
                canvas.DrawArc(new SKRect(4.5f, 4.5f, 19.5f, 19.5f), -30, 300, false, line);
                canvas.Scale(-1, 1, 12, 12);
                canvas.RotateDegrees(-60, 12, 12);
                Lines(canvas, line, (15.5f, 1.2f), (12, 4.6f), (15.4f, 8));
                break;
            case Icon.Up or Icon.Right or Icon.Down or Icon.Left:
                canvas.RotateDegrees(90 * (_icon - Icon.Up), 12, 12);
                canvas.DrawLine(12, 19, 12, 5.5f, line);
                Lines(canvas, line, (6.5f, 11), (12, 5.5f), (17.5f, 11));
                break;
            case Icon.Find:
                canvas.DrawCircle(10.5f, 10.5f, 6.5f, line);
                canvas.DrawLine(15.4f, 15.4f, 20.5f, 20.5f, line);
                break;
            case Icon.Close:
                canvas.DrawLine(5.5f, 5.5f, 18.5f, 18.5f, line);
                canvas.DrawLine(18.5f, 5.5f, 5.5f, 18.5f, line);
                break;
            case Icon.Choose:
                Lines(canvas, line, (7, 9), (12, 4), (17, 9));
                Lines(canvas, line, (7, 15), (12, 20), (17, 15));
                break;
            case Icon.Place:
                Lines(canvas, line, (4.5f, 12.5f), (10, 18), (19.5f, 6.5f));
                break;
        }

        return false;
    }

    private static void Lines(SKCanvas canvas, SKPaint paint, params ReadOnlySpan<(float X, float Y)> points)
    {
        for (var i = 1; i < points.Length; i++)
        {
            canvas.DrawLine(points[i - 1].X, points[i - 1].Y, points[i].X, points[i].Y, paint);
        }
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => InvalidateSurface();
}
