using System.Numerics;

namespace VM;

public static class Tests
{
    private static int _pass, _fail;

    public static int RunAll()
    {
        _pass = 0; _fail = 0;
        Console.WriteLine("=== T3A VM Tests ===");

        TestBasicArithmetic();
        TestCallRet();
        TestPushPop();
        TestFloatRoundtrip();
        TestMmuOffCompat();
        TestMmuBasic();

        Console.WriteLine($"\n=== {_pass + _fail} tests: {_pass} passed, {_fail} failed ===");
        return _fail > 0 ? 1 : 0;
    }

    private static void Check(string name, long actual, long expected)
    {
        if (actual == expected) { Console.WriteLine($"  \u2705 {name} = {actual}"); _pass++; }
        else { Console.WriteLine($"  \u274c {name} = {actual} (expected {expected})"); _fail++; }
    }

    // ─── Instruction encoding helpers ─────────────────────────

    private static int[] WordToTrytes(sbyte[] word)
    {
        long val = 0;
        for (int i = 26; i >= 0; i--) val = val * 3 + (word[i] + 1);
        val -= (long)((BigInteger.Pow(3, 27) - 1) / 2);
        long bias = (long)(BigInteger.Pow(3, 27) / 2);
        long biased = val + bias;
        var t = new int[3];
        for (int i = 0; i < 3; i++) { t[i] = (int)(biased % 19683) - 9841; biased /= 19683; }
        return t;
    }

    private static sbyte[] WordFromLong(long val)
    {
        var w = new sbyte[27];
        BigInteger bigBias = (BigInteger.Pow(3, 27) - 1) / 2;
        BigInteger bigBiased = val + bigBias;
        for (int i = 0; i < 27; i++) { int d = (int)(bigBiased % 3); w[i] = (sbyte)(d - 1); bigBiased /= 3; }
        return w;
    }

    private static void SetField(sbyte[] word, int pos, int width, int val)
    {
        int max = (int)((BigInteger.Pow(3, width) - 1) / 2);
        int biased = val + max;
        if (biased < 0) biased += (int)BigInteger.Pow(3, width);
        for (int i = 0; i < width; i++) { word[pos + i] = (sbyte)((biased % 3) - 1); biased /= 3; }
    }

    private static sbyte[] MakeWord4(int opcode, int imm4)
    {
        var w = new sbyte[27];
        SetField(w, 22, 5, opcode); w[20] = 1; w[21] = 1; SetField(w, 0, 4, imm4);
        return w;
    }

    private static sbyte[] MakeWord(int opcode, int rd, int rs1, int rs2, int rs3, int imm4)
    {
        var w = new sbyte[27];
        SetField(w, 22, 5, opcode); w[20] = 1; w[21] = 1;
        SetField(w, 16, 4, rd); SetField(w, 12, 4, rs1);
        SetField(w, 8, 4, rs2); SetField(w, 4, 4, rs3); SetField(w, 0, 4, imm4);
        return w;
    }

    private static sbyte[] MakeWord16(int opcode, int rd, int imm16)
    {
        var w = new sbyte[27];
        SetField(w, 22, 5, opcode); w[20] = 1; w[21] = 1;
        SetField(w, 16, 4, rd); SetField(w, 0, 16, imm16);
        return w;
    }

    private static sbyte[] MakeWordLoadStore(int opcode, int rd, int rs1, int rs2, int scale, int offset)
    {
        int scaleTrit = scale switch { 1 => -1, 3 => 0, 9 => 1, _ => -1 };
        int imm8 = offset + scaleTrit * 2187;
        var w = new sbyte[27];
        SetField(w, 22, 5, opcode); w[20] = 1; w[21] = 1;
        SetField(w, 16, 4, rd); SetField(w, 12, 4, rs1);
        SetField(w, 8, 4, rs2); SetField(w, 0, 8, imm8);
        return w;
    }

