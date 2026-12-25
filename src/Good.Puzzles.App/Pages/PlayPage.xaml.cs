using System.Collections.Immutable;
using Good.Puzzles.App.Controls;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;

namespace Good.Puzzles.App.Pages;

/// <summary>
/// One puzzle: the board, its tools, the box top and the end. Every step goes through <see cref="PlayerGame"/> first and is
/// only shown when it was accepted.
/// </summary>
public partial class PlayPage : AppPage
{
    private Guid _id;
    private Attempt _attempt;
    private PuzzleImage? _image;
    private BoxTopTable? _boxTop;
    private SlidingTable? _sliding;
    private JigsawTable? _jigsaw;
    private bool _loading;
    private bool _isGone;
    private bool _isBoxTopOpen;
    private bool _isSteering;
    private string? _news;
    private (bool Wide, int Columns)? _layout;

    public PlayPage(Guid attempt)
    {
        InitializeComponent();
        _id = attempt;
        _attempt = Game!.Profile.Find(attempt)!;
        TitleLabel.Text = Host.TitleOf(_attempt.Content);
        var isJigsaw = _attempt.Mode == PuzzleMode.Jigsaw;
        BoxTopButton.IsVisible = _attempt.Mode != PuzzleMode.SlidingNumber;
        ShakeButton.IsVisible = EdgesButton.IsVisible = isJigsaw;
        RotateButton.IsVisible = TurnButton.IsVisible = isJigsaw && _attempt.Rotation;
        Prepare();
    }

