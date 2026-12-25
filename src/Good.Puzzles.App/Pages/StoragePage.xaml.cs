using System.Globalization;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Content;

namespace Good.Puzzles.App.Pages;

/// <summary>Downloaded pictures of all players on this device. Nothing here can touch progress.</summary>
public partial class StoragePage : AppPage
{
    private bool _updating;
    private bool _busy;

    public StoragePage()
    {
        InitializeComponent();
        Prepare();
        LimitPicker.ItemsSource = LibrarySettings.Limits.Select(l => Text.Format(S.StorageLimitValue, l)).ToList();
        CellularRow.Changed += on => Set(s => s with { AllowCellular = on });
    }

    protected override async void Refresh()
    {
        var library = Host.Library;
        _updating = true;
        UsedLabel.Text = Text.Format(S.StorageUsed, Text.Megabytes(library.DownloadedBytes), library.Settings.LimitMiB, library.DownloadedCount);
        BundledLabel.Text = Text.Format(S.StorageBundled, library.BundledCount);
        LimitPicker.SelectedIndex = LibrarySettings.Limits.ToList().IndexOf(library.Settings.LimitMiB);
        CellularRow.IsOn = library.Settings.AllowCellular;
        CheckLabel.Text = library.Settings.LastCheck is { } last ? Text.Format(S.LastCheck, last.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)) : S.NeverChecked;
        _updating = false;
        var unused = await library.CountUnusedAsync();
        ClearButton.IsEnabled = unused > 0;
        ClearLabel.Text = unused > 0 ? Text.Format(S.ClearUnusedNote, unused) : S.ClearUnusedNone;
    }

    private async void Set(Func<LibrarySettings, LibrarySettings> change) => await RunAsync(() => Host.Library.SetAsync(change));

    /// <summary>One at a time, and with an explanation when it did not work.</summary>
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        string? problem = null;
        try
        {
            await action();
        }
        catch (LibraryException ex)
        {
            problem = Text.Of(ex.Error);
        }

        _busy = false;
        if (IsShown && Game is { IsClosed: false })
        {
            Refresh();
            if (problem is not null)
            {
                await TellAsync(S.GroupPictures, problem);
            }
        }
    }

    private void OnLimit(object? sender, EventArgs e)
    {
        if (!_updating && LimitPicker.SelectedIndex >= 0)
        {
            var limit = LibrarySettings.Limits[LimitPicker.SelectedIndex];
            Set(s => s with { LimitMiB = limit });
        }
    }

    private async void OnCheck(object? sender, EventArgs e)
    {
        CheckButton.IsEnabled = false;
        CheckLabel.Text = S.Checking;
        await RunAsync(async () =>
        {
            await Host.Library.CheckNowAsync();
            SemanticScreenReader.Announce(S.CheckDone);
        });
        CheckButton.IsEnabled = true;
    }

    private async void OnClear(object? sender, EventArgs e) => await RunAsync(Host.Library.ClearUnusedAsync);
}
