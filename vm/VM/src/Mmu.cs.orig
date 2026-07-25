namespace VM;

/// <summary>Memory Management Unit: virtual → physical translation.</summary>
public class Mmu
{
    private readonly Memory _memory;

    // Размер страницы: 27 tryte (9 слов, 243 трита)
    public const int PageShift = 3;       // 2³ = 8? No — в троичной: 3³ = 27 tryte
    public const int PageSize = 27;       // tryte на страницу
    // VPN: 24 трита, offset: 3 трита
    // L1: 12 тритов индекса, L2: 9 тритов индекса

    public Mmu(Memory memory)
    {
        _memory = memory;
    }

    /// <summary>Translate virtual → physical. Returns (segment, offset).
    /// Throws PageFaultException on failure.</summary>
    public (int segment, int offset) Translate(long virtualAddr, AccessType access, long ptbr, int mode)
    {
        // VPN[23:12] = L1 index, VPN[11:3] = L2 index, VPN[2:0] = offset
        long vpn = virtualAddr / PageSize;          // 24 trits max
        int offset = (int)(virtualAddr % PageSize); // 3 trits: 0..26
        if (offset < 0) offset += PageSize;

        int l1Index = (int)(vpn / 19683);  // 3¹² = 531441 → l1Index ∈ 0..531440
        int l2Index = (int)(vpn % 19683);  // 3⁹ = 19683

        // ── Walk L1 ──
        long l1EntryAddr = ptbr + l1Index * 3L;  // 1 word = 3 tryte
        int[] l1Word = _memory.ReadWordPhys(1, (int)l1EntryAddr);  // L1 in RAM (segment 1)
        long l1Val = TrytesToLong(l1Word);
        long l1Valid = ExtractField(l1Val, 18, 1);  // trit 18 (balanced ternary)
        long l2TableBase = ExtractField(l1Val, 0, 18);  // L2_table_base in tryte units
        if (l1Valid != 1) throw new PageFaultException(virtualAddr, "L1 entry not valid");
        // L2_table_base must be word-aligned (multiple of 3)
        // It's already in tryte units, use directly

        // ── Walk L2 ──
        long l2EntryAddr = l2TableBase + l2Index * 3L;
        int[] l2Word = _memory.ReadWordPhys(1, (int)l2EntryAddr);  // L2 in RAM (segment 1)
        long l2Val = TrytesToLong(l2Word);
        long l2Valid = ExtractField(l2Val, 18, 1);  // trit 18 (balanced ternary)
        if (l2Valid != 1) throw new PageFaultException(virtualAddr, "L2 entry not valid");

        // Parse L2 PTE
        int seg = (int)ExtractField(l2Val, 23, 2);  // SEG field (trits 23-24)
        int pfn = (int)ExtractField(l2Val, 0, 18);  // PFN (trits 0-17)
        int permU = (int)ExtractField(l2Val, 19, 1);
        int permR = (int)ExtractField(l2Val, 20, 1);
        int permW = (int)ExtractField(l2Val, 21, 1);
        int permX = (int)ExtractField(l2Val, 22, 1);

        // Map balanced trits for perm bits: -1 or 0 → false, 1 → true
        bool userOk = permU == 1;
        bool readable = permR == 1;
        bool writable = permW == 1;
        bool exec = permX == 1;

        // Check permissions
        if (mode == 1 && !userOk)  // U-mode + not user-accessible
            throw new PageFaultException(virtualAddr, "Supervisor-only page");

        switch (access)
        {
            case AccessType.Read when !readable:
                throw new PageFaultException(virtualAddr, "Page not readable");
            case AccessType.Write when !writable:
                throw new PageFaultException(virtualAddr, "Page not writable");
            case AccessType.Execute when !exec:
                throw new PageFaultException(virtualAddr, "Page not executable");
        }

        int physicalOffset = pfn * PageSize + offset;
        return (seg, physicalOffset);
    }

    private static long ExtractField(long val, int pos, int width)
    {
        if (width <= 0) return 0;

        // Convert from balanced to biased: biased = val + (3^27 - 1)/2
        long bias = ((long)System.Numerics.BigInteger.Pow(3, 27) - 1) / 2;
        long biased = val + bias;

        // Shift right by pos trits (biased representation)
        long pow = (long)System.Numerics.BigInteger.Pow(3, pos);
        long shifted = biased / pow;

        // Extract width trits from biased representation into array
        var digits = new int[width];
        for (int i = 0; i < width; i++)
        {
            digits[i] = (int)(shifted % 3);
            shifted /= 3;
        }

        // Reassemble: digits[0]=LSB, digits[width-1]=MSB
        long result = 0;
        for (int i = width - 1; i >= 0; i--)
            result = result * 3 + digits[i];

        // Convert extracted biased value back to balanced
        long resultBias = ((long)System.Numerics.BigInteger.Pow(3, width) - 1) / 2;
        return result - resultBias;
    }

    private static int[] LongToTrytes(long val)
    {
        long bias = (long)System.Numerics.BigInteger.Pow(3, 27) / 2;
        long biased = val + bias;
        var t = new int[3];
        for (int i = 0; i < 3; i++)
        {
            t[i] = (int)(biased % 19683) - 9841;
            biased /= 19683;
        }
        return t;
    }

    private static long TrytesToLong(int[] t)
    {
        long val = 0;
        for (int i = 2; i >= 0; i--)
            val = val * 19683 + (t[i] + 9841);
        return val - (long)System.Numerics.BigInteger.Pow(3, 27) / 2;
    }
}

public enum AccessType { Read, Write, Execute }

public class PageFaultException : Exception
{
    public long VirtualAddress { get; }
    public PageFaultException(long addr, string msg) : base(msg)
    {
        VirtualAddress = addr;
    }
}
