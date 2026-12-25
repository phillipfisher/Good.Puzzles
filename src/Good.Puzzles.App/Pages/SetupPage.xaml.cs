using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;

namespace Good.Puzzles.App.Pages;

/// <summary>Chooses the size and options of a puzzle, and starts or continues it.</summary>
public partial class SetupPage : AppPage
{
    private readonly PuzzleMode _mode;
    private readonly SlidingTable? _sample;
    private CatalogEntry? _entry;
    private Difficulty _difficulty;
    private bool _rotation;
    private bool? _assist;
    private bool? _numbers;
    private bool _starting;
    private bool? _wide;

    public SetupPage(PuzzleMode mode, CatalogEntry? entry, PuzzleKey? like = null)
    {
        InitializeComponent();
        _mode = mode;
        _entry = entry;
        var preferences = Host.Preferences;
        _difficulty = like?.Difficulty ?? preferences.DefaultDifficulty;
        _rotation = mode == PuzzleMode.Jigsaw && (like?.Rotation ?? preferences.JigsawRotation);
        Header.Title = entry?.Info.Title ?? S.SlidingPuzzles;
        Tabs.IsVisible = entry is null;
        if (entry is not null)
        {
            SemanticProperties.SetDescription(Picture, entry.Info.AltText);
            Picture.Source = ImageSource.FromStream(OpenPictureAsync);
        }
        else
        {
            _sample = new SlidingTable(null);
            Sample.Table = _sample;
        }

        Picture.IsVisible = entry is not null;
        Sample.IsVisible = entry is null;
        RotationRow.IsVisible = mode == PuzzleMode.Jigsaw;
        RotationRow.Changed += on =>
        {
            _rotation = on;
            Refresh();
        };
        AssistRow.Changed += on => _assist = on;
        NumbersRow.Changed += on => _numbers = on;
        Prepare();
    }

    private Preset Preset => Preset.Of(_difficulty);

    private PuzzleKey Key
    {
        get
        {
            var (rows, columns) = Preset.Size(_mode);
            return new PuzzleKey(_mode, _entry?.Info.Id, _entry?.Info.Version, rows, columns, _rotation);
        }
    }

    protected override void Refresh()
    {
        var profile = Game!.Profile;
        var active = profile.ActiveOf(Key);
        ShowSizes(profile);
        _sample?.Show(SlidingBoard.Solved(Preset.SlidingSize));
        RotationRow.IsOn = _rotation;
        // An unfinished puzzle keeps its own options, which can be changed while playing.
        AssistRow.IsVisible = _mode == PuzzleMode.Jigsaw && active is null;
        AssistRow.IsOn = _assist ?? PlayerPreferences.Resolve(profile.Preferences.JigsawBoardAssist, Preset.DefaultBoardAssist);
        NumbersRow.IsVisible = _mode == PuzzleMode.SlidingPicture && active is null;
        NumbersRow.IsOn = _numbers ?? PlayerPreferences.Resolve(profile.Preferences.SlidingNumberOverlay, Preset.DefaultNumberOverlay);
        PlayButton.Text = active is null ? S.Play : S.Continue;
        OverButton.IsVisible = active is not null;
        var record = profile.RecordOf(Key);
        BestLabel.IsVisible = record is not null;
        BestLabel.Text = record is null ? string.Empty : "✓ " + S.Solved + (record.BestMoves is { } best && profile.Preferences.ShowMoveCount ? $" · {Text.MovesOf(best)}" : string.Empty);
        UpdateButton.IsVisible = Update is not null;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0)
        {
            return;
        }

