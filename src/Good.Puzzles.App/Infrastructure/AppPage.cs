using Good.Family.Client;
using Good.Family.Client.Views;
using Good.Frame.Controls;
using Good.Puzzles.App.Controls;
using Good.Puzzles.App.Services;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;

namespace Good.Puzzles.App.Infrastructure;

/// <summary>
/// Base of every page: safe areas, the playtime notice, questions above the content, keyboard commands, and the message that
/// stays until a failed save worked.
/// </summary>
public abstract class AppPage : ContentPage
{
    private readonly Grid _root = new() { SafeAreaEdges = SafeAreaEdges.None };
    private readonly ContentView _body = new() { SafeAreaEdges = SafeAreaEdges.All };
    private Sheet? _sheet;
    private bool _asksToSave;
    private PlayerGame? _watched;

    protected static PuzzleGame Host => PuzzleGame.Current;

    protected static PlayerGame? Game => PuzzleGame.Current.Game;

    protected static FamilyClient Family => Service<FamilyClient>();

    protected bool IsShown { get; private set; }

    /// <summary>True while a question covers the page.</summary>
    protected bool IsAsking => _sheet is not null;

    protected static T Service<T>()
        where T : notnull => IPlatformApplication.Current!.Services.GetRequiredService<T>();

    /// <summary>Called after InitializeComponent: puts the page's own content below everything shared.</summary>
    protected void Prepare()
    {
        NavigationPage.SetHasNavigationBar(this, false);
#if WINDOWS
        NavigationPage.SetHasBackButton(this, false);
#endif
        SafeAreaEdges = SafeAreaEdges.None;
        this.SetAppThemeColor(BackgroundColorProperty, Theme.Light.Background, Theme.Dark.Background);
        var content = Content;
        Content = null;
        _body.Content = content;
        _root.Add(_body);
        _root.Add(new Grid { SafeAreaEdges = SafeAreaEdges.All, InputTransparent = true, CascadeInputTransparent = false, Children = { new FamilyNotices() } });
        Content = _root;
    }

    /// <summary>Shows what the game is now. Called whenever the page appears and when saving failed or worked again.</summary>
    protected virtual void Refresh()
    {
    }

    protected virtual bool OnKey(AppKey key) => false;

    protected virtual Task GoBackAsync() => Navigation.NavigationStack.Count > 1 ? Navigation.PopAsync(!Host.ReduceMotion) : Task.CompletedTask;

    protected Task OpenAsync(Page page) => Navigation.PushAsync(page, !Host.ReduceMotion);

    protected async void OnBackClicked(object? sender, EventArgs e) => await GoBackAsync();

    protected Task<bool> AskAsync(string title, string message, string yes, string no) => ShowAsync(new Sheet(title, message, yes, no));

    protected Task TellAsync(string title, string message) => ShowAsync(new Sheet(title, message, S.Ok, null));

    /// <summary>One of several values, or null when the player keeps what is chosen now.</summary>
    internal async Task<int?> ChooseAsync(string title, IReadOnlyList<string> options, int current)
    {
        int? result = null;
        var list = new VerticalStackLayout { Spacing = 8 };
        var sheet = new Sheet(title, string.Empty, null, S.Cancel, list);
        for (var i = 0; i < options.Count; i++)
        {
            var index = i;
            var button = new Button { Text = options[i], AutomationId = "choice-" + i };
            button.SetDynamicResource(StyleProperty, i == current ? "Primary" : "Secondary");
            button.MinimumHeightRequest = 52;
            SemanticProperties.SetDescription(button, i == current ? $"{options[i]}, {S.PieceSelected}" : options[i]);
            button.Clicked += (_, _) =>
            {
                result ??= index;
                sheet.Dismiss();
            };
            list.Add(button);
        }

        await ShowAsync(sheet);
        return result;
    }

    /// <summary>
    /// For everything that destroys progress: first the Family PIN when a parent asked for it, then the game's own question.
    /// </summary>
    protected async Task<bool> MayDestroyAsync(string action, string title, string text, string yes, string no)
    {
        if (Game is not { } game || !await Service<FamilyDeleteGuard>().AllowAsync(this, action) || game.IsClosed || !ReferenceEquals(game, Game))
        {
            return false;
        }

        return await AskAsync(title, text, yes, no) && !game.IsClosed && ReferenceEquals(game, Game);
    }

    /// <summary>Downloads a picture after asking. Explains what went wrong, and then returns false.</summary>
    protected async Task<bool> FetchAsync(CatalogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!await AskAsync(Text.Format(S.DownloadTitle, entry.Info.Title), Text.Format(S.DownloadText, Text.Megabytes(entry.Bytes)), S.Download, S.NotNow))
        {
            return false;
        }

