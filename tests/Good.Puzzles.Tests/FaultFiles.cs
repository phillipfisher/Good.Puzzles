using Good.Puzzles.Play;

namespace Good.Puzzles.Tests;

/// <summary>Thrown instead of continuing, as if the process had been stopped there.</summary>
internal sealed class ProcessStoppedException : Exception;

/// <summary>A real folder whose n-th change fails or stops the process, optionally halfway through a write.</summary>
internal sealed class FaultFiles : IStateFiles
{
    private readonly DiskStateFiles _disk = DiskStateFiles.Instance;
    private bool _stopped;

    /// <summary>Changes that still succeed, or null for no fault.</summary>
    public int? Before { get; set; }

    public bool Stops { get; init; }

    /// <summary>How much of a failing write reaches the disk.</summary>
    public double Written { get; init; }

    public int Changes { get; private set; }

    public Action? Writing { get; set; }

    public bool Exists(string path) => _disk.Exists(path);

    public byte[] Read(string path, int maxBytes) => _disk.Read(path, maxBytes);

    public void WriteDurable(string path, ReadOnlySpan<byte> bytes)
    {
        Writing?.Invoke();
        if (Fails())
        {
            File.WriteAllBytes(path, bytes[..(int)(bytes.Length * Written)]);
            Throw();
        }

        _disk.WriteDurable(path, bytes);
    }

    public void Replace(string source, string target) => Change(() => _disk.Replace(source, target));

    public void Delete(string path) => Change(() => _disk.Delete(path));

    public IReadOnlyList<string> List(string folder) => _disk.List(folder);

    public void CreateFolder(string folder) => _disk.CreateFolder(folder);

    public void SyncFolder(string folder) => Change(() => _disk.SyncFolder(folder));

    private void Change(Action action)
    {
        if (Fails())
        {
            Throw();
        }

        action();
    }

    private bool Fails()
    {
        if (!_stopped && Before is { } before && Changes >= before)
        {
            return true;
        }

        Changes++;
        return _stopped;
    }

    private void Throw()
    {
        _stopped = Stops;
        throw Stops ? new ProcessStoppedException() : new IOException("There is not enough space on the disk.");
    }
}

/// <summary>A folder for one test.</summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("goodpuzzles").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose() => Directory.Delete(Path, recursive: true);
}
