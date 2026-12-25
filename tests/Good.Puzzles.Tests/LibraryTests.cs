using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Good.Puzzles.Content;
using Good.Puzzles.Core;
using Microsoft.Extensions.Time.Testing;
using SkiaSharp;

namespace Good.Puzzles.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new(TestData.Start);
    private readonly Server _server = new();
    private readonly HttpClient _http;
    private Connection _connection = Connection.Free;
    private ProtectedPictures? _protected = new(new HashSet<ContentKey>(), new HashSet<ContentKey>());

    public LibraryTests() => _http = new HttpClient(_server);

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task All_bundled_pictures_open_without_a_connection()
    {
        _connection = Connection.None;
        using var library = await OpenAsync();
        Assert.Equal(["coral-reef", "happy-duck", "kitten-wagon", "sunflower-farm", "autumn-village", "country-railway"], library.Pictures.Select(p => p.Entry.Info.Id));
        foreach (var picture in library.Pictures)
        {
            Assert.True(picture.IsInstalled);
            var package = PuzzlePackage.Read(await File.ReadAllBytesAsync(Path.Combine(TestData.Bundled, picture.Entry.PackagePath)), picture.Entry.Key, decode: true);
            Assert.Equal(picture.Entry.Info, package.Info);
            Assert.NotNull(await library.ThumbnailAsync(picture.Entry.Key));
        }

        await library.CheckIfDueAsync();
        Assert.Equal(6, library.Pictures.Count);
        Assert.Equal((0, 0L), (library.DownloadedCount, library.DownloadedBytes));
        Assert.Equal(LibraryError.Offline, (await Assert.ThrowsAsync<LibraryException>(() => library.CheckNowAsync())).Error);
    }

    [Fact]
    public async Task A_new_picture_is_listed_downloaded_and_kept()
    {
        var kite = Package("red-kite", "1.0.0");
        _server.Publish(2, kite);
        using (var library = await OpenAsync())
        {
            await library.CheckIfDueAsync();
            var listed = library.Pictures.Single(p => p.Entry.Info.Id == "red-kite");
            Assert.False(listed.IsInstalled);
            Assert.Null(await library.ThumbnailAsync(listed.Entry.Key));
            await library.DownloadAsync(listed.Entry);
            Assert.True(library.IsInstalled(listed.Entry.Key));
            Assert.Equal(kite.Bytes.Length, library.DownloadedBytes);

            var requests = _server.Requests;
            _time.Advance(TimeSpan.FromHours(23));
            await library.CheckIfDueAsync();
            Assert.Equal(requests, _server.Requests);
            _time.Advance(TimeSpan.FromHours(2));

            // Withdrawn pictures stay playable where they were downloaded.
            _server.Publish(3);
            await library.CheckIfDueAsync();
            Assert.True(library.Pictures.Single(p => p.Entry.Info.Id == "red-kite").IsInstalled);
        }

        _connection = Connection.None;
        using var again = await OpenAsync();
        var kept = again.Pictures.Single(p => p.Entry.Info.Id == "red-kite");
        Assert.Equal("Red-kite", kept.Entry.Info.Title);
        Assert.Equal(kite.Entry.Key, (await again.OpenAsync(kept.Entry.Key)).Key);
    }

    [Fact]
    public async Task A_new_version_is_offered_and_the_old_one_still_opens()
    {
        var (first, second) = (Package("red-kite", "1.0.0"), Package("red-kite", "1.10.0"));
        _server.Publish(2, first);
        using var library = await OpenAsync();
        await library.CheckNowAsync();
        await library.DownloadAsync(first.Entry);
        _server.Publish(3, second);
        await library.CheckNowAsync();
        var picture = library.Pictures.Single(p => p.Entry.Info.Id == "red-kite");
        Assert.Equal(("1.0.0", "1.10.0"), (picture.Entry.Info.Version, picture.Update?.Info.Version));
        await library.DownloadAsync(picture.Update!);
        picture = library.Pictures.Single(p => p.Entry.Info.Id == "red-kite");
        Assert.Equal("1.10.0", picture.Entry.Info.Version);
        Assert.Null(picture.Update);
        Assert.Equal(first.Entry.Key, (await library.OpenAsync(first.Entry.Key)).Key);
    }

    [Fact]
    public async Task Bad_answers_change_nothing()
    {
        var kite = Package("red-kite", "1.0.0");
        _server.Publish(2, kite);
        using var library = await OpenAsync();
        await library.CheckNowAsync();

        foreach (var (answer, error) in new (byte[], LibraryError)[]
        {
            ("{}"u8.ToArray(), LibraryError.Invalid),
            ("{\"schemaVersion\":2}"u8.ToArray(), LibraryError.NewerVersion),
            (new byte[Catalog.MaxBytes + 1], LibraryError.Invalid),
            (CatalogJson(9, [kite.Entry with { Sha256 = new string('0', 64) }]), LibraryError.Invalid),
            (Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(CatalogJson(9, [kite.Entry])).Replace("packages/red-kite/1.0.0", "packages/../../x", StringComparison.Ordinal)), LibraryError.Invalid),
        })
        {
            _server.Files["catalog.json"] = answer;
            Assert.Equal(error, (await Assert.ThrowsAsync<LibraryException>(() => library.CheckNowAsync())).Error);
            Assert.Equal(7, library.Pictures.Count);
        }

        _server.Files[kite.Entry.PackagePath] = [.. kite.Bytes[..^1], 9];
        Assert.Equal(LibraryError.Invalid, (await Assert.ThrowsAsync<LibraryException>(() => library.DownloadAsync(kite.Entry))).Error);
        _server.Files[kite.Entry.PackagePath] = [.. kite.Bytes, 9];
        Assert.Equal(LibraryError.Invalid, (await Assert.ThrowsAsync<LibraryException>(() => library.DownloadAsync(kite.Entry))).Error);
        _server.Files.Remove(kite.Entry.PackagePath);
        Assert.Equal(LibraryError.Offline, (await Assert.ThrowsAsync<LibraryException>(() => library.DownloadAsync(kite.Entry))).Error);
        _server.Redirect = new Uri("https://example.com/x");
        Assert.Equal(LibraryError.Offline, (await Assert.ThrowsAsync<LibraryException>(() => library.CheckNowAsync())).Error);
        Assert.Equal(0, library.DownloadedCount);
        Assert.False(Directory.Exists(_folder.File("packages")));
    }

    [Fact]
    public async Task A_server_that_never_answers_is_given_up()
    {
        using var library = await OpenAsync();
        _server.Hang = true;
        var check = library.CheckNowAsync();
        while (!check.IsCompleted)
        {
            _time.Advance(TimeSpan.FromSeconds(61));
            await Task.Delay(5);
        }

        Assert.Equal(LibraryError.Offline, (await Assert.ThrowsAsync<LibraryException>(() => check)).Error);
    }

    [Fact]
    public async Task Mobile_connections_are_only_used_when_allowed()
    {
        _connection = Connection.Cellular;
        _server.Publish(2);
        using var library = await OpenAsync();
        Assert.Equal(LibraryError.CellularOff, (await Assert.ThrowsAsync<LibraryException>(() => library.CheckNowAsync())).Error);
        Assert.Equal(0, _server.Requests);
        await library.SetAsync(s => s with { AllowCellular = true });
        await library.CheckNowAsync();
        using var again = await OpenAsync();
        Assert.True(again.Settings.AllowCellular);
        Assert.Equal(_time.GetUtcNow(), again.Settings.LastCheck);
    }

    [Fact]
    public async Task Only_pictures_that_no_player_needs_make_room()
    {
        // Noise does not compress, so a few of these reach the smallest limit.
        var packages = Enumerable.Range(0, 14).Select(i => Package($"noise-{(char)('a' + i)}", "1.0.0", padding: 5_000_000)).ToList();
        _server.Publish(2, [.. packages]);
        using var library = await OpenAsync();
        await library.SetAsync(s => s with { LimitMiB = 64 });
        await library.CheckNowAsync();
        var fits = (int)(64L * 1024 * 1024 / packages[0].Bytes.Length);
        foreach (var package in packages.Take(fits))
        {
            await library.DownloadAsync(package.Entry);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        _protected = new ProtectedPictures(new HashSet<ContentKey> { packages[0].Entry.Key }, new HashSet<ContentKey> { packages[1].Entry.Key });
        await library.OpenAsync(packages[1].Entry.Key);
        await library.DownloadAsync(packages[fits].Entry);
        Assert.True(library.IsInstalled(packages[0].Entry.Key));
        Assert.True(library.IsInstalled(packages[1].Entry.Key));
        Assert.False(library.IsInstalled(packages[2].Entry.Key));
        Assert.True(library.DownloadedBytes <= 64 * 1024 * 1024);

        // When a save cannot be read, nobody knows what it needs.
        _protected = null;
        Assert.Equal(LibraryError.LimitReached, (await Assert.ThrowsAsync<LibraryException>(() => library.DownloadAsync(packages[2].Entry))).Error);
        await library.ClearUnusedAsync();
        Assert.Equal(fits, library.DownloadedCount);

        // A solved picture that left the catalog could never be downloaded again.
        _protected = new ProtectedPictures(new HashSet<ContentKey>(), new HashSet<ContentKey> { packages[1].Entry.Key });
        _server.Publish(3);
        await library.CheckNowAsync();
        Assert.Equal(fits - 1, await library.CountUnusedAsync());
        await library.ClearUnusedAsync();
        Assert.Equal(1, library.DownloadedCount);
        Assert.True(library.IsInstalled(packages[1].Entry.Key));
        Assert.Equal(7, library.Pictures.Count);
    }

    [Fact]
    public async Task A_damaged_download_is_removed_and_reported()
    {
        var kite = Package("red-kite", "1.0.0");
        _server.Publish(2, kite);
        using var library = await OpenAsync();
        await library.CheckNowAsync();
        await library.DownloadAsync(kite.Entry);
        var file = Assert.Single(Directory.GetFiles(_folder.File("packages"), "*", SearchOption.AllDirectories));
        await File.WriteAllTextAsync(file, "damaged");
        Assert.Equal(LibraryError.Invalid, (await Assert.ThrowsAsync<LibraryException>(() => library.OpenAsync(kite.Entry.Key))).Error);
        Assert.False(library.IsInstalled(kite.Entry.Key));
        await library.DownloadAsync(kite.Entry);
        await library.OpenAsync(kite.Entry.Key);
    }

    [Fact]
    public void Unusual_archives_are_refused()
    {
        var manifest = "{}"u8.ToArray();
        AssertRefused([("manifest.json", manifest), ("image.jpg", [1])]);
        AssertRefused([("manifest.json", manifest), ("image.jpg", [1]), ("thumbnail.jpg", [1]), ("extra", [1])]);
        AssertRefused([("manifest.json", manifest), ("image.jpg", [1]), ("image.jpg", [1])]);
        AssertRefused([("manifest.json", manifest), ("image.jpg", [1]), ("Thumbnail.jpg", [1])]);
        AssertRefused([("manifest.json", manifest), ("image.jpg", [1]), ("../thumbnail.jpg", [1])]);
        AssertRefused([("manifest.json", new byte[17 * 1024]), ("image.jpg", [1]), ("thumbnail.jpg", [1])]);
        AssertRefused([("manifest.json", manifest), ("image.jpg", new byte[20 * 1024 * 1024]), ("thumbnail.jpg", [1])]);
        AssertRefused([("manifest.json", manifest), ("image.jpg", [1]), ("thumbnail.jpg", new byte[600 * 1024])]);
        Assert.Equal(3, PackageArchive.Read(Zip([("manifest.json", manifest), ("image.jpg", [1]), ("thumbnail.jpg", [1])])).Count);

        static void AssertRefused((string, byte[])[] files) => Assert.ThrowsAny<InvalidDataFormatException>(() => PackageArchive.Read(Zip(files)));
    }

    [Fact]
    public void Any_changed_byte_is_noticed()
    {
        var kite = Package("red-kite", "1.0.0");
        var random = new SplitMix64(4);
        for (var i = 0; i < 300; i++)
        {
            var bytes = kite.Bytes.ToArray();
            bytes[random.Below(bytes.Length)] ^= (byte)(1 + random.Below(255));
            Assert.ThrowsAny<InvalidDataFormatException>(() => PuzzlePackage.Read(bytes, kite.Entry.Key, decode: false));
            try
            {
                // The archive reader alone must also survive every change.
                PackageArchive.Read(bytes);
            }
            catch (InvalidDataFormatException)
            {
            }
        }
    }

    [Theory]
    [InlineData("size")]
    [InlineData("cut")]
    [InlineData("png")]
    [InlineData("title")]
    public void Wrong_pictures_are_refused(string fault)
    {
        var kite = Package("red-kite", "1.0.0", fault: fault);
        Assert.ThrowsAny<InvalidDataFormatException>(() => PuzzlePackage.Read(kite.Bytes, kite.Entry.Key, decode: true));
    }

    private async Task<PuzzleLibrary> OpenAsync()
    {
        var library = new PuzzleLibrary(new LibraryDevice(_folder.Path, p => Task.FromResult<Stream>(File.OpenRead(Path.Combine(TestData.Bundled, p))), () => _connection, _http, () => _protected, _time));
        await library.InitializeAsync();
        return library;
    }

    private static (CatalogEntry Entry, byte[] Bytes) Package(string id, string version, string? fault = null, int padding = 0)
    {
        var image = Picture(fault == "size" ? 600 : 512, fault == "png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg);
        var thumbnail = Picture(256, SKEncodedImageFormat.Jpeg);
        if (fault == "cut")
        {
            image = image[..(image.Length / 2)];
        }

        if (padding > 0)
        {
            // Bytes after the end of the picture are ignored by every decoder.
            var noise = new byte[padding];
            new Random(id[^1]).NextBytes(noise);
            image = [.. image, .. noise];
        }

        var info = new PictureInfo(id, version, char.ToUpperInvariant(id[0]) + id[1..], "A test picture.", "Tests", 512, 512);
        var manifest = Describe(info);
        manifest["schemaVersion"] = 1;
        manifest["imageSha256"] = PuzzlePackage.HashOf(image);
        manifest["thumbnailSha256"] = PuzzlePackage.HashOf(thumbnail);
        manifest["source"] = new JsonObject { ["kind"] = "original-authored", ["created"] = "2026-12-24", ["description"] = "Test" };
        if (fault == "title")
        {
            manifest["title"] = "";
        }

        var bytes = Zip([("image.jpg", image), ("manifest.json", Encoding.UTF8.GetBytes(manifest.ToJsonString())), ("thumbnail.jpg", thumbnail)]);
        return (new CatalogEntry(info, $"packages/{id}/{version}.goodpuzzle", bytes.Length, PuzzlePackage.HashOf(bytes)), bytes);
    }

    private static byte[] Picture(int size, SKEncodedImageFormat format)
    {
        using var surface = SKSurface.Create(new SKImageInfo(size, size));
        surface.Canvas.Clear(SKColors.SkyBlue);
        using var paint = new SKPaint { Color = SKColors.Red };
        surface.Canvas.DrawCircle(size / 2f, size / 2f, size / 4f, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private static JsonObject Describe(PictureInfo info) => new()
    {
        ["id"] = info.Id,
        ["version"] = info.Version,
        ["title"] = info.Title,
        ["altText"] = info.AltText,
        ["category"] = info.Category,
        ["tags"] = new JsonArray("test"),
        ["modes"] = new JsonArray("sliding-picture", "jigsaw"),
        ["width"] = info.Width,
        ["height"] = info.Height,
    };

    private static byte[] CatalogJson(int revision, IEnumerable<CatalogEntry> entries)
    {
        var list = new JsonArray();
        foreach (var entry in entries.OrderBy(e => e.Info.Id, StringComparer.Ordinal))
        {
            var item = Describe(entry.Info);
            item["packagePath"] = entry.PackagePath;
            item["bytes"] = entry.Bytes;
            item["sha256"] = entry.Sha256;
            list.Add(item);
        }

        return Encoding.UTF8.GetBytes(new JsonObject { ["schemaVersion"] = 1, ["revision"] = revision, ["entries"] = list }.ToJsonString());
    }

    private static byte[] Zip((string Name, byte[] Data)[] files)
    {
        // Written by hand, because the framework marks its archives in ways the strict format does not allow.
        var archive = new MemoryStream();
        var directory = new MemoryStream();
        using var writer = new BinaryWriter(archive);
        using var central = new BinaryWriter(directory);
        foreach (var (name, data) in files)
        {
            var offset = (uint)archive.Position;
            var crc = Crc(data);
            var packed = Deflate(data);
            void Common(BinaryWriter w)
            {
                w.Write((ushort)20);
                w.Write((ushort)0);
                w.Write((ushort)8);
                w.Write(0x00210000u);
                w.Write(crc);
                w.Write((uint)packed.Length);
                w.Write((uint)data.Length);
                w.Write((ushort)name.Length);
                w.Write((ushort)0);
            }

            writer.Write(0x04034b50u);
            Common(writer);
            writer.Write(Encoding.ASCII.GetBytes(name));
            writer.Write(packed);
            central.Write(0x02014b50u);
            central.Write((ushort)20);
            Common(central);
            central.Write((ushort)0);
            central.Write((ushort)0);
            central.Write((ushort)0);
            central.Write(0u);
            central.Write(offset);
            central.Write(Encoding.ASCII.GetBytes(name));
        }

        var start = (uint)archive.Position;
        writer.Write(directory.ToArray());
        writer.Write(0x06054b50u);
        writer.Write(0u);
        writer.Write((ushort)files.Length);
        writer.Write((ushort)files.Length);
        writer.Write((uint)directory.Length);
        writer.Write(start);
        writer.Write((ushort)0);
        return archive.ToArray();
    }

    private static byte[] Deflate(byte[] data)
    {
        var packed = new MemoryStream();
        using (var stream = new DeflateStream(packed, CompressionLevel.Fastest))
        {
            stream.Write(data);
        }

        return packed.ToArray();
    }

    private static uint Crc(byte[] data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
        }

        return ~crc;
    }

    private sealed class Server : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public Uri? Redirect { get; set; }

        public bool Hang { get; set; }

        public int Requests { get; private set; }

        public void Publish(int revision, params (CatalogEntry Entry, byte[] Bytes)[] packages)
        {
            var bundled = Catalog.Parse(File.ReadAllBytes(Path.Combine(TestData.Bundled, "catalog.json"))).Entries;
            Files["catalog.json"] = CatalogJson(revision, bundled.Concat(packages.Select(p => p.Entry)));
            foreach (var (entry, bytes) in packages)
            {
                Files[entry.PackagePath] = bytes;
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (Hang)
            {
                await Task.Delay(-1, cancellationToken);
            }

            var path = request.RequestUri!.AbsoluteUri;
            Assert.StartsWith(PuzzleLibrary.Source, path, StringComparison.Ordinal);
            if (Redirect is not null)
            {
                return new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = Redirect }, RequestMessage = request };
            }

            return Files.TryGetValue(path[PuzzleLibrary.Source.Length..], out var file)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file), RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
        }
    }
}
