namespace Assembler;

public static class TritMath
{
    /// <summary>Maximum value of a 9-trit tryte: (3^9 - 1) / 2 = 9841</summary>
    public const int TryteMax = 9841;
    public const int TryteMin = -9841;

    /// <summary>Tryte offset for .ter format: -9841 → 0, 0 → 9841, +9841 → 19682</summary>
    public const int TryteOffset = 9841;

    // ─── Parsing ───────────────────────────────────────────────────

    /// <summary>Parse a numeric literal: decimal, 0t..., or 0v...</summary>
    public static long ParseNumber(string s)
    {
        if (s.StartsWith("0t")) return ParseBalancedTernary(s[2..]);
        if (s.StartsWith("0v")) return ParseVigesimal27(s[2..]);
        return long.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Parse a balanced ternary string (digits: T, 0, 1).</summary>
    public static long ParseBalancedTernary(string s)
    {
        long result = 0;
        foreach (char c in s)
        {
            result *= 3;
            result += c switch
            {
                'T' or 't' => -1,
                '0' => 0,
                '1' => 1,
                _ => throw new FormatException($"Invalid balanced ternary digit: '{c}'")
            };
        }
        return result;
    }

    /// <summary>Parse 27-ary string into a tryte value.</summary>
    public static long ParseVigesimal27(string s)
    {
        long result = 0;
        foreach (char c in s)
        {
            result *= 27;
            result += CharToVigesimal27(c);
        }
        return result;
    }

    private static int CharToVigesimal27(char c) => c switch
    {
        '0' => 0, '1' => 1, '2' => 2, '3' => 3, '4' => 4,
        '5' => 5, '6' => 6, '7' => 7, '8' => 8, '9' => 9,
        'A' => 10, 'B' => 11, 'C' => 12, 'D' => 13,
        'z' => -1, 'y' => -2, 'x' => -3, 'w' => -4, 'v' => -5,
        'u' => -6, 't' => -7, 's' => -8, 'r' => -9,
        'q' => -10, 'p' => -11, 'o' => -12, 'n' => -13,
        _ => throw new FormatException($"Invalid 27-ary digit: '{c}'")
    };

    // ─── Trit array packing ────────────────────────────────────────

    /// <summary>Pack 27 trits (values -1/0/1) into a 64-bit signed integer (for encoding).</summary>
    public static long Pack27Trits(sbyte[] trits)
    {
        long result = 0;
        for (int i = 26; i >= 0; i--)
        {
            result = result * 3 + (trits[i] + 1); // shift to 0..2
        }
        // Convert from 0..2 representation back to balanced
        // Actually, just store as-is: the base-3 number represents 0..2 per trit
        // and we reconstruct manually when unpacking
        return result;
    }

    /// <summary>Encode 27 trits as a tryte array (9 trits per tryte).</summary>
    public static int[] ToTrytes(sbyte[] trits)
    {
        var trytes = new int[3];
        for (int t = 0; t < 3; t++)
        {
            int val = 0;
            for (int i = 0; i < 9; i++)
            {
                val = val * 3 + (trits[t * 9 + i] & 0x3); // trits are -1/0/1 → map to 0/1/2
            }
            // Convert to balanced value: subtract half range
            // (3^9 - 1) / 2 = 9841
            // Actually our val is 0..19682, convert to -9841..9841
            val = Unbias9(val);
            trytes[t] = val;
        }
        return trytes;
    }

    /// <summary>Convert tryte to its .ter storage value (offset by TryteOffset).</summary>
    public static ushort TryteToStorage(int tryteValue)
    {
        return (ushort)(tryteValue + TryteOffset);
    }

    /// <summary>Convert .ter storage value back to tryte.</summary>
    public static int StorageToTryte(ushort storage)
    {
        return storage - TryteOffset;
    }

    /// <summary>Bias a 9-trit balanced value up to 0..19682.</summary>
    private static int Bias9(int val) => val + TryteMax;
    /// <summary>Unbias from 0..19682 to -9841..9841.</summary>
    private static int Unbias9(int val) => val - TryteMax;

    // ─── Tryte encoding ────────────────────────────────────────────

    /// <summary>Convert a balanced tryte value (-9841..9841) to 9 trits (signed -1/0/1).</summary>
    public static sbyte[] TryteToTrits(int val)
    {
        var trits = new sbyte[9];
        if (val < 0) val += (int)System.Math.Pow(3, 9); // convert to 0..19682
        for (int i = 0; i < 9; i++)
        {
            int rem = val % 3;
            trits[8 - i] = rem switch { 0 => (sbyte)-1, 1 => (sbyte)0, 2 => (sbyte)1, _ => 0 };
            val /= 3;
        }
        return trits;
    }

    /// <summary>Convert 9 trits to a balanced tryte value.</summary>
    public static int TritsToTryte(sbyte[] trits)
    {
        int val = 0;
        for (int i = 0; i < 9; i++)
        {
            val = val * 3 + (trits[i] + 1); // -1/0/1 → 0/1/2
        }
        return val - TryteMax; // debias
    }

    /// <summary>Convert a 4-trit register number (-40..40) to its 4-encoded trits.</summary>
    public static int RegisterToEncoded(int regNum)
    {
        // Map -40..40 to 0..80 (3^4-1 = 80)
        return regNum + 40;
    }

    /// <summary>Convert 4-trit encoded register back to register number (-40..40).</summary>
    public static int EncodedToRegister(int enc) => enc - 40;

    /// <summary>Clamp value to tryte range and throw if out of bounds.</summary>
    public static int CheckTryte(long val)
    {
        if (val < TryteMin || val > TryteMax)
            throw new ArgumentOutOfRangeException(nameof(val), $"Value {val} out of tryte range [{TryteMin}..{TryteMax}]");
        return (int)val;
    }
}
