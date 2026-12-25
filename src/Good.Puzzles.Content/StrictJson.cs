using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace Good.Puzzles.Content;

/// <summary>Data that does not follow its format exactly.</summary>
public class InvalidDataFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A format from a newer version of the app. It must be kept as it is.</summary>
public sealed class UnsupportedVersionException(string message) : InvalidDataFormatException(message);

/// <summary>
/// Reads JSON exactly as the schemas describe it: UTF-8 without BOM, no repeated or unknown properties, no missing ones, whole
/// numbers only and limited nesting.
/// </summary>
public static partial class StrictJson
{
    public const int MaxDepth = 32;
    public const int MaxBytes = 64 * 1024 * 1024;

    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = MaxDepth, AllowDuplicateProperties = false, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow };

    /// <summary>Parses one object and reads it while the document is open. Every failure is an <see cref="InvalidDataFormatException"/>.</summary>
    public static T Read<T>(ReadOnlyMemory<byte> utf8, Func<JsonElement, T> read, int maxBytes = MaxBytes)
    {
        ArgumentNullException.ThrowIfNull(read);
        Check(utf8.Length <= maxBytes, "The file is too large.");
        Check(Utf8.IsValid(utf8.Span), "The text is not valid UTF-8.");
        Check(!utf8.Span.StartsWith(Encoding.UTF8.Preamble), "A byte order mark is not allowed.");
        try
        {
            using var document = JsonDocument.Parse(utf8, Options);
            return read(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or Core.InvalidStateException)
        {
            throw new InvalidDataFormatException(ex.Message, ex);
        }
    }

    public static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataFormatException(message);
        }
    }

    /// <summary>Requires exactly these properties. One that ends with a question mark can be missing.</summary>
    public static JsonElement Object(this JsonElement element, params ReadOnlySpan<string> names)
    {
        Check(element.ValueKind == JsonValueKind.Object, "An object is missing.");
        var count = 0;
        foreach (var property in element.EnumerateObject())
        {
            if (names.Contains(property.Name))
            {
                count++;
            }
            else
            {
                Check(names.Contains(property.Name + "?"), "There is an unknown property.");
            }
        }

        foreach (var name in names)
        {
            count += name.EndsWith('?') ? 1 : 0;
        }

        Check(count == names.Length, "A property is missing.");
        return element;
    }

    /// <summary>Reads the version before anything else, so that newer files are recognized whatever else they contain.</summary>
    public static void Version(this JsonElement element, int supported)
    {
        Check(element.ValueKind == JsonValueKind.Object && element.TryGetProperty("schemaVersion", out _), "The version is missing.");
        var version = element.GetProperty("schemaVersion");
        Check(version.ValueKind == JsonValueKind.Number && version.TryGetInt64(out var value) && value > 0, "The version is not valid.");
        if (version.GetInt64() != supported)
        {
            throw new UnsupportedVersionException("This file needs a newer version of Good Puzzles.");
        }
    }

    public static long Integer(this JsonElement element, string name, long min, long max)
    {
        var value = element.GetProperty(name);
        // TryGetInt64 refuses fractions and exponents, which the formats never use.
        Check(value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) && number >= min && number <= max, $"The number {name} is not valid.");
        return value.GetInt64();
    }

    public static int Int(this JsonElement element, string name, int min = 0, int max = int.MaxValue) => (int)element.Integer(name, min, max);

    public static bool Bool(this JsonElement element, string name)
    {
        var value = element.GetProperty(name);
        Check(value.ValueKind is JsonValueKind.True or JsonValueKind.False, $"The switch {name} is not valid.");
        return value.GetBoolean();
    }

    public static string Text(this JsonElement element, int maxLength)
    {
        Check(element.ValueKind == JsonValueKind.String, "A text is missing.");
        var text = element.GetString()!;
        Check(text.Length > 0 && text.EnumerateRunes().Count() <= maxLength && !text.Contains('\0', StringComparison.Ordinal), "A text is not valid.");
        return text;
    }

    public static string Text(this JsonElement element, string name, int maxLength) => element.GetProperty(name).Text(maxLength);

    public static string Id(this JsonElement element)
    {
        var text = element.Text(64);
        Check(IdPattern().IsMatch(text), "An ID is not valid.");
        return text;
    }

    public static string Id(this JsonElement element, string name) => element.GetProperty(name).Id();

    public static string Hash(this JsonElement element, string name)
    {
        var text = element.Text(name, 64);
        Check(HashPattern().IsMatch(text), "A checksum is not valid.");
        return text;
    }

    public static T Name<T>(this JsonElement element, string name)
        where T : struct, Enum
    {
        var text = element.Text(name, 100);
        foreach (var value in Enum.GetValues<T>())
        {
            if (NameOf(value) == text)
            {
                return value;
            }
        }

        throw new InvalidDataFormatException($"The value of {name} is not known.");
    }

    /// <summary>How a value is written in files, for example "high-contrast".</summary>
    public static string NameOf<T>(T value)
        where T : struct, Enum => JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());

    /// <summary>Any finite number, also with a fraction.</summary>
    public static double Number(this JsonElement element, double min, double max)
    {
        Check(element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var number) && double.IsFinite(number) && number >= min && number <= max, "A number is not valid.");
        return element.GetDouble();
    }

    public static double Number(this JsonElement element, string name, double min, double max) => element.GetProperty(name).Number(min, max);

    /// <summary>A UTC time as in 2026-12-24T00:00:01Z.</summary>
    public static DateTimeOffset Time(this JsonElement element, string name)
    {
        Check(DateTimeOffset.TryParseExact(element.Text(name, 40), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value), $"The time {name} is not valid.");
        return value;
    }

    public static string Format(DateTimeOffset time) => time.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);

    /// <summary>A version of three numbers without leading zeros.</summary>
    public static string VersionText(this JsonElement element, string name)
    {
        var text = element.Text(name, 32);
        Check(VersionPattern().IsMatch(text) && text != "0.0.0", "A version is not valid.");
        return text;
    }

    public static Guid Guid(this JsonElement element, string name)
    {
        var text = element.Text(name, 36);
        Check(System.Guid.TryParseExact(text, "D", out var value) && value.ToString("D") == text, "A GUID is not valid.");
        return value;
    }

    public static void Constant(this JsonElement element, string name, string value) => Check(element.Text(name, 100) == value, $"The value of {name} is not supported.");

    public static List<T> List<T>(this JsonElement element, string name, int min, int max, Func<JsonElement, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var list = element.GetProperty(name);
        Check(list.ValueKind == JsonValueKind.Array && list.GetArrayLength() >= min && list.GetArrayLength() <= max, $"The list {name} is not valid.");
        var result = new List<T>(list.GetArrayLength());
        foreach (var item in list.EnumerateArray())
        {
            result.Add(read(item));
        }

        return result;
    }

    // "\z" instead of "$", which would also accept a line break at the end.
    [GeneratedRegex(@"^[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^(?:0|[1-9][0-9]{0,8})(?:\.(?:0|[1-9][0-9]{0,8})){2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex HashPattern();
}
