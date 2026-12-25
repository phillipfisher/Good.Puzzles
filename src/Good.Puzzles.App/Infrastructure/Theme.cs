using Good.Family.Client;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Infrastructure;

/// <summary>The Good Games menu colors for the shared player screens.</summary>
public static class Theme
{
    public static FamilyPalette Light { get; } = new(Hex("#F6F7FB"), Hex("#FFFFFF"), Hex("#101344"), Hex("#4F5379"), Hex("#7440DC"), Hex("#FFFFFF"), Hex("#6C7098"), Hex("#C02647"));

    public static FamilyPalette Dark { get; } = new(Hex("#0B0E33"), Hex("#1B1F57"), Hex("#F6F7FB"), Hex("#C4C7E6"), Hex("#C2A8FF"), Hex("#101344"), Hex("#8F95CC"), Hex("#FF9DB0"));

    public static FamilyTheme Family { get; } = new(Light, Dark);

    public static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

    public static void Apply(Appearance appearance)
    {
        if (Application.Current is { } app)
        {
            app.UserAppTheme = appearance switch
            {
                Appearance.Light => AppTheme.Light,
                Appearance.Dark => AppTheme.Dark,
                _ => AppTheme.Unspecified,
            };
        }
    }

    private static Color Hex(string value) => Color.FromArgb(value);
}
