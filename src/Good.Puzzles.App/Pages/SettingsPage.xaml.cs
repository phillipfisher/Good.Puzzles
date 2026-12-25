using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Pages;

public partial class SettingsPage : AppPage
{
    private bool _updating;

    public SettingsPage()
    {
        InitializeComponent();
        Prepare();
        List<string> choices = [S.ChoicePreset, S.ChoiceOn, S.ChoiceOff];
        DifficultyPicker.ItemsSource = Enum.GetValues<Difficulty>().Select(Text.Of).ToList();
        NumbersPicker.ItemsSource = choices;
        AssistPicker.ItemsSource = choices;
        AppearancePicker.ItemsSource = new List<string> { S.AppearanceSystem, S.AppearanceLight, S.AppearanceDark };
        HapticsRow.IsVisible = CanVibrate;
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
        _updating = true;
        DifficultyPicker.SelectedIndex = (int)preferences.DefaultDifficulty;
        NumbersPicker.SelectedIndex = (int)preferences.SlidingNumberOverlay;
        AssistPicker.SelectedIndex = (int)preferences.JigsawBoardAssist;
        AppearancePicker.SelectedIndex = (int)preferences.Appearance;
        RotationRow.IsOn = preferences.JigsawRotation;
        MovesRow.IsOn = preferences.ShowMoveCount;
        SoundRow.IsOn = preferences.Sound;
        HapticsRow.IsOn = preferences.Haptics;
        ContrastRow.IsOn = preferences.Mat == Mat.HighContrast;
        _updating = false;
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

    private void OnPicked(object? sender, EventArgs e)
    {
        if (_updating || sender is not Picker { SelectedIndex: >= 0 } picker)
        {
            return;
        }

        var index = picker.SelectedIndex;
        Change(p => ReferenceEquals(picker, DifficultyPicker) ? p with { DefaultDifficulty = (Difficulty)index }
            : ReferenceEquals(picker, NumbersPicker) ? p with { SlidingNumberOverlay = (Choice)index }
            : ReferenceEquals(picker, AssistPicker) ? p with { JigsawBoardAssist = (Choice)index }
            : p with { Appearance = (Appearance)index });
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
