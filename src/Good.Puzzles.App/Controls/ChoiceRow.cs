using Good.Puzzles.App.Infrastructure;

namespace Good.Puzzles.App.Controls;

/// <summary>A setting with several values: its name, the current value, and a question with all of them. Looks the same on every system.</summary>
public sealed class ChoiceRow : Grid
{
    private readonly Label _title = new() { VerticalOptions = LayoutOptions.Center, InputTransparent = true };
    private readonly Label _value = new() { FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.End, InputTransparent = true };
    private readonly Button _button = new();
    private IReadOnlyList<string> _options = [];
    private int _index = -1;

    public ChoiceRow()
    {
        ColumnDefinitions = [new ColumnDefinition(new GridLength(1.2, GridUnitType.Star)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];
        ColumnSpacing = 8;
        MinimumHeightRequest = 52;
        _value.SetAppThemeColor(Label.TextColorProperty, Theme.Light.Accent, Theme.Dark.Accent);
        _button.SetDynamicResource(StyleProperty, "Cover");
        // The button says both texts.
        AutomationProperties.SetIsInAccessibleTree(_title, false);
        AutomationProperties.SetIsInAccessibleTree(_value, false);
        this.Add(_title);
        this.Add(_value, 1);
        this.Add(new IconView { Icon = Icon.Choose, WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center }, 2);
        this.Add(_button);
        this.SetColumnSpan(_button, 3);
        _button.Clicked += OnClicked;
    }

    /// <summary>The player chose another value.</summary>
    public event Action<int>? Changed;

    public string Title
    {
        get => _title.Text;
        set
        {
            _title.Text = value;
            Update();
        }
    }

    /// <summary>For tests on devices.</summary>
    public string Key
    {
        get => _button.AutomationId;
        set => _button.AutomationId = value;
    }

    public IReadOnlyList<string> Options
    {
        get => _options;
        set
        {
            _options = value;
            Update();
        }
    }

    public int SelectedIndex
    {
        get => _index;
        set
        {
            _index = value;
            Update();
        }
    }

    private void Update()
    {
        _value.Text = _index >= 0 && _index < _options.Count ? _options[_index] : string.Empty;
        SemanticProperties.SetDescription(_button, $"{Title}, {_value.Text}");
    }

    private async void OnClicked(object? sender, EventArgs e)
    {
        Element? page = this;
        while (page is not null and not AppPage)
        {
            page = page.Parent;
        }

        if (page is AppPage owner && await owner.ChooseAsync(Title, _options, _index) is { } chosen)
        {
            if (chosen != _index)
            {
                Changed?.Invoke(chosen);
            }

            _button.SetSemanticFocus();
        }
    }
}
