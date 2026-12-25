using System.Runtime.InteropServices;
using Good.Puzzles.Content;

namespace Good.Puzzles.Play;

/// <summary>The few file operations a save needs. Tests replace them to fail or stop at every single step.</summary>
public interface IStateFiles
{
    bool Exists(string path);

    /// <summary>Reads the file, or throws <see cref="InvalidDataFormatException"/> when it is larger than allowed.</summary>
    byte[] Read(string path, int maxBytes);

    /// <summary>Creates or replaces the file and returns only when its bytes are on the disk.</summary>
    void WriteDurable(string path, ReadOnlySpan<byte> bytes);

    /// <summary>Renames within one folder, replacing the target in one step.</summary>
    void Replace(string source, string target);

    void Delete(string path);

    IReadOnlyList<string> List(string folder);

    void CreateFolder(string folder);

    /// <summary>Makes renames durable where the system offers it.</summary>
    void SyncFolder(string folder);
}

public sealed partial class DiskStateFiles : IStateFiles
{
    public static DiskStateFiles Instance { get; } = new();

    public bool Exists(string path) => File.Exists(path);

    public byte[] Read(string path, int maxBytes)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        StrictJson.Check(stream.Length <= maxBytes, "The file is too large.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public void WriteDurable(string path, ReadOnlySpan<byte> bytes)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    // rename() on Android and iOS, MoveFileEx with replace on Windows. Both keep either the old or the new file.
    public void Replace(string source, string target) => File.Move(source, target, overwrite: true);

    public void Delete(string path) => File.Delete(path);

    public IReadOnlyList<string> List(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder) : [];

    public void CreateFolder(string folder) => Directory.CreateDirectory(folder);

    public void SyncFolder(string folder)
    {
        // Windows has no such call; NTFS journals renames itself.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // Best effort: some file systems refuse it, and the file contents are already synced.
        var handle = OpenFolder(folder, 0);
        if (handle >= 0)
        {
            _ = Sync(handle);
            _ = Close(handle);
        }
    }

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int OpenFolder(string path, int flags);

    [LibraryImport("libc", EntryPoint = "fsync")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Sync(int handle);

    [LibraryImport("libc", EntryPoint = "close")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Close(int handle);
}
