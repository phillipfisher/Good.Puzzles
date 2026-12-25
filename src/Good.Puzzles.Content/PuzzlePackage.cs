using System.Security.Cryptography;
using System.Text.Json;
using Good.Puzzles.Core;
using SkiaSharp;

namespace Good.Puzzles.Content;

/// <summary>What the catalog and the package itself say about a picture. Both must agree.</summary>
public sealed record PictureInfo(string Id, string Version, string Title, string AltText, string Category, int Width, int Height)
{
    internal static readonly string[] SharedNames = ["id", "version", "title", "altText", "category", "tags", "modes", "width", "height"];

    internal static PictureInfo Read(JsonElement element)
    {
        var id = element.Id("id");
        StrictJson.Check(id.Length >= 2, "An ID is too short.");
        var modes = element.List("modes", 2, 2, m => m.Text(20));
        StrictJson.Check(modes is ["sliding-picture", "jigsaw"], "The modes are not supported.");
        element.List("tags", 0, 64, t => t.Text(100));
        var info = new PictureInfo(id, element.VersionText("version"), element.Text("title", 200), element.Text("altText", 1000), element.Text("category", 100), element.Int("width", 512, 2048), element.Int("height", 512, 2048));
        StrictJson.Check(info.Width == info.Height, "The picture is not square.");
        return info;
    }
}

/// <summary>A picture of the catalog, which may not be on this device yet.</summary>
public sealed record CatalogEntry(PictureInfo Info, string PackagePath, int Bytes, string Sha256)
{
    public ContentKey Key => new(Info.Id, Info.Version, Sha256);
}

/// <summary>The list of all published pictures, one version of each.</summary>
public sealed record Catalog(int Revision, IReadOnlyList<CatalogEntry> Entries)
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxEntries = 2000;

    public static Catalog Parse(ReadOnlyMemory<byte> utf8) => StrictJson.Read(
        utf8,
        root =>
        {
            root.Version(1);
            root.Object("schemaVersion", "revision", "entries");
            var entries = root.List("entries", 0, MaxEntries, e =>
            {
                e.Object([.. PictureInfo.SharedNames, "packagePath", "bytes", "sha256"]);
                var info = PictureInfo.Read(e);
                var path = e.Text("packagePath", 200);
                StrictJson.Check(path == $"packages/{info.Id}/{info.Version}.goodpuzzle", "A package path is not valid.");
                return new CatalogEntry(info, path, e.Int("bytes", 1, PackageArchive.MaxArchiveBytes), e.Hash("sha256"));
            });
            for (var i = 1; i < entries.Count; i++)
            {
                StrictJson.Check(string.CompareOrdinal(entries[i - 1].Info.Id, entries[i].Info.Id) < 0, "The entries are repeated or not sorted.");
            }

            return new Catalog(root.Int("revision", 1), entries);
        },
        MaxBytes);
}

/// <summary>One completely checked .goodpuzzle file.</summary>
public sealed record PuzzlePackage(PictureInfo Info, string Sha256, ReadOnlyMemory<byte> Image, ReadOnlyMemory<byte> Thumbnail)
{
    public const int ThumbnailSize = 256;

    public ContentKey Key => new(Info.Id, Info.Version, Sha256);

    /// <summary>Reads a package or throws <see cref="InvalidDataFormatException"/>.</summary>
    /// <param name="bytes">The whole file.</param>
    /// <param name="expected">The version that must be inside.</param>
    /// <param name="decode">Also decodes both pictures completely. Needed once, before a package is installed.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static PuzzlePackage Read(ReadOnlyMemory<byte> bytes, ContentKey expected, bool decode, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expected);
        StrictJson.Check(bytes.Length <= PackageArchive.MaxArchiveBytes && HashOf(bytes.Span) == expected.Sha256, "The package is not the expected one.");
        var files = PackageArchive.Read(bytes, cancellationToken);
        var (image, thumbnail) = (files[PackageArchive.Image], files[PackageArchive.Thumbnail]);
        var info = StrictJson.Read(files[PackageArchive.Manifest], root =>
        {
            root.Version(1);
            root.Object([.. PictureInfo.SharedNames, "schemaVersion", "imageSha256", "thumbnailSha256", "source"]);
            var source = root.GetProperty("source").Object("kind", "created", "description");
            StrictJson.Check(source.Text("kind", 100) is "original-generated" or "original-authored" or "public-domain", "The source is not supported.");
            StrictJson.Check(root.Hash("imageSha256") == HashOf(image) && root.Hash("thumbnailSha256") == HashOf(thumbnail), "A picture is damaged.");
            return PictureInfo.Read(root);
        });
        StrictJson.Check(info.Id == expected.Id && info.Version == expected.Version, "The package contains another picture.");
        if (decode)
        {
            CheckPicture(image, info.Width);
            cancellationToken.ThrowIfCancellationRequested();
            CheckPicture(thumbnail, ThumbnailSize);
        }

        return new PuzzlePackage(info, expected.Sha256, image, thumbnail);
    }

    public static string HashOf(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void CheckPicture(byte[] jpeg, int size)
    {
        using var data = SKData.CreateCopy(jpeg);
        using var codec = SKCodec.Create(data);
        StrictJson.Check(codec is not null && codec.EncodedFormat == SKEncodedImageFormat.Jpeg, "The picture is not a JPEG.");
        // The size is known from the header, before any memory for pixels is taken.
        StrictJson.Check(codec!.Info.Width == size && codec.Info.Height == size && codec.EncodedOrigin == SKEncodedOrigin.TopLeft && codec.Info.ColorType != SKColorType.Gray8, "The picture has the wrong size or type.");
        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Opaque));
        StrictJson.Check(codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success, "The picture is not complete.");
    }
}