    private static Cpu MakeCpu(int[] programTrytes, int[] ramData = null)
    {
        var mem = new Memory();
        for (int i = 0; i < programTrytes.Length; i++) mem.WriteRom(i, programTrytes[i]);
        if (ramData != null)
            for (int i = 0; i < ramData.Length; i++) mem.WriteRam(i, ramData[i]);
        return new Cpu(mem);
    }

    private static int[] Build(IEnumerable<sbyte[]> words)
    {
        var r = new List<int>();
        foreach (var w in words) r.AddRange(WordToTrytes(w));
        return r.ToArray();
    }

    // ──────────────────── TEST: Basic Arithmetic ──────────────────

    private static void TestBasicArithmetic()
    {
        Console.WriteLine("\n--- Basic Arithmetic ---");
        // 0: SET R3, data7     (target=9, current=0, PC after fetch=3, imm=9-3=6)
        // 3: SET R4, data7
        // 6: ADD R5, R3, R4
        // 9: data7 = 7
        // 12: B 0
        var p = Build(new[] {
            MakeWord16(16, 3, 6),           // 0: SET R3
            MakeWord16(16, 4, 6),           // 3: SET R4
            MakeWord(3, 5, 3, 4, 0, 0),    // 6: ADD
            WordFromLong(7),                // 9: data7
            WordFromLong(7),                // 12: data7
            MakeWord4(12, 0),               // 15: B 0
        });
        var cpu = MakeCpu(p); cpu.Run(100);
        Check("ADD R5 = 7+7 = 14", cpu.ReadRegDirect(5), 14);
    }

    // ──────────────────── TEST: CALL/RET ───────────────────────

    private static void TestCallRet()
    {
        Console.WriteLine("\n--- CALL/RET ---");
        // 0: SET R3, input_val  (target=15, PCafter=3, imm=15-3=12)
        // 3: CALL next          (imm5=0→PC+=1 word→addr 6)
        // 6: double: ADD R3,R3,R3
        // 9: RET
        // 12: B 0
        // 15: input_val = 21
        var p = Build(new[] {
            MakeWord16(16, 3, 12),          // 0: SET R3, input_val
            MakeWord(13, 0, 0, 0, 0, 0),   // 3: CALL +0 (PCafter+=1word=6)
            MakeWord(3, 3, 3, 3, 0, 0),    // 6: ADD R3,R3,R3 (double)
            MakeWord4(14, 0),               // 9: RET
            MakeWord4(12, 0),               // 12: B 0
            WordFromLong(21),               // 15: input_val
        });
        var cpu = MakeCpu(p); cpu.Run(100);
        Check("CALL+RET: 21*2=42", cpu.ReadRegDirect(3), 42);
    }

    // ──────────────────── TEST: PUSH/POP ───────────────────────

    private static void TestPushPop()
    {
        Console.WriteLine("\n--- PUSH/POP ---");
        // Stack at RAM offset 100 (DS=RAM). SP must be set to stack high address.
        // 0: SET sp, stack_top  (target=30, imm=30-3=27)
        // 3: SET R5, val1      (target=21, imm=21-6=15)
        // 6: SET R6, val2
        // 9: SET R7, val3
        // 12: PUSH R5
        // 15: PUSH R6
        // 18: PUSH R7
        // 21: POP R8
        // 24: POP R9
        // 27: B 0
        // data:
        // 30: stack_top = 100
        // 33: val1 = 10
        // 36: val2 = 20
        // 39: val3 = 30
        // 42: B 0
        var p = Build(new[] {
            MakeWord16(16, -40, 27),        // 0: SET sp, stack_top
            MakeWord16(16, 5, 24),          // 3: SET R5, val1
            MakeWord16(16, 6, 24),          // 6: SET R6, val2
            MakeWord16(16, 7, 24),          // 9: SET R7, val3
            MakeWord(27, 5, 0, 0, 0, 0),   // 12: PUSH R5
            MakeWord(27, 6, 0, 0, 0, 0),   // 15: PUSH R6
            MakeWord(27, 7, 0, 0, 0, 0),   // 18: PUSH R7
            MakeWord(28, 8, 0, 0, 0, 0),   // 21: POP R8
            MakeWord(28, 9, 0, 0, 0, 0),   // 24: POP R9
            MakeWord4(12, 0),               // 27: B 0
            WordFromLong(100),              // 30: stack_top
            WordFromLong(10),               // 33: val1
            WordFromLong(20),               // 36: val2
            WordFromLong(30),               // 39: val3
            MakeWord4(12, 0),               // 42: B 0
        });
        var cpu = MakeCpu(p); cpu.Run(200);
        Check("POP R8 = 20 (LIFO)", cpu.ReadRegDirect(8), 20);
        Check("POP R9 = 10", cpu.ReadRegDirect(9), 10);
    }

