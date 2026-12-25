using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Pages;

public partial class HomePage : AppPage
{
    private bool _greeted;

    public HomePage()
    {
        InitializeComponent();
        Prepare();
    }

    protected override void Refresh()
    {
        var profile = Game!.Profile;
        Badge.AvatarFrame = Host.Frames.FirstOrDefault(f => f.Id == profile.EquippedFrame);
        var attempt = profile.ToContinue;
        ContinueButton.IsVisible = attempt is not null;
        if (attempt is not null)
        {
            ContinueButton.Text = $"{S.Continue}\n{Host.TitleOf(attempt.Content)} · {Text.Of(attempt.Mode)} · {Text.Of(attempt.Key.Difficulty)}";
        }

        FramesButton.IsVisible = profile.EarnedFrames.Length > 0;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        // Side by side, unless the words would not fit.
        var stacked = width < 330 * TextScale.Current;
        Modes.ColumnDefinitions = stacked ? [new ColumnDefinition(GridLength.Star)] : [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)];
        Modes.RowDefinitions = stacked ? [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)] : [new RowDefinition(GridLength.Auto)];
        Grid.SetColumn(JigsawCard, stacked ? 0 : 1);
        Grid.SetRow(JigsawCard, stacked ? 1 : 0);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_greeted || Game is null)
        {
            return;
        }

        _greeted = true;
        if (Host.HasRecoveryNotice)
        {
            Host.HasRecoveryNotice = false;
            await TellAsync(S.RecoveredTitle, S.RecoveredText);
        }

        // Only when the app stopped between earning a frame and showing it.
        await ShowRewardsAsync();
    }

    private async void OnContinue(object? sender, EventArgs e)
    {
        if (Game?.Profile.ToContinue is { } attempt)
        {
            await OpenAsync(new PlayPage(attempt.Id));
        }
    }

    private async void OnSliding(object? sender, EventArgs e) => await OpenAsync(new LibraryPage(PuzzleMode.SlidingPicture));

    private async void OnJigsaw(object? sender, EventArgs e) => await OpenAsync(new LibraryPage(PuzzleMode.Jigsaw));

    private async void OnFrames(object? sender, EventArgs e) => await ShowFramesAsync();

    private async void OnSettings(object? sender, EventArgs e) => await OpenAsync(new SettingsPage());

    private async void OnAbout(object? sender, EventArgs e) => await OpenAsync(new AboutPage());
}
