using System.Globalization;

namespace Good.Puzzles.Core;

/// <summary>The random numbers of rules version 1. Saved puzzles depend on this exact sequence, so it never changes.</summary>
public sealed class SplitMix64(ulong seed)
{
    private ulong _state = seed;

    public ulong Next()
    {
        unchecked
        {
            _state += 0x9E3779B97F4A7C15;
            var z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }
    }

    /// <summary>A number from 0 to below <paramref name="bound"/>, each equally likely.</summary>
    public int Below(int bound)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bound);
        var wide = (ulong)bound;
        var threshold = unchecked(0 - wide) % wide;
        ulong value;
        do
        {
            value = Next();
        }
        while (value < threshold);
        return (int)(value % wide);
    }

    /// <summary>From <paramref name="low"/> to below <paramref name="high"/>.</summary>
    public double Between(double low, double high) => low + ((high - low) * ((Next() >> 11) * (1.0 / (1UL << 53))));

    public void Shuffle<T>(IList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = Below(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    public static string Format(ulong seed) => seed.ToString("x16", CultureInfo.InvariantCulture);

    public static ulong Parse(string seed) => ulong.Parse(seed, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