    // ──────────────────── TEST: Float ───────────────────────────

    private static void TestFloatRoundtrip()
    {
        Console.WriteLine("\n--- tfloat (bias=20) ---");
        var p = Build(new[] {
            MakeWord16(16, 3, 24),           // 0: SET R3
            MakeWord16(16, 4, 24),           // 3: SET R4 (target=6+24=30)
            MakeWord(25, 5, 3, 0, 0, 0),    // 6: I2F
            MakeWord(25, 6, 4, 0, 0, 0),    // 9: I2F
            MakeWord(22, 7, 5, 6, 0, 0),    // 12: FADD
            MakeWord(23, 8, 5, 6, 0, 0),    // 15: FMUL
            MakeWord(24, 9, 7, 0, 0, 0),    // 18: F2I
            MakeWord(24, 10, 8, 0, 0, 0),   // 21: F2I
            MakeWord4(12, 2),                // 24: B +2
            WordFromLong(5),                 // 27: int5
            WordFromLong(3),                 // 30: int3
            MakeWord4(12, 0),                // 33: end
        });
        var cpu = MakeCpu(p); cpu.Run(500);
        Check("FADD 5+3 → F2I=8", cpu.ReadRegDirect(9), 8);
        Check("FMUL 5×3 → F2I=15", cpu.ReadRegDirect(10), 15);
    }

    // ──────────────────── TEST: MMU Off (backward compat) ────────

    private static void TestMmuOffCompat()
    {
        Console.WriteLine("\n--- MMU Off (backward compat) ---");
        // 0: SET R3, data42     imm16 = 12-3 = 9
        // 3: SET R1, addr100    imm16 = 15-6 = 9
        // 6: STORE R3, [R1]
        // 9: B end              imm4 = (18-12)/3 = 2
        // 12: data42 = 42
        // 15: addr100 = 100
        // 18: end: B 0
        var p = Build(new[] {
            MakeWord16(16, 3, 9),            // 0: SET R3, data42
            MakeWord16(16, 1, 9),            // 3: SET R1, addr100
            MakeWordLoadStore(2, 3, 1, -38, 1, 0), // 6: STORE R3, [R1]
            MakeWord4(12, 2),                // 9: B +2
            WordFromLong(42),                // 12: data42
            WordFromLong(100),               // 15: addr100
            MakeWord4(12, 0),                // 18: end
        });
        var cpu = MakeCpu(p); cpu.Run(200);
        // With CS/DS: STORE uses DS=RAM, writes to flat offset 100
        var mem = new Memory();
        for (int i = 0; i < p.Length; i++) mem.WriteRom(i, p[i]);
        cpu = new Cpu(mem); cpu.Run(200);
        var word = mem.ReadWordPhys(1, 100);
        long val = 0;
        for (int i = 2; i >= 0; i--) val = val * 19683 + (word[i] + 9841);
        val -= (long)BigInteger.Pow(3, 27) / 2;
        Check("STORE→ReadWordPhys(1,100) = 42", val, 42);
    }

    // ──────────────────── TEST: MMU Basic ──────────────────────

