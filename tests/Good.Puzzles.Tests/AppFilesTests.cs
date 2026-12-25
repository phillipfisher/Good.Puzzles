using System.Text.RegularExpressions;
using System.Xml.Linq;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Good.Puzzles.Play;
using SkiaSharp;

namespace Good.Puzzles.Tests;

/// <summary>What the app is made of, checked in the sources because these tests do not run MAUI.</summary>
public sealed class AppFilesTests
{
    private static readonly string App = Path.Combine(TestData.Repository, "src", "Good.Puzzles.App");

    [Fact]
    public void Every_text_exists_and_is_used()
    {
        var texts = XDocument.Load(Path.Combine(App, "Resources", "Strings", "AppResources.resx")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
        var used = Sources().SelectMany(s => Regex.Matches(s, @"\b(?:S|AppResources)\.([A-Z]\w+)").Select(m => m.Groups[1].Value)).ToHashSet();
        used.ExceptWith(["Culture", "ResourceManager"]);
        used.UnionWith(Names<Difficulty>());
        used.UnionWith(Names<PuzzleMode>());
        used.UnionWith(Names<LibraryError>());

        Assert.Empty(used.Except(texts.Keys));
        Assert.Empty(texts.Keys.Except(used));
        Assert.All(texts.Values, t => Assert.False(string.IsNullOrWhiteSpace(t)));

        static IEnumerable<string> Names<T>()
            where T : struct, Enum => Enum.GetNames<T>().Select(n => typeof(T).Name + n);
    }

    [Fact]
    public void Texts_can_be_read_in_light_and_dark()
    {
        var colors = Regex.Matches(File.ReadAllText(Path.Combine(App, "App.xaml")), "x:Key=\"(\\w+)(Light|Dark)\">(#[0-9A-F]{6})<")
            .ToDictionary(m => (m.Groups[1].Value, m.Groups[2].Value), m => SKColor.Parse(m.Groups[3].Value));
        foreach (var theme in new[] { "Light", "Dark" })
        {
            foreach (var (front, back, least) in new[]
            {
                ("Ink", "Surface", 4.5), ("Ink", "Panel", 4.5), ("Muted", "Surface", 4.5), ("Muted", "Panel", 4.5), ("OnAccent", "Accent", 4.5),
                ("Success", "Panel", 4.5), ("Outline", "Surface", 3), ("Outline", "Panel", 3),
            })
            {
                var contrast = Contrast(colors[(front, theme)], colors[(back, theme)]);
                Assert.True(contrast >= least, $"{front} on {back}, {theme}: {contrast:0.00}");
            }
        }
    }

    [Theory]
    [InlineData(false, Mat.Default)]
    [InlineData(true, Mat.Default)]
    [InlineData(false, Mat.HighContrast)]
    [InlineData(true, Mat.HighContrast)]
    public void The_table_can_be_read_too(bool dark, Mat mat)
    {
        var colors = TableColors.Of(dark, mat);
        Assert.True(Contrast(colors.TileText, colors.Tile) >= 4.5);
        Assert.True(Contrast(colors.Line, colors.Mat) >= 3);
        Assert.True(Contrast(colors.Accent, colors.Mat) >= 3);
        Assert.True(Contrast(colors.OnAccent, colors.Accent) >= 4.5);
    }

    [Fact]
    public void Every_frame_and_sound_is_there()
    {
        var raw = Path.Combine(App, "Resources", "Raw");
        Assert.Equal(Rewards.All.Order(), Directory.GetFiles(Path.Combine(raw, "frames")).Select(f => Path.GetFileNameWithoutExtension(f)!).Order());
        foreach (var id in Rewards.All)
        {
            using var frame = SKBitmap.Decode(Path.Combine(raw, "frames", id + ".png"));
            Assert.Equal((512, 512), (frame.Width, frame.Height));
            Assert.Equal(0, frame.GetPixel(256, 256).Alpha);
            Assert.Equal(0, frame.GetPixel(0, 0).Alpha);
        }

        foreach (var sound in new[] { "slide", "snap", "shake", "complete" })
        {
            Assert.True(new FileInfo(Path.Combine(raw, "sounds", sound + ".wav")).Length is > 1000 and < 200000);
        }
    }

    [Fact]
    public void The_icon_is_the_approved_one()
    {
        foreach (var layer in new[] { "appicon.svg", "appiconfg.svg" })
        {
            Assert.Equal(File.ReadAllText(Path.Combine(TestData.Repository, "assets", "brand", layer)), File.ReadAllText(Path.Combine(App, "Resources", "AppIcon", layer)));
        }
    }

    [Fact]
    public void Everything_that_destroys_progress_asks_Good_Family_first()
    {
        // The guard itself belongs to Good.Family. Here it matters that nothing goes around it.
        var pages = Sources().ToList();
        var calls = new Regex(@"\b(ClearRecords|Reset)\(\)\)");
        foreach (var source in pages.Where(s => calls.IsMatch(s)))
        {
            Assert.Equal(calls.Count(source), Regex.Count(source, @"await MayDestroyAsync\("));
        }

        Assert.Equal(2, pages.Sum(calls.Count));
        Assert.Single(pages, s => s.Contains("FamilyDeleteGuard>().AllowAsync(this, action)", StringComparison.Ordinal));
        Assert.Single(pages, s => s.Contains("await MayDestroyAsync(Text.Format(S.GuardStartOver", StringComparison.Ordinal));
    }

    [Fact]
    public void Choices_use_the_games_own_control()
    {
        // The system's own box ignores the colors of the game.
        Assert.All(Sources(), s => Assert.DoesNotContain("<Picker", s, StringComparison.Ordinal));
    }

    [Fact]
    public void Buttons_with_icons_are_described_only_inside()
    {
        // iOS hides the real button when the container around it has a description or hint.
        var buttons = Sources().SelectMany(s => Regex.Matches(s, "<c:IconButton[^>]*>").Select(m => m.Value)).ToList();
        Assert.NotEmpty(buttons);
        Assert.All(buttons, b => Assert.DoesNotContain("SemanticProperties", b, StringComparison.Ordinal));
        foreach (var name in buttons.Select(b => Regex.Match(b, "x:Name=\"(\\w+)\"").Groups[1].Value).Where(n => n.Length > 0))
        {
            Assert.All(Sources(), s => Assert.DoesNotMatch($@"SemanticProperties\.Set\w+\({name}\b", s));
        }
    }

    private static IEnumerable<string> Sources() =>
        from file in Directory.EnumerateFiles(App, "*", SearchOption.AllDirectories)
        let parts = Path.GetRelativePath(App, file).Split(Path.DirectorySeparatorChar)
        where parts[0] is not ("bin" or "obj") && Path.GetExtension(file) is (".cs" or ".xaml")
        select File.ReadAllText(file);

    private static double Contrast(SKColor a, SKColor b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);

        static double Luminance(SKColor c) => (0.2126 * Linear(c.Red)) + (0.7152 * Linear(c.Green)) + (0.0722 * Linear(c.Blue));
        static double Linear(byte v) => v <= 10 ? v / 255.0 / 12.92 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
    }
}