        using var stop = new CancellationTokenSource();
        var bar = new ProgressBar { HeightRequest = 12, ProgressColor = Theme.IsDark ? Theme.Dark.Accent : Theme.Light.Accent };
        SemanticProperties.SetDescription(bar, S.Downloading);
        var sheet = new Sheet(S.Downloading, entry.Info.Title, S.Cancel, null, bar);
        var shown = ShowAsync(sheet);
        // Cancel, Back and leaving the page all end the download.
        var ended = CancelAfterAsync(shown, stop);
        LibraryError? error = null;
        try
        {
            await Host.Library.DownloadAsync(entry, new Progress<double>(p => bar.Progress = p), stop.Token);
        }
        catch (LibraryException ex)
        {
            error = ex.Error;
        }
        catch (OperationCanceledException)
        {
            await ended;
            return false;
        }

        sheet.Dismiss();
        await ended;
        if (error is { } problem)
        {
            await TellAsync(S.PictureProblem, Text.Of(problem));
        }

        return error is null;
    }

    private static async Task CancelAfterAsync(Task shown, CancellationTokenSource stop)
    {
        await shown;
        await stop.CancelAsync();
    }

    protected async Task<bool> ShowAsync(Sheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        if (_sheet is not null)
        {
            return false;
        }

        _sheet = sheet;
        _root.Add(sheet);
        SetBodyEnabled(false);
        var result = await sheet.Result;
        _root.Remove(sheet);
        _sheet = null;
        SetBodyEnabled(true);
        return result;
    }

    /// <summary>Congratulates for new frames once. Each is marked as told before it is shown, so it can never come twice.</summary>
    protected async Task ShowRewardsAsync()
    {
        while (Game is { AcceptsInput: true } game && game.Profile.PendingRewards.FirstOrDefault() is { } id)
        {
            if (!game.Change(p => p.Announce(id)))
            {
                return;
            }

            if (Host.Frames.FirstOrDefault(f => f.Id == id) is { } frame
                && await Good.Frame.Frames.FrameRewardPage.ShowAsync(Navigation, frame, Family, FrameText) && !game.IsClosed)
            {
                game.Change(p => p.Equip(id));
            }
        }
    }

    protected async Task ShowFramesAsync()
    {
        if (Game is { } game)
        {
            await Navigation.PushModalAsync(new Good.Frame.Frames.FrameGalleryPage(
                Host.Frames,
                new Good.Frame.Frames.AvatarFrameState(game.Profile.EarnedFrames, game.Profile.EquippedFrame),
                Family,
                id =>
                {
                    game.Change(p => p.Equip(id));
                    return Task.CompletedTask;
                },
                FrameText));
        }
    }

    protected static Good.Frame.Frames.AvatarFrameStrings FrameText => new()
    {
        Unlocked = S.FrameUnlocked,
        Equip = S.FrameEquip,
        Later = S.FrameLater,
        Choose = S.FrameChoose,
        None = S.FrameNone,
        Done = S.FrameDone,
        Equipped = S.FrameEquipped,
    };

    protected override void OnAppearing()
    {
        base.OnAppearing();
        IsShown = true;
        AppKeys.Handler = Handle;
        Watch(Game);
        OnGameChanged(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        IsShown = false;
        Watch(null);
        _sheet?.Dismiss();
    }

    protected override bool OnBackButtonPressed()
    {
        if (_sheet is not null || Navigation.NavigationStack.Count > 1)
        {
            Handle(AppKey.Back);
            return true;
        }

        return base.OnBackButtonPressed();
    }

    private bool Handle(AppKey key)
    {
        if (_sheet is { } sheet)
        {
            if (key == AppKey.Back)
            {
                sheet.Dismiss();
            }

            return true;
        }

        if (OnKey(key))
        {
            return true;
        }

        if (key == AppKey.Back && Navigation.NavigationStack.Count > 1)
        {
            _ = GoBackAsync();
            return true;
        }

        return false;
    }

    private void Watch(PlayerGame? game)
    {
        if (_watched is not null)
        {
            _watched.StatusChanged -= OnGameChanged;
        }

        _watched = game;
        if (game is not null)
        {
            game.StatusChanged += OnGameChanged;
        }
    }

    private void OnGameChanged(object? sender, EventArgs e)
    {
        if (Game is not { IsClosed: false } game)
        {
            return;
        }

        Refresh();
        if (game.SaveFailed && !_asksToSave)
        {
            _ = SaveAgainAsync(game);
        }
    }

    /// <summary>Nothing else can be done until the last action is saved, so the question stays until that worked.</summary>
    private async Task SaveAgainAsync(PlayerGame game)
    {
        _asksToSave = true;
        _sheet?.Dismiss();
        await Task.Yield();
        while (IsShown && !game.IsClosed && game.SaveFailed)
        {
            await ShowAsync(new Sheet(S.SaveFailedTitle, S.SaveFailedText, S.TryAgain, null));
            if (IsShown && !game.IsClosed)
            {
                try
                {
                    await game.FlushAsync();
                }
                catch (IOException)
                {
                    // The question comes again.
                }
            }
        }

        _asksToSave = false;
    }

    private void SetBodyEnabled(bool enabled)
    {
        _body.IsEnabled = enabled;
        _body.InputTransparent = !enabled;
        AutomationProperties.SetExcludedWithChildren(_body, !enabled);
    }
}