    private static void TestMmuBasic()
    {
        Console.WriteLine("\n--- MMU Basic (page table walk) ---");

        // Simple test: map page 2 to RAM, write/read through MMU
        const int L2Base = 3;
        var mem = new Memory();

        // L1[0]: L2 at RAM[3], V=1
        { var p = new sbyte[27]; SetField(p, 0, 18, L2Base); SetField(p, 18, 1, 1);
          var t = WordToTrytes(p); for (int i = 0; i < 3; i++) mem.WriteRam(i, t[i]); }

        // L2[0] and L2[1]: ROM identity map (V=1, R=1, X=1)
        for (int pg = 0; pg < 2; pg++)
        { var p = new sbyte[27]; SetField(p, 0, 18, pg); SetField(p, 18, 1, 1);
          SetField(p, 20, 1, 1); SetField(p, 22, 1, 1); SetField(p, 23, 2, 0);
          var t = WordToTrytes(p); for (int i = 0; i < 3; i++) mem.WriteRam(L2Base + pg*3 + i, t[i]); }

        // L2[2]: RAM data page (V=1, R=1, W=1, SEG=1, PFN=10)
        { var p = new sbyte[27]; SetField(p, 0, 18, 10); SetField(p, 18, 1, 1);
          SetField(p, 20, 1, 1); SetField(p, 21, 1, 1); SetField(p, 23, 2, 1);
          var t = WordToTrytes(p); for (int i = 0; i < 3; i++) mem.WriteRam(L2Base + 2*3 + i, t[i]); }

        // Program: MMU on, then STORE/LOAD to virtual page 2 (vaddr 54..80)
        // 0: MOV R-32, zr       (PTBR=0)
        // 3: SET s0, one_val    (s0=1)
        // 6: MOV R-31, s0       (MMU on)
        // 9: SET sp, sp_val     (SP=64, page 2 offset 10)
        // 12: SET s1, val_42    (s1=42)
        // 15: STORE s1, [zr+64] (mem[64] ← 42, page 2 offset 10)
        // 18: LOAD s2, [zr+64]  (s2 ← mem[64])
        // 21: B 0
        // 24: one_val=1
        // 27: sp_val=64
        // 30: val_42=42

        var prog = Build(new sbyte[][] {
            MakeWord(0, -32, -38, 0, 0, 0),       // 0: MOV R-32,zr
            MakeWord16(16, 0, 18),                 // 3: SET s0,one (24-6=18)
            MakeWord(0, -31, 0, 0, 0, 0),          // 6: MOV R-31,s0 (MMU on!)
            MakeWord16(16, -40, 15),                // 9: SET sp,sp_val (27-12=15)
            MakeWord16(16, 1, 15),                 // 12: SET s1,val_42 (30-15=15)
            // Hmm target=33: PCafter=15, target=33, imm=33-15=18 ✓
            MakeWordLoadStore(2, 1, -40, -38, 1, 0), // 15: STORE s1,[sp] (op=2, src=s1, base=sp)
            MakeWordLoadStore(1, 2, -40, -38, 1, 0), // 18: LOAD s2,[sp]
            MakeWord4(12, -1),                      // 21: B 0
            WordFromLong(1),                       // 24: one_val
            WordFromLong(64),                      // 27: sp_val
            WordFromLong(42),                      // 30: val_42
        });
        for (int i = 0; i < prog.Length; i++) mem.WriteRom(i, prog[i]);
        var cpu = new Cpu(mem);

        cpu.Run(500);

        // Result in RAM page 10 = offset 10*27 = 270. SP=64, offset within page = 64-54=10. RAM[270+10]=RAM[280]
        var w = mem.ReadWordPhys(1, 10*27 + 10);
        long val = 0;
        for (int i = 2; i >= 0; i--) val = val * 19683 + (w[i] + 9841);
        val -= (long)BigInteger.Pow(3, 27) / 2;
        Check("MMU: virtual STORE/LOAD -> 42", val, 42);
    }
}
