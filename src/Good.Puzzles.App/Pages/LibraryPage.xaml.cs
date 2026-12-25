using System.Collections.Immutable;
using Good.Puzzles.App.Infrastructure;
using Good.Puzzles.App.Services;
using Good.Puzzles.Content;
using Good.Puzzles.Core;

namespace Good.Puzzles.App.Pages;

/// <summary>One picture as the gallery shows it.</summary>
public sealed record GalleryItem(GalleryPicture Picture, string Id, string Title, string Status, string Description, ImageSource? Thumbnail, bool IsRemote, double Side);

/// <summary>Chooses a picture for a sliding puzzle or a jigsaw.</summary>
public partial class LibraryPage : AppPage
{
    private readonly PuzzleMode _mode;
    private string? _category;
    private object? _shown;

    public LibraryPage(PuzzleMode mode)
    {
        InitializeComponent();
        _mode = mode;
        Header.Title = mode == PuzzleMode.Jigsaw ? S.JigsawPuzzles : S.SlidingPuzzles;
        Tabs.IsVisible = mode != PuzzleMode.Jigsaw;
        Prepare();
    }

    protected override void OnAppearing()
    {
        Host.Library.Changed += OnLibraryChanged;
        base.OnAppearing();
        // Looks for new pictures at most once a day, and only where pictures are chosen.
        _ = Host.Library.CheckIfDueAsync();
    }

    protected override void OnDisappearing()
    {
        Host.Library.Changed -= OnLibraryChanged;
        base.OnDisappearing();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        // After the layout, because Android ignores a list that is filled while it is laid out.
        Dispatcher.Dispatch(() =>
        {
            if (Game is { IsClosed: false })
            {
                Refresh();
            }
        });
    }

    protected override void Refresh()
    {
        if (Width <= 0)
        {
            return;
        }

        var profile = Game!.Profile;
        var pictures = Host.Library.Pictures;
        var categories = pictures.Select(p => p.Entry.Info.Category).Distinct().ToList();
        _category = categories.Contains(_category!) ? _category : null;
        var least = Width >= 700 ? 240 : 165;
        var span = Math.Max(1, (int)((Width - 20) / (least * Math.Clamp(TextScale.Current, 1, 1.8))));
        var side = Math.Min(320, ((Width - 20) / span) - 12);
        var state = (profile.Records, Active(profile), pictures, _category, span, side);
        if (state.Equals(_shown))
        {
            return;
        }

        _shown = state;
        ShowChips(categories);
        Columns.Span = span;
        Gallery.ItemsSource = pictures.Where(p => _category is null || p.Entry.Info.Category == _category).Select(p => Describe(p, profile, side)).ToList();
    }

    private static string Active(Profile profile) => string.Join(' ', profile.Attempts.Where(a => !a.IsCompleted).Select(a => a.Id));

    private GalleryItem Describe(GalleryPicture picture, Profile profile, double side)
    {
        var info = picture.Entry.Info;
        var status = !picture.IsInstalled ? Text.Format(S.DownloadSize, Text.Megabytes(picture.Entry.Bytes))
            : profile.Attempts.Any(a => !a.IsCompleted && a.Mode == _mode && a.Content?.Id == info.Id) ? S.InProgress
            : profile.Records.Any(r => r.Mode == _mode && r.Content?.Id == info.Id) ? "✓ " + S.Solved
            : info.Category;
        var key = picture.Entry.Key;
        return new GalleryItem(
            picture,
            "picture-" + info.Id,
            info.Title,
            status,
            $"{info.Title}, {status.TrimStart('✓', ' ')}. {info.AltText}",
            picture.IsInstalled ? ImageSource.FromStream(async token => await Host.Library.ThumbnailAsync(key, token) is { } jpeg ? new MemoryStream(jpeg.ToArray(), writable: false) : Stream.Null) : null,
            !picture.IsInstalled,
            side);
    }

    private void ShowChips(List<string> categories)
    {
        List<string?> all = [null, .. categories];
        if (!Chips.Children.Cast<Button>().Select(c => (string?)c.CommandParameter).SequenceEqual(all))
        {
            Chips.Clear();
            foreach (var category in all)
            {
                var chip = new Button { Text = category ?? S.AllPictures, CommandParameter = category, Margin = new Thickness(0, 0, 8, 8), FontSize = 15, MinimumHeightRequest = 48, Padding = new Thickness(16, 4), AutomationId = "chip-" + (category ?? "all") };
                chip.Clicked += (_, _) =>
                {
                    _category = category;
                    Refresh();
                };
                Chips.Add(chip);
            }
        }

        foreach (var chip in Chips.Children.Cast<Button>())
        {
            var chosen = (string?)chip.CommandParameter == _category;
            chip.SetDynamicResource(StyleProperty, chosen ? "Primary" : "Secondary");
            SemanticProperties.SetDescription(chip, chosen ? $"{chip.Text}, {S.PieceSelected}" : chip.Text);
        }
    }

    private void OnLibraryChanged(object? sender, EventArgs e) => Dispatcher.Dispatch(() =>
    {
        if (IsShown && Game is { IsClosed: false })
        {
            Refresh();
        }
    });

    private async void OnPicture(object? sender, EventArgs e)
    {
        if (sender is not Button { BindingContext: GalleryItem item })
        {
            return;
        }

        var game = Game;
        if ((item.Picture.IsInstalled || await FetchAsync(item.Picture.Entry)) && IsShown && game is { IsClosed: false })
        {
            await OpenAsync(new SetupPage(_mode, item.Picture.Entry));
        }
    }

    private async void OnNumbers(object? sender, EventArgs e) => await Navigation.PushAsync(new SetupPage(PuzzleMode.SlidingNumber, null), false);
}
