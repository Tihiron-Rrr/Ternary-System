namespace Assembler;

/// <summary>Encodes parsed instructions and directives into .ter binary (3 trytes per instruction).</summary>
public class Encoder
{
    // ─── Cond suffix → 2 trits ──────────────────────────────────
    // trit21, trit20
    private static readonly Dictionary<string, sbyte[]> CondMap = new()
    {
        { ".EQ",  new sbyte[] { 0, 0 } },
        { ".GT",  new sbyte[] { 0, 1 } },
        { ".LT",  new sbyte[] { 0, -1 } },
        { ".OLT", new sbyte[] { -1, -1 } },
        { ".OEQ", new sbyte[] { -1, 0 } },
        { ".OGT", new sbyte[] { -1, 1 } },
        { ".NOP", new sbyte[] { 1, -1 } },
    };

    private static readonly sbyte[] Uncond = { 1, 1 };

    public static sbyte[] GetCondTrits(string? suffix)
        => suffix != null && CondMap.TryGetValue(suffix, out var t) ? t : Uncond;

    // ─── Encode an instruction into a 27-trit word ─────────────

    public sbyte[] EncodeInstruction(InstructionNode node)
    {
        var w = new sbyte[27]; // all zero

        // Opcode at bits 22-26 (5 trits)
        SetField(w, 22, 5, node.Opcode);
        // Cond at bits 20-21 (2 trits)
        w[20] = node.CondTrits[0];
        w[21] = node.CondTrits[1];

        switch (node.Opcode)
        {
            // ── 0 ops ──
            case 14: // RET
                break;

            // ── 1 reg: PUSH Rs1, POP Rd ──
            case 27: // PUSH Rs1
                SetField(w, 16, 4, node.Rs1 ?? 0);
                break;
            case 28: // POP Rd
                SetField(w, 16, 4, node.Rd ?? 0);
                break;

            // ── 2 reg: NOT Rd,Rs1, NEG Rd,Rs1, F2I Rd,Rs1, I2F Rd,Rs1 ──
            case 8:  case 9:  case 24: case 25:
                SetField(w, 16, 4, node.Rd ?? 0);
                SetField(w, 12, 4, node.Rs1 ?? 0);
                break;

            // ── 2 reg: MOV Rd,Rs1 ──
            case 0:
                SetField(w, 16, 4, node.Rd ?? 0);
                SetField(w, 12, 4, node.Rs1 ?? 0);
                break;

            // ── 2 reg cmp: CMP Rs1,Rs2 ──
            case 11:
                SetField(w, 12, 4, node.Rs1 ?? 0);
                SetField(w, 8, 4, node.Rs2 ?? 0);
                break;

            // ── 3 reg cmp: CMPR Rs1,Rs2,Rs3 ──
            case 26:
                SetField(w, 12, 4, node.Rs1 ?? 0);
                SetField(w, 8, 4, node.Rs2 ?? 0);
                SetField(w, 4, 4, node.Rs3 ?? 0);
                break;

            // ── 3 reg: ADD, SUB, MUL, AND, OR, SHL, SHR, ROTL, FADD, FMUL ──
            case 3: case 4: case 5: case 6: case 7:
            case 17: case 18: case 19:
            case 22: case 23:
                SetField(w, 16, 4, node.Rd ?? 0);
                SetField(w, 12, 4, node.Rs1 ?? 0);
                SetField(w, 8, 4, node.Rs2 ?? 0);
                break;

            // ── 4 reg: MUX, EXT, INS ──
            case 10: case 20: case 21:
                SetField(w, 16, 4, node.Rd ?? 0);
                SetField(w, 12, 4, node.Rs1 ?? 0);
                SetField(w, 8, 4, node.Rs2 ?? 0);
                SetField(w, 4, 4, node.Rs3 ?? 0);
                break;

            // ── LOAD/LOADT/LOADB: 8-trit Imm at 0-7 ──
            case 1: case -1: case -3: // LOAD, LOADT, LOADB
                SetField(w, 16, 4, node.Rd ?? 0);
                SetField(w, 12, 4, node.Rs1 ?? 0);
                SetField(w, 8, 4, node.Rs2 ?? 0);
                if (node.Imm.HasValue)
                    SetField(w, 0, 8, node.Imm.Value);
                break;
            // ── STORE/STORET/STOREB: 8-trit Imm at 0-7 ──
            case 2: case -2: case -4:
                SetField(w, 16, 4, node.Rs3 ?? 0);
                SetField(w, 12, 4, node.Rs1 ?? 0);
                SetField(w, 8, 4, node.Rs2 ?? 0);
                if (node.Imm.HasValue)
                    SetField(w, 0, 8, node.Imm.Value);
                break;

            // ── B, CALL, TRAP: 20-trit imm at 0-19 ──
            case 12: case 13: case 15:
                if (node.Imm.HasValue)
                    SetField(w, 0, 19, node.Imm.Value);
                break;

            // ── SET: 12-trit imm at 0-11 ──
            case 16:
                SetField(w, 16, 4, node.Rs1 ?? 0);
                if (node.Imm.HasValue)
                    SetField(w, 0, 12, node.Imm.Value);
                break;

            default:
                break;
        }

        return w;
    }

