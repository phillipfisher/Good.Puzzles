using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Good.Puzzles.Core;

namespace Good.Puzzles.Content;

public enum Connection
{
    None,
    Cellular,
    Free,
}

public enum LibraryError
{
    /// <summary>There is no connection, or the server did not answer properly.</summary>
    Offline,

    /// <summary>Only a mobile connection is available and downloads over it are switched off.</summary>
    CellularOff,

    /// <summary>What was downloaded is not what the catalog promised. Nothing was installed.</summary>
    Invalid,

    /// <summary>The catalog or picture needs a newer version of the app.</summary>
    NewerVersion,

    /// <summary>The space for downloaded pictures is used up by pictures that are still needed.</summary>
    LimitReached,

    /// <summary>The device could not store the picture.</summary>
    StorageFailed,

    /// <summary>The picture is not on this device and no longer in the catalog.</summary>
    Missing,
}

public sealed class LibraryException(LibraryError error, Exception? inner = null) : Exception($"The picture library reported {error}.", inner)
{
    public LibraryError Error { get; } = error;
}

/// <summary>A picture in the gallery.</summary>
/// <param name="Entry">The version to play.</param>
/// <param name="IsInstalled">Whether it can be played without a connection.</param>
/// <param name="Update">A newer version that can be downloaded, or null.</param>
public sealed record GalleryPicture(CatalogEntry Entry, bool IsInstalled, CatalogEntry? Update);

/// <summary>What the library needs from the device.</summary>
/// <param name="Folder">A folder owned by the app, outside of any player's saves.</param>
/// <param name="OpenBundled">Opens a file of the pictures inside the app, by its path in the content repository.</param>
/// <param name="Connect">The current kind of connection.</param>
/// <param name="Http">Must not follow redirects.</param>
/// <param name="ReadProtected">
/// Pictures that saves still need: those of unfinished puzzles, and those that were solved. Null when that is not known, and
/// then nothing is removed.
/// </param>
public sealed record LibraryDevice(string Folder, Func<string, Task<Stream>> OpenBundled, Func<Connection> Connect, HttpClient Http, Func<ProtectedPictures?> ReadProtected, TimeProvider Time);

public sealed record ProtectedPictures(IReadOnlySet<ContentKey> Unfinished, IReadOnlySet<ContentKey> Solved);

/// <summary>
/// All pictures: those inside the app and downloaded ones, shared by all players. Downloads come only from the official
/// repository and are checked completely before they are used. Failures leave everything that was there before.
/// </summary>
public sealed class PuzzleLibrary : IDisposable
{
    public const string Source = "https://raw.githubusercontent.com/phillipfisher/Good.Puzzles.Content/main/";
    private const string CatalogFile = "catalog.json";
    private const string Extension = ".goodpuzzle";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(24);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private readonly LibraryDevice _device;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<ContentKey, ReadOnlyMemory<byte>> _thumbnails = [];
    private readonly ConcurrentDictionary<ContentKey, CatalogEntry> _installed = [];
    private readonly HashSet<ContentKey> _bundled = [];
    private Catalog _catalog = new(1, []);
    private bool _ready;

    public PuzzleLibrary(LibraryDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
    }

    /// <summary>Raised on any thread when pictures or settings changed.</summary>
    public event EventHandler? Changed;

    public LibrarySettings Settings { get; private set; } = new();

    /// <summary>One entry for each picture, sorted by category and title.</summary>
    public IReadOnlyList<GalleryPicture> Pictures { get; private set; } = [];

    /// <summary>The size of all downloaded pictures.</summary>
    public long DownloadedBytes => _installed.Values.Where(e => !_bundled.Contains(e.Key)).Sum(e => (long)e.Bytes);

    public int DownloadedCount => _installed.Count - _bundled.Count;

    public int BundledCount => _bundled.Count;

    private string Packages => Path.Combine(_device.Folder, "packages");

    /// <summary>Reads what is on the device. Works without a connection and never fails because of a damaged cache.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_ready)
            {
                return;
            }

            var own = await ReadBundledCatalogAsync().ConfigureAwait(false);
            foreach (var entry in own.Entries)
            {
                _bundled.Add(entry.Key);
                _installed[entry.Key] = entry;
            }

