namespace Assembler;

/// <summary>
/// Character encoding table for T3A.
///
/// Each tryte (9 trits) encodes one character.
/// Top 2 trits (7, 8) = extension indicator:
///   both 0 → short code in lower 7 trits (−1093..+1093)
///   any ≠ 0 → extended to 2 trytes (reserved for future)
///
/// Short codes map Unicode blocks sequentially:
///
///   Unicode range                  Count  Tryte range     Notes
///   ───────────────────────────    ─────  ─────────────── ─────────────────────
///   U+0020..U+007E  Basic Latin     95   −1093..−999      Space, punct, A-Z, a-z
///   U+00A0..U+00FF  Latin-1 Supp.   96   −998..−903       NBSP, ©, ±, accented
///   U+0400..U+04FF  Cyrillic       256   −902..−647       А-Я, а-я, Ё, ё, …
///   U+2000..U+206F  General Punct. 112   −646..−535       Em-dash, quotes
///   U+2500..U+257F  Box Drawing    128   −534..−407       Terminal pseudographics
///   U+2580..U+25FF  Block+Geom.    128   −406..−279       ▀▄█▌▐ ■□▲△
///   U+2190..U+21FF  Arrows         112   −278..−167       ←↑→↓↖↗↘↙
///   U+2200..U+22FF  Math Ops       256   −166..+89        ∀∂∃∑∏∫√≈≠
///   U+2300..U+23FF  Misc Technical 256   +90..+345        ⌂␛⎋ media symbols
///   U+2600..U+26FF  Misc Symbols   256   +346..+601       ☀☁★☆☎♠♣♥♦
///   U+2700..U+27BF  Dingbats       192   +602..+793       ✉✂✈✎✗
///
/// Total: 1887 short codes of 2187 available. 300 reserved.
/// </summary>
public class CharTable
{
    /// <summary>Each range: (unicodeStart, tryteStart, count)</summary>
    private static readonly (int unicode, int tryte, int count)[] Ranges =
    {
        (0x0020, -1093, 95),   // Basic Latin (printable)
        (0x00A0, -998,  96),   // Latin-1 Supplement
        (0x0400, -902, 256),   // Cyrillic
        (0x2000, -646, 112),   // General Punctuation
        (0x2500, -534, 128),   // Box Drawing
        (0x2580, -406, 128),   // Block Elements + Geometric Shapes
        (0x2190, -278, 112),   // Arrows
        (0x2200, -166, 256),   // Mathematical Operators
        (0x2300,  90,  256),   // Miscellaneous Technical
        (0x2600, 346,  256),   // Miscellaneous Symbols
        (0x2700, 602,  192),   // Dingbats
    };

    // Forward: Unicode codepoint → tryte value (−1093..+1093)
    // Reverse: tryte value → Unicode codepoint
    private readonly Dictionary<int, int> _forward;
    private readonly Dictionary<int, int> _reverse;

    // Pre-built fast lookup: bitmask of valid tryte codes
    // 2187 codes, fits in 274 bytes if we use a boolean array
    private readonly bool[] _validShortCodes;

    public CharTable()
    {
        _forward = new Dictionary<int, int>();
        _reverse = new Dictionary<int, int>();
        _validShortCodes = new bool[2187];

        foreach (var (unicodeStart, tryteStart, count) in Ranges)
        {
            int tryteEnd = tryteStart + count - 1;

            // Validate ranges don't overflow short code space
            if (tryteStart < -1093 || tryteEnd > 1093)
                throw new InvalidOperationException(
                    $"Range U+{unicodeStart:X4}..U+{unicodeStart + count - 1:X4} " +
                    $"maps to tryte [{tryteStart}..{tryteEnd}], which exceeds short code space.");

            for (int i = 0; i < count; i++)
            {
                int cp = unicodeStart + i;
                int tc = tryteStart + i;
                _forward[cp] = tc;
                _reverse[tc] = cp;
                _validShortCodes[tc + 1093] = true;
            }
        }
    }

    /// <summary>Is this Unicode codepoint representable in one tryte?</summary>
    public bool HasChar(int codepoint) => _forward.ContainsKey(codepoint);

    /// <summary>Get tryte value (−1093..+1093) for a Unicode codepoint.</summary>
    public int GetTryte(int codepoint)
    {
        if (!_forward.TryGetValue(codepoint, out int tryteVal))
            throw new KeyNotFoundException($"Codepoint U+{codepoint:X4} is not in the character table.");
        return tryteVal;
    }

    /// <summary>Try get tryte value. Returns false if not in table.</summary>
    public bool TryGetTryte(int codepoint, out int tryteVal)
        => _forward.TryGetValue(codepoint, out tryteVal);

    /// <summary>Get Unicode codepoint from a tryte value.</summary>
    public int GetCodepoint(int tryteVal)
    {
        if (!_reverse.TryGetValue(tryteVal, out int cp))
            throw new KeyNotFoundException($"Tryte value {tryteVal} has no mapped character.");
        return cp;
    }

    /// <summary>Try get codepoint from tryte value.</summary>
    public bool TryGetCodepoint(int tryteVal, out int cp)
        => _reverse.TryGetValue(tryteVal, out cp);

    /// <summary>Check if a tryte value is a valid short code (has a mapped character).</summary>
    public bool IsValidShortCode(int tryteVal)
        => tryteVal >= -1093 && tryteVal <= 1093 && _validShortCodes[tryteVal + 1093];

    /// <summary>Total number of mapped characters.</summary>
    public int Count => _forward.Count;

    /// <summary>Enumerate all (codepoint, tryteValue) pairs.</summary>
    public IEnumerable<KeyValuePair<int, int>> AllMappings()
    {
        foreach (var kv in _forward.OrderBy(kv => kv.Value))
            yield return kv;
    }
}
