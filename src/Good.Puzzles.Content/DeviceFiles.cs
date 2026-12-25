using System.Text.Json;

namespace Good.Puzzles.Content;

/// <summary>Choices about downloads that count for the whole device, and when the catalog was last read.</summary>
public sealed record LibrarySettings
{
    public const int DefaultLimit = 256;

    /// <summary>Possible sizes for downloaded pictures in MiB. Pictures inside the app do not count.</summary>
    public static IReadOnlyList<int> Limits { get; } = [64, 128, 256, 512, 1024];

    public int LimitMiB { get; init; } = DefaultLimit;

    public bool AllowCellular { get; init; }

    public DateTimeOffset? LastCheck { get; init; }

    public byte[] Write()
    {
        var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteNumber("schemaVersion", 1);
            json.WriteNumber("limitMiB", LimitMiB);
            json.WriteBoolean("allowCellular", AllowCellular);
            if (LastCheck is { } time)
            {
                json.WriteString("lastCheckUtc", StrictJson.Format(time));
            }

            json.WriteEndObject();
        }

        return stream.ToArray();
    }

    public static LibrarySettings Parse(ReadOnlyMemory<byte> utf8) => StrictJson.Read(utf8, root =>
    {
        root.Version(1);
        root.Object("schemaVersion", "limitMiB", "allowCellular", "lastCheckUtc?");
        var limit = root.Int("limitMiB");
        return new LibrarySettings
        {
            LimitMiB = Limits.Contains(limit) ? limit : DefaultLimit,
            AllowCellular = root.Bool("allowCellular"),
            LastCheck = root.TryGetProperty("lastCheckUtc", out _) ? root.Time("lastCheckUtc") : null,
        };
    });
}
