namespace VM;

public static class TritMath
{
    // ─── Constants ──────────────────────────────────────────────
    public const int TryteMax = 9841;
    public const int TryteMin = -9841;
    public const int TryteOffset = 9841;
    public const int TrytesPerWord = 3;
    public const int TritsPerTryte = 9;
    public const int TritsPerWord = 27;

    // ─── Tryte ↔ int ────────────────────────────────────────────
    public static int TryteFromStorage(ushort s) => s - TryteOffset;
    public static ushort TryteToStorage(int v) => (ushort)(v + TryteOffset);
    public static int StorageToTryte(ushort s) => s - TryteOffset;

    /// <summary>9 trits (values -1/0/1) → balanced int.</summary>
    public static int TritsToTryte(sbyte[] trits, int offset = 0)
    {
        int val = 0;
        for (int i = TritsPerTryte - 1; i >= 0; i--)
            val = val * 3 + (trits[offset + i] + 1);
        return val - TryteMax;
    }

    /// <summary>27 trits → 3 trytes.</summary>
    public static int[] WordToTrytes(sbyte[] word)
    {
        var t = new int[3];
        for (int i = 0; i < 3; i++)
            t[i] = TritsToTryte(word, i * TritsPerTryte);
        return t;
    }

    /// <summary>int → 9 trits (balanced).</summary>
    public static sbyte[] TryteToTrits(int val)
    {
        var trits = new sbyte[TritsPerTryte];
        val += TryteMax; // bias to 0..19682
        for (int i = 0; i < TritsPerTryte; i++)
        {
            int rem = val % 3;
            val /= 3;
            trits[i] = rem switch { 0 => (sbyte)-1, 1 => (sbyte)0, 2 => (sbyte)1, _ => 0 };
        }
        return trits;
    }

    // ─── Extract field from 27-trit word ────────────────────────
    /// <summary>Extract `width` trits starting at `pos` as a balanced integer.</summary>
    public static int ExtractField(sbyte[] word, int pos, int width)
    {
        int val = 0;
        for (int i = pos + width - 1; i >= pos; i--)
            val = val * 3 + (word[i] + 1);
        // Convert from 0..(3^width-1) to balanced
        int max = (int)(System.Numerics.BigInteger.Pow(3, width) - 1) / 2;
        return val - max;
    }

    /// <summary>Read 27 trits from a tryte span as a word array.</summary>
    public static sbyte[] TrytesToWord(int[] trytes)
    {
        var word = new sbyte[TritsPerWord];
        for (int t = 0; t < 3; t++)
        {
            int biased = trytes[t] + TryteMax;
            for (int i = 0; i < TritsPerTryte; i++)
            {
                word[t * TritsPerTryte + i] = (sbyte)((biased % 3) - 1);
                biased /= 3;
            }
        }
        return word;
    }

    // ─── Register number encoding ──────────────────────────────
    public static int RegEncode(int r) => r + 40; // -40..40 → 0..80
    public static int RegDecode(int e) => e - 40;
}