            _catalog = own;
            Settings = TryRead(Path.Combine(_device.Folder, "settings.json"), 4096, LibrarySettings.Parse) ?? new LibrarySettings();
            if (TryRead(Path.Combine(_device.Folder, CatalogFile), Catalog.MaxBytes, Catalog.Parse) is { } cached && cached.Revision >= own.Revision)
            {
                _catalog = cached;
            }

            FindInstalled();
            Refresh();
            _ready = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool IsInstalled(ContentKey key) => _installed.ContainsKey(key);

    /// <summary>Opens exactly this version. Its checksum is compared every time.</summary>
    public async Task<PuzzlePackage> OpenAsync(ContentKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (!_installed.TryGetValue(key, out var entry))
        {
            throw new LibraryException(LibraryError.Missing);
        }

        try
        {
            byte[] bytes;
            if (_bundled.Contains(key))
            {
                bytes = await ReadBundledAsync(entry.PackagePath, PackageArchive.MaxArchiveBytes).ConfigureAwait(false);
            }
            else
            {
                var path = FileOf(key);
                bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
                Touch(path);
            }

            return await Task.Run(() => PuzzlePackage.Read(bytes, key, decode: false, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataFormatException or IOException or UnauthorizedAccessException)
        {
            if (!_bundled.Contains(key))
            {
                // A damaged download is useless. Without it the picture can be downloaded again.
                await RemoveAsync([key]).ConfigureAwait(false);
            }

            throw new LibraryException(ex is InvalidDataFormatException ? LibraryError.Invalid : LibraryError.Missing, ex);
        }
    }

    /// <summary>The small picture of an installed package, or null.</summary>
    public async Task<ReadOnlyMemory<byte>?> ThumbnailAsync(ContentKey key, CancellationToken cancellationToken = default)
    {
        lock (_thumbnails)
        {
            if (_thumbnails.TryGetValue(key, out var known))
            {
                return known;
            }
        }

        try
        {
            var thumbnail = (await OpenAsync(key, cancellationToken).ConfigureAwait(false)).Thumbnail.ToArray();
            lock (_thumbnails)
            {
                // At most 512 KiB each; the gallery shows a few at a time.
                if (_thumbnails.Count >= 64)
                {
                    _thumbnails.Clear();
                }

                _thumbnails[key] = thumbnail;
            }

            return thumbnail;
        }
        catch (LibraryException)
        {
            return null;
        }
    }

    /// <summary>Reads the catalog again when the last time is more than a day ago. Never disturbs: problems wait until next time.</summary>
    public async Task CheckIfDueAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        var now = _device.Time.GetUtcNow();
        if (Settings.LastCheck is { } last && last <= now && now - last < CheckEvery)
        {
            return;
        }

        try
        {
            await CheckNowAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (LibraryException)
        {
            // The last good catalog stays.
        }
    }

    /// <summary>Reads the official catalog, or throws and keeps the last good one.</summary>
    public async Task CheckNowAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bytes = await FetchAsync(CatalogFile, Catalog.MaxBytes, null, cancellationToken).ConfigureAwait(false);
            var catalog = Parse(() => Catalog.Parse(bytes));
            // A published version never changes, so the same version with other bytes is a mistake or worse.
            var known = _catalog.Entries.Concat(_installed.Values).ToLookup(e => (e.Info.Id, e.Info.Version), e => e.Sha256);
            if (catalog.Entries.Any(e => known[(e.Info.Id, e.Info.Version)].Any(h => h != e.Sha256)))
            {
                throw new LibraryException(LibraryError.Invalid);
            }

            // An older revision is a stale answer of a server on the way.
            if (catalog.Revision >= _catalog.Revision)
            {
                Store(Path.Combine(_device.Folder, CatalogFile), bytes);
                _catalog = catalog;
            }

            var settings = Settings with { LastCheck = _device.Time.GetUtcNow() };
            Store(Path.Combine(_device.Folder, "settings.json"), settings.Write());
            Settings = settings;
            Refresh();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Downloads, checks and installs one picture. Old pictures make room when the limit is reached.</summary>
    public async Task DownloadAsync(CatalogEntry entry, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_installed.ContainsKey(entry.Key))
            {
                return;
            }

            var remove = FindRoom(entry.Bytes);
            var bytes = await FetchAsync(entry.PackagePath, entry.Bytes, progress, cancellationToken).ConfigureAwait(false);
            var package = await Task.Run(() => Parse(() => PuzzlePackage.Read(bytes, entry.Key, decode: true, cancellationToken)), cancellationToken).ConfigureAwait(false);
            if (package.Info != entry.Info || bytes.Length != entry.Bytes)
            {
                throw new LibraryException(LibraryError.Invalid);
            }

            foreach (var old in remove)
            {
                Remove(old);
            }

            Store(FileOf(entry.Key), bytes);
            Touch(FileOf(entry.Key));
            _installed[entry.Key] = entry;
            Refresh();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Changes the settings. A smaller limit only removes pictures that nothing needs.</summary>
    public async Task SetAsync(Func<LibrarySettings, LibrarySettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = change(Settings);
            Store(Path.Combine(_device.Folder, "settings.json"), settings.Write());
            Settings = settings;
            var over = DownloadedBytes - Limit;
            foreach (var key in Unused())
            {
                if (over <= 0)
                {
                    break;
                }

                over -= _installed[key].Bytes;
                Remove(key);
            }

            Refresh();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>How many downloaded pictures can go without affecting any player.</summary>
    public Task<int> CountUnusedAsync() => Task.Run(() => Unused().Count);

    /// <summary>Removes all downloaded pictures that no save needs. Progress is never affected.</summary>
    public async Task ClearUnusedAsync() => await RemoveAsync(await Task.Run(Unused).ConfigureAwait(false)).ConfigureAwait(false);

    public void Dispose() => _gate.Dispose();

    private long Limit => Settings.LimitMiB * 1024L * 1024;

    private static T Parse<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (UnsupportedVersionException ex)
        {
            throw new LibraryException(LibraryError.NewerVersion, ex);
        }
        catch (InvalidDataFormatException ex)
        {
            throw new LibraryException(LibraryError.Invalid, ex);
        }
    }

    private static T? TryRead<T>(string path, int maxBytes, Func<ReadOnlyMemory<byte>, T> parse)
        where T : class
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length <= maxBytes ? parse(File.ReadAllBytes(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataFormatException)
        {
            return null;
        }
    }

    private static void Store(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
            throw new LibraryException(LibraryError.StorageFailed, ex);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It is replaced or removed next time.
        }
    }

    private void Touch(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, _device.Time.GetUtcNow().UtcDateTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only the order of removal is less exact.
        }
    }

