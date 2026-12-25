using System.Reflection;
using Good.Family.Client;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;

namespace Good.Puzzles.App.Pages;

public partial class AboutPage : AppPage
{
    private const string SupportAddress = "https://phillipfisher.github.io/Good.Games.Website/games/good-puzzles/";
    private string? _open;

    public AboutPage()
    {
        InitializeComponent();
        Prepare();
        var data = typeof(AboutPage).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToLookup(a => a.Key, a => a.Value);
        VersionLabel.Text = Text.Format(S.Version, data["DisplayVersion"].First()!, data["BuildNumber"].First()!);
    }

    private async void OnFamily(object? sender, EventArgs e)
    {
        if (!await Service<IFamilyAppLauncher>().OpenAsync())
        {
            await TellAsync(S.OpenFamily, S.FamilyMissing);
        }
    }

    private async void OnSupport(object? sender, EventArgs e)
    {
        try
        {
            if (await Launcher.Default.OpenAsync(SupportAddress))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or InvalidOperationException)
        {
            // Told below.
        }

        await TellAsync(S.Support, Text.Format(S.SupportFailed, SupportAddress));
    }

    private async void OnPrivacy(object? sender, EventArgs e) => await ShowDocumentAsync("privacy.md");

    private async void OnLicenses(object? sender, EventArgs e) => await ShowDocumentAsync("notices.md");

    private async Task ShowDocumentAsync(string name)
    {
        _open = _open == name ? null : name;
        DocumentLabel.IsVisible = _open is not null;
        if (_open is null)
        {
            return;
        }

        using var reader = new StreamReader(await FileSystem.Current.OpenAppPackageFileAsync(name));
        DocumentLabel.Text = (await reader.ReadToEndAsync()).Replace("#", string.Empty, StringComparison.Ordinal).Replace("**", string.Empty, StringComparison.Ordinal).Replace("`", string.Empty, StringComparison.Ordinal);
    }
}