    // ─── Encode a directive value ──────────────────────────────

    private static readonly CharTable CharMap = new();

    public sbyte[] EncodeDirective(DirectiveNode node)
    {
        // .char and .string — encode via CharTable
        if (node is CharDirective ch)
            return EncodeChar(ch.Codepoint);
        if (node is StringDirective str)
        {
            var result = new sbyte[str.Codepoints.Length * 9];
            for (int i = 0; i < str.Codepoints.Length; i++)
            {
                var encoded = EncodeChar(str.Codepoints[i]);
                Array.Copy(encoded, 0, result, i * 9, 9);
            }
            return result;
        }

        int nTrytes = node.SizeTrytes;
        long value = node switch
        {
            WordDirective w => w.Value,
            TryteDirective t => t.Value,
            BitryteDirective b => b.Value,
            ThirdDirective t => t.Value,
            TfloatDirective t => t.Value,
            TdoubleDirective t => t.Value,
            _ => 0
        };

        var trits = new sbyte[nTrytes * 9];
        // Encode value in balanced ternary, LSB first
        for (int i = 0; i < trits.Length; i++)
        {
            long rem = value % 3;
            value /= 3;
            if (rem == 2) { rem = -1; value++; }
            else if (rem == -2) { rem = 1; value--; }
            trits[i] = (sbyte)rem;
        }
        return trits;
    }

    /// <summary>Encode a Unicode codepoint into 9 trits (1 tryte) via CharTable.</summary>
    private static sbyte[] EncodeChar(int codepoint)
    {
        int tryteVal = CharMap.GetTryte(codepoint);
        var trits = new sbyte[9];
        long val = tryteVal + 9841; // biased: 0..19682
        for (int i = 0; i < 9; i++)
        {
            trits[i] = (sbyte)((val % 3) - 1);
            val /= 3;
        }
        return trits;
    }

    // ─── Trit utilities ────────────────────────────────────────

    /// <summary>Set `width` trits at `startPos` to the balanced-ternary representation of `value`.</summary>
    private static void SetField(sbyte[] word, int startPos, int width, int value)
    {
        for (int i = 0; i < width; i++)
        {
            int rem = value % 3;
            value /= 3;
            if (rem == 2) { rem = -1; value++; }
            else if (rem == -2) { rem = 1; value--; }
            word[startPos + i] = (sbyte)rem;
        }
    }

    /// <summary>Convert 27 trits to 3 tryte values (-9841..+9841).</summary>
    public static int[] WordToTrytes(sbyte[] word)
    {
        var trytes = new int[3];
        for (int t = 0; t < 3; t++)
        {
            int val = 0;
            for (int i = 8; i >= 0; i--)
                val = val * 3 + (word[t * 9 + i] + 1);
            trytes[t] = val - TritMath.TryteMax;
        }
        return trytes;
    }

    /// <summary>Convert tryte values to .ter storage (ushort LE with offset).</summary>
    public static ushort[] TrytesToStorage(int[] trytes)
        => trytes.Select(t => (ushort)(t + TritMath.TryteOffset)).ToArray();
}
