using Good.Puzzles.App.Infrastructure;

namespace Good.Puzzles.App.Controls;

/// <summary>The way back and the name of a page.</summary>
public sealed class PageHeader : Grid
{
    private readonly Label _title = new() { VerticalOptions = LayoutOptions.Center };

    public PageHeader()
    {
        ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)];
        ColumnSpacing = 12;
        Padding = new Thickness(16, 12);
        _title.SetDynamicResource(StyleProperty, "Title");
        var back = new IconButton { Icon = Icon.Back, IsCompact = true, Text = S.Back };
        back.Clicked += (_, _) => AppKeys.Send(AppKey.Back);
        this.Add(back);
        this.Add(_title, 1);
    }

    public string Title
    {
        get => _title.Text;
        set => _title.Text = value;
    }
}