    private Table? Main => (Table?)_jigsaw ?? _sliding;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Main is null && !_loading)
        {
            _loading = true;
            await LoadAsync();
            _loading = false;
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        Board.Table?.Cancel();
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        if (Handler is null)
        {
            _isGone = true;
            Board.Table = null;
            _sliding?.Dispose();
            _jigsaw?.Dispose();
            _boxTop?.Dispose();
            _image?.Dispose();
            (_sliding, _jigsaw, _boxTop, _image) = (null, null, null, null);
        }
    }

    protected override void Refresh()
    {
        if (Main is not { } main || Game?.Profile.Find(_id) is not { } attempt)
        {
            return;
        }

        _attempt = attempt;
        var preferences = Host.Preferences;
        var done = attempt.IsCompleted;
        main.AcceptsInput = Game.AcceptsInput && !done;
        if (_boxTop is not null)
        {
            _boxTop.AcceptsInput = Game.AcceptsInput;
        }

        if (_sliding is not null)
        {
            _sliding.ShowNumbers = attempt.Sliding!.NumberOverlay;
        }

        Board.Mat = preferences.Mat;
        var wanted = _isBoxTopOpen ? _boxTop : main;
        if (!ReferenceEquals(Board.Table, wanted))
        {
            Board.Table = wanted;
        }

        SemanticProperties.SetDescription(Board, _isBoxTopOpen ? S.BoxTopOpen : _jigsaw is not null ? $"{S.JigsawMat}. {S.JigsawMatHint}" : string.Empty);
        _isSteering &= _jigsaw?.Selected is not null && !_isBoxTopOpen;
        Tools.IsVisible = !done && !_isSteering;
        Steering.IsVisible = !done && _isSteering;
        DonePanel.IsVisible = done;
        BoxTopButton.IsOn = _isBoxTopOpen;
        BoxTopButton.Text = _isBoxTopOpen ? S.BoxTopBack : S.BoxTop;
        ShakeButton.IsEnabled = EdgesButton.IsEnabled = SettingsButton.IsEnabled = !_isBoxTopOpen;
        RotateButton.IsEnabled = !_isBoxTopOpen && _jigsaw?.Selected is not null;
        EdgesButton.IsOn = attempt.Jigsaw?.ShowEdgesOnly == true;
        EdgesButton.Text = EdgesButton.IsOn ? S.ShowAll : S.EdgesOnly;
        FindButton.IsVisible = _jigsaw is not null && !done && !_isBoxTopOpen && PlatformAccess.NeedsButtons;
        ShowStatus();
        if (done)
        {
            var record = Game.Profile.RecordOf(attempt.Key);
            DoneNote.Text = string.Join(" · ", new[] { $"{Text.Of(attempt.Key.Difficulty)}, {Text.SizeOf(attempt.Mode, Preset.Of(attempt.Key.Difficulty))}", preferences.ShowMoveCount && record is not null ? Text.MovesOf(attempt.MoveCount) : null }.OfType<string>());
        }

        Board.UpdateButtons();
        Board.Redraw();
        Arrange();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        Arrange();
    }

    protected override async Task GoBackAsync()
    {
        if (_isBoxTopOpen)
        {
            ShowBoxTop(false);
        }
        else if (_isSteering)
        {
            StopSteering();
        }
        else
        {
            await base.GoBackAsync();
        }
    }

    protected override bool OnKey(AppKey key)
    {
        if (Board.Table is not { } table)
        {
            return false;
        }

        switch (key)
        {
            case AppKey.BoxTop when BoxTopButton.IsVisible && !_attempt.IsCompleted:
                ShowBoxTop(!_isBoxTopOpen);
                return true;
            case AppKey.Fit:
                table.Fit();
                return true;
            case AppKey.ZoomIn or AppKey.ZoomOut:
                table.ZoomBy(key == AppKey.ZoomIn ? 1.25 : 0.8);
                return true;
            case AppKey.Up or AppKey.Right or AppKey.Down or AppKey.Left when !_isBoxTopOpen && table.AcceptsInput:
                var direction = (Direction)(key - AppKey.Up);
                if (_sliding is not null && SlidingBoard.MoveBlank(_sliding.Board, Opposite(direction)) is { } moved)
                {
                    // An arrow moves the tile that can go that way.
                    Slide(moved);
                }
                else if (_jigsaw?.Selected is not null)
                {
                    Nudge(direction);
                }

                return _sliding is not null || _jigsaw?.Selected is not null;
            case AppKey.Place when _jigsaw?.Selected is not null && !_isBoxTopOpen:
                _jigsaw.Place();
                return true;
            case AppKey.Rotate when RotateButton.IsVisible && RotateButton.IsEnabled:
                _jigsaw!.Rotate();
                return true;
            default:
                return false;
        }
    }

    private static Direction Opposite(Direction direction) => (Direction)(((int)direction + 2) % 4);

    private async Task LoadAsync()
    {
        var content = _attempt.Content;
        try
        {
            if (content is not null)
            {
                if (!Host.Library.IsInstalled(content) && Host.Library.Pictures.SelectMany(p => new[] { p.Entry, p.Update }).FirstOrDefault(e => e?.Key == content) is { } entry)
                {
                    // The puzzle is safe, only its picture is not on this device.
                    await FetchAsync(entry);
                }

                var package = await Host.Library.OpenAsync(content);
                _image = await Task.Run(() => PuzzleImage.Decode(package.Image));
                SemanticProperties.SetHint(BoxTopButton, package.Info.AltText);
            }
        }
        catch (Exception ex) when (ex is LibraryException or InvalidDataFormatException)
        {
            if (IsShown)
            {
                await TellAsync(S.PictureProblem, Text.Of(ex is LibraryException library ? library.Error : LibraryError.Invalid));
                await base.GoBackAsync();
            }

            return;
        }

        // The page may have been left while the picture was decoded.
        if (_isGone || Game?.Profile.Find(_id) is null)
        {
            _image?.Dispose();
            _image = null;
            return;
        }

        if (_image is not null)
        {
            _boxTop = new BoxTopTable(_image);
            _boxTop.CameraMoved += camera =>
            {
                Game?.Look(_id, null, camera);
                ShowFit();
            };
            _boxTop.Look(_attempt.PreviewCamera);
        }

        if (_attempt.Jigsaw is not null)
        {
            _jigsaw = new JigsawTable(_image!);
            _jigsaw.Dropped += OnDropped;
            _jigsaw.SelectionChanged += OnSelectionChanged;
        }
        else
        {
            _sliding = new SlidingTable(_image);
            _sliding.Moved += cell =>
            {
                if (SlidingBoard.Move(_attempt.Sliding!.Board, cell) is { } moved)
                {
                    Slide(moved);
                }
            };
        }

        Main!.CameraMoved += camera =>
        {
            Game?.Look(_id, camera, null);
            ShowFit();
        };
        ShowAttempt();
        Busy.IsRunning = Busy.IsVisible = false;
        Refresh();
    }

    /// <summary>Shows the current attempt from its saved view, or everything when it is new.</summary>
    private void ShowAttempt()
    {
        var main = Main!;
        main.ReduceMotion = Host.ReduceMotion;
        _sliding?.Show(_attempt.Sliding!.Board);
        _jigsaw?.Show(_attempt.Jigsaw!);
        if (_jigsaw is not null && _attempt.BoardCamera == Camera.Default)
        {
            main.StartFitted = true;
            main.Fit();
        }
        else
        {
            main.Look(_attempt.BoardCamera);
        }
    }

    private void Slide(ImmutableArray<int> board)
    {
        if (Game is { } game && !IsAsking && game.Advance(_attempt.With(board)))
        {
            After(game, SoundKind.Slide);
        }
    }

    private void OnDropped(DropResult drop)
    {
        if (Game is not { } game || IsAsking || !game.Advance(_attempt.With(drop)))
        {
            _jigsaw!.Show(_attempt.Jigsaw!);
            return;
        }

        After(game, drop.Joined ? SoundKind.Snap : null);
        if (drop.Joined && !_attempt.IsCompleted)
        {
            _jigsaw!.Flash(drop.Group);
            Say($"{S.Joined}. {CountText}");
        }
        else if (_isSteering)
        {
            Say(SelectionText);
        }
    }

    /// <summary>Shows an accepted step, and the end when it was the last one.</summary>
    private void After(PlayerGame game, SoundKind? sound)
    {
        _attempt = game.Profile.Find(_id)!;
        _news = null;
        _sliding?.Show(_attempt.Sliding!.Board);
        _jigsaw?.Show(_attempt.Jigsaw!);
        if (_attempt.IsCompleted)
        {
            Host.Feedback.Play(SoundKind.Complete);
            Refresh();
            Main!.Fit();
            _ = CelebrateAsync(game);
            return;
        }

        if (sound is { } kind)
        {
            Host.Feedback.Play(kind);
        }

        ShowStatus();
        Board.UpdateButtons();
    }

    private async Task CelebrateAsync(PlayerGame game)
    {
        SemanticScreenReader.Announce(S.DoneTitle);
        try
        {
            // Nothing is promised before it is on the disk.
            await game.FlushAsync();
        }
        catch (IOException)
        {
            // The page asks to try again, and the frame comes with the main menu.
            return;
        }

        await Task.Delay(1400);
        if (IsShown && !game.IsClosed && _attempt.IsCompleted)
        {
            await ShowRewardsAsync();
        }
    }

    private string CountText => Text.Format(S.JoinedCount, _attempt.Jigsaw!.ConnectedPieces, _attempt.Jigsaw.Geometry.Count);

    private string SelectionText
    {
        get
        {
            var name = Text.Format(S.PieceName, _jigsaw!.SelectedPiece!.Value + 1);
            if (!_isSteering)
            {
                return Text.Format(S.PieceChosen, name);
            }

            if (_jigsaw.StepsToFit() is not { } way)
            {
                return Text.Format(S.PieceTurn, name);
            }

            var steps = Text.WayOf(way.X, way.Y);
            return steps.Length == 0 ? Text.Format(S.PieceClose, name) : Text.Format(S.PieceWay, name, steps);
        }
    }

    private void ShowStatus()
    {
        var text = _isBoxTopOpen ? S.BoxTopOpen
            : _news is not null ? _news
            : _jigsaw is null ? !_attempt.IsCompleted && _attempt.Mode == PuzzleMode.SlidingNumber && _attempt.MoveCount == 0 ? S.Goal : Host.Preferences.ShowMoveCount ? Text.MovesOf(_attempt.MoveCount) : $"{Text.Of(_attempt.Key.Difficulty)} · {Text.SizeOf(_attempt.Mode, Preset.Of(_attempt.Key.Difficulty))}"
            : _jigsaw.Selected is not null ? SelectionText
            : _attempt.Jigsaw!.ShowEdgesOnly ? $"{S.EdgesOn} {CountText}"
            : CountText;
        if (StatusLabel.Text != text)
        {
            StatusLabel.Text = text;
        }

        ShowFit();
    }

    private void Say(string text)
    {
        ShowStatus();
        SemanticScreenReader.Announce(text);
    }

    /// <summary>A sliding board only needs this when it is zoomed in.</summary>
    private void ShowFit()
    {
        var visible = _jigsaw is not null || (_isBoxTopOpen ? _boxTop!.IsZoomed : _sliding?.IsZoomed == true);
        if (FitButton.IsVisible != visible)
        {
            FitButton.IsVisible = visible;
            _layout = null;
            Arrange();
        }
    }

    private void ShowBoxTop(bool open)
    {
        if (_boxTop is null)
        {
            return;
        }

        _isBoxTopOpen = open;
        Refresh();
        SemanticScreenReader.Announce(open ? S.BoxTopOpen : StatusLabel.Text);
    }

    private void OnBoxTop(object? sender, EventArgs e) => ShowBoxTop(!_isBoxTopOpen);

    private void OnFit(object? sender, EventArgs e) => Board.Table?.Fit();

    private void OnShake(object? sender, EventArgs e)
    {
        if (Game is not { } game || _jigsaw is null)
        {
            return;
        }

        var shaken = Jigsaw.Shake(_attempt.Jigsaw!, Board.Height > 0 ? Board.Width / Board.Height : 1);
        if (ReferenceEquals(shaken, _attempt.Jigsaw))
        {
            _news = S.ShakeNothing;
        }
        else if (game.Advance(_attempt with { Jigsaw = shaken }))
        {
            _jigsaw.SelectedPiece = null;
            After(game, SoundKind.Shake);
            _news = S.ShakeDone;
        }

        Say(_news ?? CountText);
    }

    private void OnEdges(object? sender, EventArgs e)
    {
        var state = _attempt.Jigsaw!;
        if (Game?.Advance(_attempt with { Jigsaw = state with { ShowEdgesOnly = !state.ShowEdgesOnly } }) == true)
        {
            After(Game, null);
            Refresh();
            Say(_attempt.Jigsaw!.ShowEdgesOnly ? S.EdgesOn : CountText);
        }
    }

    private void OnRotate(object? sender, EventArgs e) => _jigsaw?.Rotate();

    private void OnPlace(object? sender, EventArgs e) => _jigsaw?.Place();

    private void OnUp(object? sender, EventArgs e) => Nudge(Direction.Up);

    private void OnRight(object? sender, EventArgs e) => Nudge(Direction.Right);

    private void OnDown(object? sender, EventArgs e) => Nudge(Direction.Down);

    private void OnLeft(object? sender, EventArgs e) => Nudge(Direction.Left);

    private void Nudge(Direction direction)
    {
        if (_jigsaw?.SelectedPiece is { } piece)
        {
            _jigsaw.Nudge(direction == Direction.Right ? 1 : direction == Direction.Left ? -1 : 0, direction == Direction.Down ? 1 : direction == Direction.Up ? -1 : 0);
            _jigsaw.Reveal(piece);
        }
    }

    private void OnSelectionChanged()
    {
        _news = null;
        Refresh();
    }

    private async void OnFind(object? sender, EventArgs e)
    {
        if (_jigsaw?.State is { } state)
        {
            await OpenAsync(new FindPage(state, _jigsaw.SelectedPiece, piece =>
            {
                _isSteering = true;
                _jigsaw.SelectedPiece = piece;
                _jigsaw.Reveal(piece);
                Refresh();
                Say(SelectionText);
            }));
        }
    }

    private void OnSteered(object? sender, EventArgs e) => StopSteering();

    private void StopSteering()
    {
        _isSteering = false;
        _jigsaw!.SelectedPiece = null;
        Refresh();
    }

    private async void OnSettings(object? sender, EventArgs e)
    {
        var find = false;
        var rows = new VerticalStackLayout { Spacing = 8 };
        var sheet = new Sheet(S.QuickSettings, _attempt.Rotation ? S.OptionRotationNote : string.Empty, S.Done, null, rows);
        if (_attempt.Mode == PuzzleMode.SlidingPicture)
        {
            Add(S.OptionNumbers, S.OptionNumbersNote, "numbers", _attempt.Sliding!.NumberOverlay, on => Update(a => a with { Sliding = a.Sliding! with { NumberOverlay = on } }));
        }

        if (_attempt.Jigsaw is { } jigsaw)
        {
            Add(S.OptionAssist, S.OptionAssistNote, "assist", jigsaw.BoardAssist, on => Update(a => a with { Jigsaw = a.Jigsaw! with { BoardAssist = on } }));
            var button = new Button { Text = S.FindPiece, AutomationId = "find" };
            button.SetDynamicResource(StyleProperty, "Secondary");
            SemanticProperties.SetHint(button, S.JigsawMatHint);
            button.Clicked += (_, _) =>
            {
                find = true;
                sheet.Dismiss();
            };
            rows.Add(button);
        }
        else
        {
            Add(S.ShowMoves, string.Empty, "moves", Host.Preferences.ShowMoveCount, on => Set(p => p with { ShowMoveCount = on }));
        }

        Add(S.HighContrast, string.Empty, "contrast", Host.Preferences.Mat == Mat.HighContrast, on => Set(p => p with { Mat = on ? Mat.HighContrast : Mat.Default }));
        Add(S.Sound, string.Empty, "sound", Host.Preferences.Sound, on => Set(p => p with { Sound = on }));
        if (SettingsPage.CanVibrate)
        {
            Add(S.Haptics, string.Empty, "haptics", Host.Preferences.Haptics, on => Set(p => p with { Haptics = on }));
        }

        await ShowAsync(sheet);
        if (find && IsShown)
        {
            OnFind(this, EventArgs.Empty);
        }

        void Add(string title, string note, string key, bool on, Action<bool> changed)
        {
            var row = new SwitchRow { Title = title, Note = note, Key = key, IsOn = on };
            row.Changed += changed;
            rows.Add(row);
        }

        void Set(Func<PlayerPreferences, PlayerPreferences> change)
        {
            Game?.Change(p => p with { Preferences = change(p.Preferences) });
            Refresh();
        }

        void Update(Func<Attempt, Attempt> change)
        {
            if (Game?.Advance(change(_attempt)) == true)
            {
                After(Game, null);
                Refresh();
            }
        }
    }

    private void OnAgain(object? sender, EventArgs e)
    {
        if (Game is not { } game || !_attempt.IsCompleted)
        {
            return;
        }

        // The result is kept, so nothing is lost and nobody has to be asked.
        var next = SetupPage.Create(game, _attempt.Mode, _attempt.Content, Preset.Of(_attempt.Key.Difficulty), _attempt.Rotation, _attempt.Jigsaw?.BoardAssist ?? false, _attempt.Sliding?.NumberOverlay ?? false);
        if (game.Change(p => p.Start(next)))
        {
            _id = next.Id;
            _attempt = next;
            _news = null;
            _boxTop?.Look(next.PreviewCamera);
            ShowAttempt();
            Refresh();
        }
    }

    private async void OnChangeDifficulty(object? sender, EventArgs e)
    {
        var entry = Host.Library.Pictures.FirstOrDefault(p => p.Entry.Info.Id == _attempt.Content?.Id)?.Entry;
        if (_attempt.Content is not null && entry is null)
        {
            await LeaveToAsync(() => new LibraryPage(_attempt.Mode));
            return;
        }

        await LeaveToAsync(() => new SetupPage(_attempt.Mode, entry, _attempt.Key));
    }

    private async void OnLibrary(object? sender, EventArgs e) =>
        await LeaveToAsync(() => _attempt.Content is null ? new SetupPage(PuzzleMode.SlidingNumber, null, _attempt.Key) : new LibraryPage(_attempt.Mode));

    /// <summary>Goes back to a page of this kind, or puts one in the place of this page.</summary>
    private async Task LeaveToAsync(Func<Page> create)
    {
        var stack = Navigation.NavigationStack.ToList();
        var wanted = create();
        var found = stack.FindLastIndex(p => p?.GetType() == wanted.GetType());
        if (found < 0)
        {
            Navigation.InsertPageBefore(wanted, this);
        }
        else
        {
            foreach (var page in stack.Skip(found + 1).Where(p => p != this).ToList())
            {
                Navigation.RemovePage(page);
            }
        }

        await Navigation.PopAsync(!Host.ReduceMotion);
    }

    /// <summary>Tools below the board, or beside it when the window is wide. Two rows when words need the space.</summary>
    private void Arrange()
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        var scale = TextScale.Current;
        var wide = Width > Height * 1.15 && Width >= 560;
        var rail = Math.Clamp(Width * 0.26, 210, 300);
        var tools = Tools.Children.Cast<IconButton>().Where(b => b.IsVisible).ToList();
        var room = wide ? rail : Math.Min(Width, 720);
        var fit = Math.Max(1, (int)((room - 14) / (68 * Math.Clamp(scale, 1, 2))));
        // Rows of the same length look better than one that is left over.
        var columns = tools.Count <= fit ? Math.Max(tools.Count, 1) : Math.Min(fit, (tools.Count + 1) / 2);
        columns = wide ? Math.Min(columns, 2) : columns;
        if (_layout == (wide, columns))
        {
            return;
        }

        _layout = (wide, columns);
        Tools.ColumnDefinitions = [.. Enumerable.Range(0, columns).Select(_ => new ColumnDefinition(GridLength.Star))];
        Tools.RowDefinitions = [.. Enumerable.Range(0, (tools.Count + columns - 1) / columns).Select(_ => new RowDefinition(GridLength.Auto))];
        for (var i = 0; i < tools.Count; i++)
        {
            Grid.SetColumn(tools[i], i % columns);
            Grid.SetRow(tools[i], i / columns);
        }

        Stage.ColumnDefinitions = wide ? [new ColumnDefinition(GridLength.Star), new ColumnDefinition(rail)] : [new ColumnDefinition(GridLength.Star)];
        Stage.RowDefinitions = wide ? [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)] : [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)];
        Grid.SetColumn(Header, wide ? 1 : 0);
        foreach (var view in (View[])[Board, Busy])
        {
            Grid.SetRow(view, wide ? 0 : 1);
            Grid.SetRowSpan(view, wide ? 2 : 1);
        }

        Grid.SetColumn(Bottom, wide ? 1 : 0);
        Grid.SetRow(Bottom, wide ? 1 : 2);
        // With very large text the tools scroll, so that the board always keeps most of the screen.
        Bottom.MaximumHeightRequest = wide ? double.PositiveInfinity : Math.Max(150, Height * 0.42);
    }
}