    private string FileOf(ContentKey key) => Path.Combine(Packages, key.Id, $"{key.Version}-{key.Sha256}{Extension}");

    private async Task<Catalog> ReadBundledCatalogAsync()
    {
        using var stream = typeof(PuzzleLibrary).Assembly.GetManifestResourceStream("content.lock.json")!;
        using var pin = await JsonDocument.ParseAsync(stream).ConfigureAwait(false);
        var bytes = await ReadBundledAsync(CatalogFile, Catalog.MaxBytes).ConfigureAwait(false);
        StrictJson.Check(PuzzlePackage.HashOf(bytes) == pin.RootElement.GetProperty("catalogSha256").GetString(), "The pictures in the app are not the reviewed ones.");
        return Catalog.Parse(bytes);
    }

    private async Task<byte[]> ReadBundledAsync(string path, int maxBytes)
    {
        using var stream = await _device.OpenBundled(path).ConfigureAwait(false);
        return await ReadLimitedAsync(stream, maxBytes, null, 0, CancellationToken.None).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, int maxBytes, IProgress<double>? progress, int expected, CancellationToken cancellationToken)
    {
        var result = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            StrictJson.Check(result.Length + read <= maxBytes, "The file is too large.");
            result.Write(buffer, 0, read);
            progress?.Report(expected > 0 ? Math.Min(1, (double)result.Length / expected) : 0);
        }