        var wide = width >= 620 && TextScale.Current < 1.6;
        var side = wide ? Math.Min(420, Math.Min((width - 56) / 2, Math.Max(220, height - 110))) : Math.Min(width - 32, Math.Clamp(height * 0.38, 160, 360));
        PictureFrame.WidthRequest = PictureFrame.HeightRequest = side;
        if (_wide != wide)
        {
            _wide = wide;
            Parts.ColumnDefinitions = wide ? [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)] : [new ColumnDefinition(GridLength.Star)];
            Parts.RowDefinitions = wide ? [new RowDefinition(GridLength.Auto)] : [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)];
            Grid.SetColumn(Choices, wide ? 1 : 0);
            Grid.SetRow(Choices, wide ? 0 : 1);
        }
    }

    protected override Task GoBackAsync() => _entry is null ? Navigation.PopToRootAsync(!Host.ReduceMotion) : base.GoBackAsync();

    private CatalogEntry? Update => _entry is null ? null : Host.Library.Pictures.FirstOrDefault(p => p.Entry.Info.Id == _entry.Info.Id)?.Update;

    private async Task<Stream> OpenPictureAsync(CancellationToken token)
    {
        try
        {
            return new MemoryStream((await Host.Library.OpenAsync(_entry!.Key, token)).Image.ToArray(), writable: false);
        }
        catch (LibraryException)
        {
            return Stream.Null;
        }
    }

    private void ShowSizes(Profile profile)
    {
        var columns = TextScale.Current > 1.3 ? 2 : 3;
        if (Sizes.Count == 0)
        {
            Sizes.ColumnDefinitions = [.. Enumerable.Range(0, columns).Select(_ => new ColumnDefinition(GridLength.Star))];
            Sizes.RowDefinitions = [.. Enumerable.Range(0, Preset.All.Count / columns).Select(_ => new RowDefinition(GridLength.Auto))];
            foreach (var difficulty in Preset.All.Select(p => p.Difficulty))
            {
                var choice = new Button { FontSize = 15, Padding = new Thickness(4, 8), MinimumHeightRequest = 64, AutomationId = "size-" + difficulty };
                choice.Clicked += (_, _) =>
                {
                    _difficulty = difficulty;
                    Refresh();
                };
                Sizes.Add(choice, (int)difficulty % columns, (int)difficulty / columns);
            }
        }

        foreach (var preset in Preset.All)
        {
            var (rows, count) = preset.Size(_mode);
            var key = Key with { Rows = rows, Columns = count };
            var solved = profile.RecordOf(key) is not null;
            var chosen = preset.Difficulty == _difficulty;
            var (name, size) = (Text.Of(preset.Difficulty), Text.SizeOf(_mode, preset));
            var state = profile.ActiveOf(key) is not null ? S.InProgress : solved ? S.Solved : null;
            var button = (Button)Sizes[(int)preset.Difficulty];
            button.Text = $"{(solved ? "✓ " : string.Empty)}{name}\n{size}";
            button.SetDynamicResource(StyleProperty, chosen ? "Primary" : "Secondary");
            SemanticProperties.SetDescription(button, string.Join(", ", new[] { name, size, state, chosen ? S.PieceSelected : null }.OfType<string>()));
        }
    }

    private async void OnPlay(object? sender, EventArgs e)
    {
        if (Game is not { } game || _starting)
        {
            return;
        }

        if (game.Profile.ActiveOf(Key) is { } active)
        {
            await OpenAsync(new PlayPage(active.Id));
        }
        else
        {
            await StartAsync(game);
        }
    }

    private async void OnStartOver(object? sender, EventArgs e)
    {
        var name = Host.TitleOf(_entry?.Key);
        if (!_starting && await MayDestroyAsync(Text.Format(S.GuardStartOver, name), S.StartOverTitle, S.StartOverText, S.StartOver, S.StartOverNo) && Game is { } game)
        {
            await StartAsync(game);
        }
    }

    private async Task StartAsync(PlayerGame game)
    {
        _starting = true;
        var attempt = Create(game, _mode, _entry?.Key, Preset, _rotation, AssistRow.IsOn, NumbersRow.IsOn);
        if (game.Change(p => p.Start(attempt)))
        {
            await OpenAsync(new PlayPage(attempt.Id));
        }

        _starting = false;
    }

    /// <summary>A new shuffled puzzle.</summary>
    internal static Attempt Create(PlayerGame game, PuzzleMode mode, ContentKey? content, Preset preset, bool rotation, bool assist, bool numbers)
    {
        var seed = unchecked((ulong)Random.Shared.NextInt64(long.MinValue, long.MaxValue));
        return mode == PuzzleMode.Jigsaw
            ? Attempt.CreateJigsaw(preset, content!, seed, rotation, assist, Aspect, Guid.NewGuid(), game.Now)
            : Attempt.CreateSliding(preset, content, seed, numbers, Guid.NewGuid(), game.Now);
    }

    /// <summary>The shape of the window, so that the pieces are spread where there is room.</summary>
    internal static double Aspect => Application.Current?.Windows.FirstOrDefault() is { Width: > 0, Height: > 0 } window ? Math.Clamp(window.Width / window.Height, 0.5, 2) : 1;

    private async void OnPictures(object? sender, EventArgs e) => await Navigation.PopAsync(false);

    private async void OnUpdate(object? sender, EventArgs e)
    {
        if (Update is { } entry && await FetchAsync(entry) && IsShown && Game is { IsClosed: false })
        {
            _entry = entry;
            Picture.Source = ImageSource.FromStream(OpenPictureAsync);
            Refresh();
        }
    }
}
