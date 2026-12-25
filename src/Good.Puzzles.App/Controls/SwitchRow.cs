using Good.Puzzles.App.Infrastructure;

namespace Good.Puzzles.App.Controls;

/// <summary>A setting with its name, an explanation and a switch.</summary>
public sealed class SwitchRow : Grid
{
    private readonly Label _title = new();
    private readonly Label _note = new() { IsVisible = false };
    private readonly Switch _switch = new() { VerticalOptions = LayoutOptions.Center };
    private bool _setting;

    public SwitchRow()
    {
        ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];
        ColumnSpacing = 12;
        MinimumHeightRequest = 52;
        _note.SetDynamicResource(StyleProperty, "Note");
        this.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Children = { _title, _note } });
        this.Add(_switch, 1);
        _switch.Toggled += (_, e) =>
        {
            if (!_setting)
            {
                Changed?.Invoke(e.Value);
            }
        };
    }

    /// <summary>The player used the switch.</summary>
    public event Action<bool>? Changed;

    public string Title
    {
        get => _title.Text;
        set
        {
            _title.Text = value;
            SemanticProperties.SetDescription(_switch, value);
        }
    }

    public string Note
    {
        get => _note.Text;
        set
        {
            _note.Text = value;
            _note.IsVisible = value.Length > 0;
            SemanticProperties.SetHint(_switch, value);
        }
    }

    /// <summary>For tests on devices.</summary>
    public string Key
    {
        get => _switch.AutomationId;
        set => _switch.AutomationId = value;
    }

    public bool IsOn
    {
        get => _switch.IsToggled;
        set
        {
            _setting = true;
            _switch.IsToggled = value;
            _setting = false;
        }
    }
}
