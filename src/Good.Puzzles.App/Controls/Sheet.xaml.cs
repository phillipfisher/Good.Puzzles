namespace Good.Puzzles.App.Controls;

/// <summary>A question or explanation above a page. It belongs to the page, so it disappears with it when a session ends.</summary>
public partial class Sheet : Grid
{
    private readonly TaskCompletionSource<bool> _result = new();

    public Sheet(string title, string message, string? yes, string? no, View? body = null)
    {
        InitializeComponent();
        TitleLabel.Text = title;
        MessageLabel.Text = message;
        MessageLabel.IsVisible = message.Length > 0;
        YesButton.Text = yes;
        YesButton.IsVisible = yes is not null;
        NoButton.Text = no;
        NoButton.IsVisible = no is not null;
        Body.Content = body;
        Body.IsVisible = body is not null;
        HasNo = no is not null;
        if (yes is null)
        {
            // A list of choices is as wide as it may be, so that every choice is easy to hit.
            Panel.HorizontalOptions = LayoutOptions.Fill;
            Panel.MaximumWidthRequest = 420;
            NoButton.Margin = new Thickness(0, 4);
        }

        Loaded += (_, _) =>
        {
            TitleLabel.SetSemanticFocus();
            (yes is null ? NoButton : YesButton).Focus();
        };
    }

    /// <summary>True for the action, false for anything else.</summary>
    public Task<bool> Result => _result.Task;

    public bool HasNo { get; }

    /// <summary>Back and Escape choose what changes nothing.</summary>
    public void Dismiss() => _result.TrySetResult(false);

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (height > 0)
        {
            // As high as its text, but title and buttons always stay in view.
            Scroller.MaximumHeightRequest = Math.Max(90, height - 270);
        }
    }

    private void OnYes(object? sender, EventArgs e) => _result.TrySetResult(true);

    private void OnNo(object? sender, EventArgs e) => _result.TrySetResult(false);
}