        return result.ToArray();
    }

    /// <summary>Downloaded files are named after their version and checksum; anything else in the folder is ignored.</summary>
    private void FindInstalled()
    {
        if (!Directory.Exists(Packages))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(Packages, "*" + Extension, SearchOption.AllDirectories))
        {
            var id = Path.GetFileName(Path.GetDirectoryName(file)!);
            var name = Path.GetFileNameWithoutExtension(file).Split('-');
            if (name.Length != 2)
            {
                continue;
            }

            var key = new ContentKey(id, name[0], name[1]);
            var listed = _catalog.Entries.FirstOrDefault(e => e.Key == key);
            if (listed is null)
            {
                // No longer in the catalog, so only the package itself knows its title.
                try
                {
                    var bytes = File.ReadAllBytes(file);
                    var package = PuzzlePackage.Read(bytes, key, decode: false);
                    listed = new CatalogEntry(package.Info, $"packages/{key.Id}/{key.Version}{Extension}", bytes.Length, key.Sha256);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataFormatException)
                {
                    continue;
                }
            }

            _installed.TryAdd(key, listed);
        }
    }

    private void Refresh() => Pictures =
    [
        .. _catalog.Entries.Concat(_installed.Values).GroupBy(e => e.Info.Id).Select(group =>
        {
            var newest = group.Where(e => _installed.ContainsKey(e.Key)).MaxBy(e => Version.Parse(e.Info.Version));
            var listed = _catalog.Entries.FirstOrDefault(e => e.Info.Id == group.Key);
            return newest is null
                ? new GalleryPicture(listed!, false, null)
                : new GalleryPicture(newest, true, listed is not null && Version.Parse(listed.Info.Version) > Version.Parse(newest.Info.Version) ? listed : null);
        }).OrderBy(p => p.Entry.Info.Category, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Entry.Info.Title, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Entry.Info.Id, StringComparer.Ordinal),
    ];

    /// <summary>Downloads that nothing needs, the ones not opened for the longest time first.</summary>
    private List<ContentKey> Unused()
    {
        if (_device.ReadProtected() is not { } needed)
        {
            return [];
        }

        // A solved picture can be downloaded again as long as the catalog has that version.
        var listed = _catalog.Entries.Select(e => e.Key).ToHashSet();
        return [.. _installed.Keys.Where(k => !_bundled.Contains(k) && !needed.Unfinished.Contains(k) && (!needed.Solved.Contains(k) || listed.Contains(k))).OrderBy(k => File.GetLastWriteTimeUtc(FileOf(k)))];
    }

    private List<ContentKey> FindRoom(long bytes)
    {
        var over = DownloadedBytes + bytes - Limit;
        var remove = new List<ContentKey>();
        foreach (var key in over > 0 ? Unused() : [])
        {
            if (over <= 0)
            {
                break;
            }

            remove.Add(key);
            over -= _installed[key].Bytes;
        }

        return over > 0 ? throw new LibraryException(LibraryError.LimitReached) : remove;
    }

    private void Remove(ContentKey key)
    {
        TryDelete(FileOf(key));
        _installed.TryRemove(key, out _);
        lock (_thumbnails)
        {
            _thumbnails.Remove(key);
        }
    }

    private async Task RemoveAsync(IReadOnlyList<ContentKey> keys)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var key in keys)
            {
                Remove(key);
            }

            Refresh();
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task<byte[]> FetchAsync(string path, int maxBytes, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var connection = _device.Connect();
        if (connection != Connection.Free && !(connection == Connection.Cellular && Settings.AllowCellular))
        {
            throw new LibraryException(connection == Connection.None ? LibraryError.Offline : LibraryError.CellularOff);
        }

        using var timeout = new CancellationTokenSource(Timeout, _device.Time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var uri = new Uri(Source + path);
        try
        {
            using var response = await _device.Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            // A redirect, wherever it leads, is not an answer.
            if (response.StatusCode != HttpStatusCode.OK || (response.RequestMessage?.RequestUri is { } from && from != uri))
            {
                throw new LibraryException(LibraryError.Offline);
            }

            using var stream = await response.Content.ReadAsStreamAsync(linked.Token).ConfigureAwait(false);
            return await ReadLimitedAsync(stream, maxBytes, progress, maxBytes, linked.Token).ConfigureAwait(false);
        }
        catch (InvalidDataFormatException ex)
        {
            throw new LibraryException(LibraryError.Invalid, ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new LibraryException(LibraryError.Offline, ex);
        }
    }
}
