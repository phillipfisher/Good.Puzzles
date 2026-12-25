using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Pages;

public partial class SettingsPage : AppPage
{
    public SettingsPage()
    {
        InitializeComponent();
        Prepare();
        List<string> choices = [S.ChoicePreset, S.ChoiceOn, S.ChoiceOff];
        DifficultyRow.Options = Enum.GetValues<Difficulty>().Select(Text.Of).ToList();
        NumbersRow.Options = choices;
        AssistRow.Options = choices;
        AppearanceRow.Options = new List<string> { S.AppearanceSystem, S.AppearanceLight, S.AppearanceDark };
        HapticsRow.IsVisible = CanVibrate;
        DifficultyRow.Changed += i => Change(p => p with { DefaultDifficulty = (Difficulty)i });
        NumbersRow.Changed += i => Change(p => p with { SlidingNumberOverlay = (Choice)i });
        AssistRow.Changed += i => Change(p => p with { JigsawBoardAssist = (Choice)i });
        AppearanceRow.Changed += i => Change(p => p with { Appearance = (Appearance)i });
        RotationRow.Changed += on => Change(p => p with { JigsawRotation = on });
        MovesRow.Changed += on => Change(p => p with { ShowMoveCount = on });
        SoundRow.Changed += on => Change(p => p with { Sound = on });
        HapticsRow.Changed += on => Change(p => p with { Haptics = on });
        ContrastRow.Changed += on => Change(p => p with { Mat = on ? Mat.HighContrast : Mat.Default });
    }

    /// <summary>Desktops and most tablets have nothing that vibrates.</summary>
    internal static bool CanVibrate => HapticFeedback.Default.IsSupported && !OperatingSystem.IsWindows();

    protected override void Refresh()
    {
        var preferences = Host.Preferences;
        DifficultyRow.SelectedIndex = (int)preferences.DefaultDifficulty;
        NumbersRow.SelectedIndex = (int)preferences.SlidingNumberOverlay;
        AssistRow.SelectedIndex = (int)preferences.JigsawBoardAssist;
        AppearanceRow.SelectedIndex = (int)preferences.Appearance;
        RotationRow.IsOn = preferences.JigsawRotation;
        MovesRow.IsOn = preferences.ShowMoveCount;
        SoundRow.IsOn = preferences.Sound;
        HapticsRow.IsOn = preferences.Haptics;
        ContrastRow.IsOn = preferences.Mat == Mat.HighContrast;
        FramesButton.IsVisible = Game!.Profile.EarnedFrames.Length > 0;
    }

    private void Change(Func<PlayerPreferences, PlayerPreferences> change)
    {
        if (Game is not { IsClosed: false } game)
        {
            return;
        }

        game.Change(p => p with { Preferences = change(p.Preferences) });
        Theme.Apply(Host.Preferences.Appearance);
        // Shows what is really kept, also when the last change could not be saved.
        Refresh();
    }

    private async void OnStorage(object? sender, EventArgs e) => await OpenAsync(new StoragePage());

    private async void OnFrames(object? sender, EventArgs e) => await ShowFramesAsync();

    private async void OnAbout(object? sender, EventArgs e) => await OpenAsync(new AboutPage());

    private async void OnClear(object? sender, EventArgs e)
    {
        if (await MayDestroyAsync(S.ClearResults, S.ClearResultsTitle, S.ClearResultsText, S.Clear, S.KeepProgress))
        {
            Game?.Change(p => p.ClearRecords());
        }
    }

    private async void OnReset(object? sender, EventArgs e)
    {
        if (await MayDestroyAsync(S.ResetAll, S.ResetAllTitle, S.ResetAllText, S.Delete, S.KeepProgress))
        {
            Game?.Change(p => p.Reset());
            Refresh();
        }
    }
}
