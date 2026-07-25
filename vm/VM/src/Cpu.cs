using System.Numerics;

namespace VM;

public class Cpu
{
    // Регистры: R-40..R40 = 81 шт. Хранятся в массиве _regs[0..80].
    // Специальные: -40=sp, -39=psw, -38=zr, -37=gp, -36=tp,
    //              -35=irq, -34=irm, -33=scr
    private readonly long[] _regs = new long[81];
    private long _pc;
    private int _cmpFlag;   // флаг сравнения (PSW)
    private int _ovfFlag;   // флаг переполнения (PSW)
    private int _mode;      // 0=S-mode (supervisor), 1=U-mode (user)
    private long _ptbr;     // Page Table Base Register
    private long _far;      // Fault Address Register
    private bool _mmuOn;    // MMU включен?
    private int _cs;        // Code Segment (когда MMU выкл): 0=ROM, 1=RAM, -1=PCI
    private int _ds;        // Data Segment (когда MMU выкл)
    private readonly Memory _memory;
    private readonly Mmu _mmu;
    private bool _halted;
    private long _instrCount;

    public Cpu(Memory memory)
    {
        _memory = memory;
        _mmu = new Mmu(memory);
        Reset();
    }

    public void Reset()
    {
        Array.Clear(_regs, 0, _regs.Length);
        _pc = 0;
        _cmpFlag = 0;
        _ovfFlag = 0;
        _mode = 0;           // S-mode
        _ptbr = 0;
        _far = 0;
        _mmuOn = false;      // MMU выключен — прямая физическая адресация
        _cs = 0;             // CS=ROM
        _ds = 1;             // DS=RAM (по умолчанию — пользовательские программы)
        _halted = false;
        _instrCount = 0;
        WriteReg(-40, -2);   // sp = -2
    }

    // Register access: uses register numbers -40..40
    // Специальные маппинги: R-32 → PTBR, R-31 → MMU_CTRL
    public long ReadReg(int num)
    {
        if (num == -38) return 0;          // zr
        if (num == -32) return _ptbr;      // PTBR alias
        if (num == -31) return (_mmuOn ? 1L : 0L) | ((long)_mode << 1);  // MMU_CTRL alias
        if (num == -30) return _cs;        // CS alias
        if (num == -29) return _ds;        // DS alias
        return _regs[num + 40];
    }

    public void WriteReg(int num, long value)
    {
        if (num == -38) return;             // zr
        if (num == -32) { _ptbr = value; return; }  // PTBR alias
        if (num == -31)
        {
            _mmuOn = (value & 1) != 0;
            _mode = (int)((value >> 1) & 3);
            return;
        }
        if (num == -30) { _cs = (int)value; return; }  // CS alias
        if (num == -29) { _ds = (int)value; return; }  // DS alias
        _regs[num + 40] = value;
    }

    public long PC => _pc;
    public long InstrCount => _instrCount;
    public long ReadRegDirect(int r) => ReadReg(r);

    public void Run(int maxInstr)
    {
        while (!_halted && _instrCount < maxInstr)
        {
            _instrCount++;
            Step();
        }
    }

    public void Step()
    {
        if (_halted) return;

        // Fetch: MMU on → virtual, MMU off → physical ROM
        int[] trytes = FetchWord(_pc);
        var word = TritMath.TrytesToWord(trytes);

        // Decode
        int opcode = (int)TritMath.ExtractField(word, 22, 5);
        int cond21 = word[21];
        int cond20 = word[20];
        int rd = (int)TritMath.ExtractField(word, 16, 4);
        int rs1 = (int)TritMath.ExtractField(word, 12, 4);
        int rs2 = (int)TritMath.ExtractField(word, 8, 4);
        int rs3 = (int)TritMath.ExtractField(word, 4, 4);
        int imm4 = (int)TritMath.ExtractField(word, 0, 4);
        int imm12 = (int)TritMath.ExtractField(word, 0, 12);
        int imm16 = (int)TritMath.ExtractField(word, 0, 16);

        // Cond
        if (!EvaluateCond(cond20, cond21))
        {
            _pc += 3;
            return;
        }

        _pc += 3;

        switch (opcode)
        {
            case 0: WriteReg(rd, ReadReg(rs1)); break;
            case 1: ExecuteLoad(rd, rs1, rs2, word); break;
            case 2: ExecuteStore(rd, rs1, rs2, word); break;
            case -1: ExecuteLoadT(rd, rs1, rs2, word); break;
            case -2: ExecuteStoreT(rd, rs1, rs2, word); break;
            case -3: ExecuteLoadB(rd, rs1, rs2, word); break;
            case -4: ExecuteStoreB(rd, rs1, rs2, word); break;
            case 3: WriteReg(rd, ReadReg(rs1) + ReadReg(rs2)); break;
            case 4: WriteReg(rd, ReadReg(rs1) - ReadReg(rs2)); break;
            case 5: WriteReg(rd, ReadReg(rs1) * ReadReg(rs2)); break;
            case 6: WriteReg(rd, BitwiseAnd(ReadReg(rs1), ReadReg(rs2))); break;
            case 7: WriteReg(rd, BitwiseOr(ReadReg(rs1), ReadReg(rs2))); break;
            case 8: WriteReg(rd, BitwiseNot(ReadReg(rs1))); break;
            case 9: WriteReg(rd, -ReadReg(rs1)); break;
            case 10: WriteReg(rd, ReadReg(rs1) == 1 ? ReadReg(rs2) : ReadReg(rs3)); break;

            case 11:
                long diff = ReadReg(rs1) - ReadReg(rs2);
                _cmpFlag = diff < 0 ? -1 : (diff > 0 ? 1 : 0);
                break;

            case 12: _pc += imm4 * 3; break;

            case 13: // CALL — сохраняем PC на стеке
            {
                long sp = ReadReg(-40);
                sp -= 3;
                WriteReg(-40, sp);
                int[] pcTrytes = LongToTrytes(_pc);
                try { MmuWrite(sp, pcTrytes); }
                catch (PageFaultException) { _far = sp; HandleTrap(1); break; }
                _pc += imm4 * 3;
                break;
            }

            case 14: // RET — читаем адрес возврата со стека
            {
                long sp = ReadReg(-40);
                int[] retData;
                try { retData = MmuAccess(sp, AccessType.Read); }
                catch (PageFaultException) { _far = sp; HandleTrap(1); break; }
                _pc = TrytesToLong(retData);
                WriteReg(-40, sp + 3);
                break;
            }

            case 15: HandleTrap(imm4); break;
            case 29: HandleIret(); break;

            case 16: // SET Rd, imm16 — PC-relative load (uses CS segment when MMU off)
            {
                long targetAddr = _pc + imm16;
                int[] d;
                try { d = FetchWord(targetAddr); }
                catch (PageFaultException) { _far = targetAddr; HandleTrap(1); break; }
                WriteReg(rd, TrytesToLong(d));
                break;
            }

            case 17:
                WriteReg(rd, ShiftLeft(ReadReg(rs1), (int)(ReadReg(rs2) % 27)));
                break;
            case 18:
                WriteReg(rd, ShiftRight(ReadReg(rs1), (int)(ReadReg(rs2) % 27)));
                break;
            case 19:
                WriteReg(rd, RotateLeft(ReadReg(rs1), (int)(ReadReg(rs2) % 27)));
                break;
            case 20:
                WriteReg(rd, ExtractFieldLong(ReadReg(rs1), (int)(ReadReg(rs2) % 27), (int)(ReadReg(rs3) % 27)));
                break;
            case 21:
                WriteReg(rd, InsertField(ReadReg(rd), ReadReg(rs1), (int)(ReadReg(rs2) % 27), (int)(ReadReg(rs3) % 27)));
                break;

            case 22: WriteReg(rd, FloatAdd(ReadReg(rs1), ReadReg(rs2))); break;
            case 23: WriteReg(rd, FloatMul(ReadReg(rs1), ReadReg(rs2))); break;
            case 24: WriteReg(rd, FloatToInt(ReadReg(rs1))); break;
            case 25: WriteReg(rd, IntToFloat(ReadReg(rs1))); break;

            case 26:
                long x = ReadReg(rs1), a = ReadReg(rs2), b = ReadReg(rs3);
                _cmpFlag = (x < a && x < b) ? -1 : (x > a && x > b) ? 1 : 0;
                break;

            case 27: // PUSH — источник в Rd (т.к. старый ассемблер так кодирует)
            {
                // PUSH Rs1: старый ассемблер кладёт регистр в поле Rd (trits 16-19),
                // потому что у PUSH нет destination register, поле переиспользуется.
                long sp = ReadReg(-40);
                sp -= 3;
                WriteReg(-40, sp);
                try { MmuWrite(sp, LongToTrytes(ReadReg(rd))); }
                catch (PageFaultException) { _far = sp; HandleTrap(1); break; }
                break;
            }

            case 28: // POP Rd
            {
                long sp2 = ReadReg(-40);
                int[] popData;
                try { popData = MmuAccess(sp2, AccessType.Read); }
                catch (PageFaultException) { _far = sp2; HandleTrap(1); break; }
                WriteReg(rd, TrytesToLong(popData));
                WriteReg(-40, sp2 + 3);
                break;
            }

            default:
                HandleTrap(0);
                break;
        }
    }

    private bool EvaluateCond(int t21, int t20)
    {
        if (t21 == 1) return t20 == 1; // 11=uncond, 1T&10=never
        if (t21 == 0) return _cmpFlag == t20;
        return _ovfFlag == t20;
    }

    // ─── Data segment helpers (MMU off: use DS for LOAD/STORE) ───

    private int[] MmuAccess(long addr, AccessType access)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(addr, access, _ptbr, _mode);
            return _memory.ReadWordPhys(seg, physOff);
        }
        else
        {
            return _memory.ReadWordPhys(_ds, (int)addr);
        }
    }

    private void MmuWrite(long addr, int[] data)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(addr, AccessType.Write, _ptbr, _mode);
            _memory.WriteWordPhys(seg, physOff, data);
        }
        else
        {
            _memory.WriteWordPhys(_ds, (int)addr, data);
        }
    }

    private int[] FetchWord(long vaddr)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(vaddr, AccessType.Execute, _ptbr, _mode);
            return _memory.ReadWordPhys(seg, physOff);
        }
        else
        {
            return _memory.ReadWordPhys(_cs, (int)vaddr);
        }
    }

    private void ExecuteLoad(int rdReg, int baseReg, int idxReg, sbyte[] word)
    {
        int imm1Trit = word[7];
        int imm7 = (int)TritMath.ExtractField(word, 0, 7);
        int scale = imm1Trit switch { -1 => 1, 0 => 3, 1 => 9, _ => 1 };
        long addr = ReadReg(baseReg) + ReadReg(idxReg) * scale + imm7;
        try
        {
            int[] trytes = MmuAccess(addr, AccessType.Read);
            WriteReg(rdReg, TrytesToLong(trytes));
        }
        catch (PageFaultException)
        {
            _far = addr;
            HandleTrap(1);  // Page Fault
        }
    }

    private void ExecuteStore(int srcReg, int baseReg, int idxReg, sbyte[] word)
    {
        int imm1Trit = word[7];
        int imm7 = (int)TritMath.ExtractField(word, 0, 7);
        int scale = imm1Trit switch { -1 => 1, 0 => 3, 1 => 9, _ => 1 };
        long addr = ReadReg(baseReg) + ReadReg(idxReg) * scale + imm7;
        int[] trytes = LongToTrytes(ReadReg(srcReg));
        try
        {
            MmuWrite(addr, trytes);
        }
        catch (PageFaultException)
        {
            _far = addr;
            HandleTrap(1);  // Page Fault
        }
    }

    // ─── Tryte (1 tryte) memory access helpers ────────────────

    private int MmuAccessTryte(long addr, AccessType access)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(addr, access, _ptbr, _mode);
            return _memory.ReadPhys(seg, physOff);
        }
        else
        {
            return _memory.ReadPhys(_ds, (int)addr);
        }
    }

    private void MmuWriteTryte(long addr, int val)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(addr, AccessType.Write, _ptbr, _mode);
            _memory.WritePhys(seg, physOff, val);
        }
        else
        {
            _memory.WritePhys(_ds, (int)addr, val);
        }
    }

    // ─── Bitryte (2 tryte) memory access helpers ──────────────

    private (int low, int high) MmuAccessBitryte(long addr, AccessType access)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(addr, access, _ptbr, _mode);
            return _memory.ReadBitrytePhys(seg, physOff);
        }
        else
        {
            // MMU off: DS segment, consecutive trytes
            int low = _memory.ReadPhys(_ds, (int)addr);
            int high = _memory.ReadPhys(_ds, (int)addr + 1);
            return (low, high);
        }
    }

    private void MmuWriteBitryte(long addr, int low, int high)
    {
        if (_mmuOn)
        {
            var (seg, physOff) = _mmu.Translate(addr, AccessType.Write, _ptbr, _mode);
            _memory.WriteBitrytePhys(seg, physOff, low, high);
        }
        else
        {
            // MMU off: DS segment, consecutive trytes
            _memory.WritePhys(_ds, (int)addr, low);
            _memory.WritePhys(_ds, (int)addr + 1, high);
        }
    }

    // ─── Tryte extraction/assembly helpers ────────────────────

    /// <summary>Extract lower 9 trits (1 tryte) of a long value.</summary>
    private static int LongToTrytePartial(long val)
    {
        int t = (int)(val % 19683);  // 3^9
        if (t > 9841) t -= 19683;
        else if (t < -9841) t += 19683;
        return t;
    }

    /// <summary>Extract lower 18 trits (2 tryte = bitryte) into (low, high).</summary>
    private static (int low, int high) LongToBitryte(long val)
    {
        int low = (int)(val % 19683);
        if (low > 9841) low -= 19683;
        else if (low < -9841) low += 19683;

        long rest = val / 19683;
        int high = (int)(rest % 19683);
        if (high > 9841) high -= 19683;
        else if (high < -9841) high += 19683;

        return (low, high);
    }

    /// <summary>Assemble 2 tryte into a bitryte value (18 trits as long).</summary>
    private static long BitryteToLong(int low, int high)
        => (long)low + (long)high * 19683;

    // ─── New instruction handlers ────────────────────────────

    private void ExecuteLoadT(int rdReg, int baseReg, int idxReg, sbyte[] word)
    {
        int imm1Trit = word[7];
        int imm7 = (int)TritMath.ExtractField(word, 0, 7);
        int scale = imm1Trit switch { -1 => 1, 0 => 3, 1 => 9, _ => 1 };
        long addr = ReadReg(baseReg) + ReadReg(idxReg) * scale + imm7;
        try
        {
            int tryteVal = MmuAccessTryte(addr, AccessType.Read);
            WriteReg(rdReg, tryteVal);  // value already in tryte range, fits in word
        }
        catch (PageFaultException)
        {
            _far = addr;
            HandleTrap(1);
        }
    }

    private void ExecuteStoreT(int srcReg, int baseReg, int idxReg, sbyte[] word)
    {
        int imm1Trit = word[7];
        int imm7 = (int)TritMath.ExtractField(word, 0, 7);
        int scale = imm1Trit switch { -1 => 1, 0 => 3, 1 => 9, _ => 1 };
        long addr = ReadReg(baseReg) + ReadReg(idxReg) * scale + imm7;
        int val = LongToTrytePartial(ReadReg(srcReg));
        try
        {
            MmuWriteTryte(addr, val);
        }
        catch (PageFaultException)
        {
            _far = addr;
            HandleTrap(1);
        }
    }

    private void ExecuteLoadB(int rdReg, int baseReg, int idxReg, sbyte[] word)
    {
        int imm1Trit = word[7];
        int imm7 = (int)TritMath.ExtractField(word, 0, 7);
        int scale = imm1Trit switch { -1 => 1, 0 => 3, 1 => 9, _ => 1 };
        long addr = ReadReg(baseReg) + ReadReg(idxReg) * scale + imm7;
        try
        {
            var (low, high) = MmuAccessBitryte(addr, AccessType.Read);
            WriteReg(rdReg, BitryteToLong(low, high));
        }
        catch (PageFaultException)
        {
            _far = addr;
            HandleTrap(1);
        }
    }

    private void ExecuteStoreB(int srcReg, int baseReg, int idxReg, sbyte[] word)
    {
        int imm1Trit = word[7];
        int imm7 = (int)TritMath.ExtractField(word, 0, 7);
        int scale = imm1Trit switch { -1 => 1, 0 => 3, 1 => 9, _ => 1 };
        long addr = ReadReg(baseReg) + ReadReg(idxReg) * scale + imm7;
        var (low, high) = LongToBitryte(ReadReg(srcReg));
        try
        {
            MmuWriteBitryte(addr, low, high);
        }
        catch (PageFaultException)
        {
            _far = addr;
            HandleTrap(1);
        }
    }

    private void HandleTrap(int trapNum)
    {
        long sp = ReadReg(-40);
        // Сохраняем PC и PSW на стеке
        int[] pcTrytes = LongToTrytes(_pc);
        int[] pswTrytes = LongToTrytes(PackPsw());
        sp -= 3;
        WriteReg(-40, sp);
        MmuWrite(sp, pswTrytes);
        sp -= 3;
        WriteReg(-40, sp);
        MmuWrite(sp, pcTrytes);
        // Переключаемся в S-mode
        _mode = 0;
        // Переходим к вектору прерывания
        // Если MMU включён — ядро настроило identity map для векторов
        _pc = trapNum * 3;
    }

    private void HandleIret()
    {
        long sp = ReadReg(-40);
        // Восстанавливаем PC
        int[] pcData = MmuAccess(sp, AccessType.Read);
        _pc = TrytesToLong(pcData);
        sp += 3;
        // Восстанавливаем PSW
        int[] pswData = MmuAccess(sp, AccessType.Read);
        UnpackPsw(TrytesToLong(pswData));
        sp += 3;
        WriteReg(-40, sp);
    }

    private long PackPsw()
    {
        long psw = 0;
        if (_cmpFlag == -1) psw = psw * 3 + 2;  // T → 2
        else psw = psw * 3 + (_cmpFlag == 1 ? 1 : 0);
        if (_ovfFlag == -1) psw = psw * 3 + 2;
        else psw = psw * 3 + (_ovfFlag == 1 ? 1 : 0);
        psw = psw * 3 + (_mode == 1 ? 1 : 0);  // mode
        return psw;
    }

    private void UnpackPsw(long psw)
    {
        _mode = (int)(psw % 3); psw /= 3;
        if (_mode == 2) _mode = -1;
        _ovfFlag = (int)(psw % 3); psw /= 3;
        if (_ovfFlag == 2) _ovfFlag = -1;
        _cmpFlag = (int)(psw % 3);
        if (_cmpFlag == 2) _cmpFlag = -1;
    }

    // Bitwise helpers
    private static long BitwiseAnd(long a, long b)
    {
        long r = 0;
        for (int i = 0; i < 27; i++)
        {
            int ta = (int)(a % 3);
            int tb = (int)(b % 3);
            a /= 3; b /= 3;
            if (ta == 2) ta = -1; if (ta == -2) ta = 1;
            if (tb == 2) tb = -1; if (tb == -2) tb = 1;
            int tr = Math.Min(ta, tb);
            if (tr < 0) tr += 3;
            r += (long)tr * (long)BigInteger.Pow(3, i);
        }
        return r;
    }

    private static long BitwiseOr(long a, long b)
    {
        long r = 0;
        for (int i = 0; i < 27; i++)
        {
            int ta = (int)(a % 3);
            int tb = (int)(b % 3);
            a /= 3; b /= 3;
            if (ta == 2) ta = -1; if (ta == -2) ta = 1;
            if (tb == 2) tb = -1; if (tb == -2) tb = 1;
            int tr = Math.Max(ta, tb);
            if (tr < 0) tr += 3;
            r += (long)tr * (long)BigInteger.Pow(3, i);
        }
        return r;
    }

    private static long BitwiseNot(long a)
    {
        long r = 0;
        for (int i = 0; i < 27; i++)
        {
            int ta = (int)(a % 3);
            a /= 3;
            if (ta == 2) ta = -1; if (ta == -2) ta = 1;
            int tr = (ta + 1) % 3;
            if (tr < 0) tr += 3;
            if (tr == 2) tr = 0; else if (tr == 0) tr = -1;
            r += (long)tr * (long)BigInteger.Pow(3, i);
        }
        return r;
    }

    private static long ShiftLeft(long v, int s) => v * (long)BigInteger.Pow(3, s);
    private static long ShiftRight(long v, int s) => v >= 0
        ? v / (long)BigInteger.Pow(3, s)
        : (v - (long)BigInteger.Pow(3, s) + 1) / (long)BigInteger.Pow(3, s);

    private static long RotateLeft(long v, int s)
    {
        s %= 27;
        if (s == 0) return v;
        long low = v % (long)BigInteger.Pow(3, 27 - s);
        long high = v / (long)BigInteger.Pow(3, 27 - s);
        return low * (long)BigInteger.Pow(3, s) + high;
    }

    private static long ExtractFieldLong(long val, int pos, int size)
    {
        if (size <= 0) return 0;
        long d = (long)BigInteger.Pow(3, pos);
        return (val / d) % (long)BigInteger.Pow(3, size) - ((long)BigInteger.Pow(3, size) - 1) / 2;
    }

    private static long InsertField(long target, long source, int pos, int size)
    {
        if (size <= 0) return target;
        long d = (long)BigInteger.Pow(3, pos);
        long mask = (long)BigInteger.Pow(3, size) - 1;
        long cleared = target - ((target / d) % (mask + 1)) * d;
        long srcField = (source + (mask / 2)) % (mask + 1);
        if (srcField < 0) srcField += (mask + 1);
        return cleared + srcField * d;
    }

    // ─── tfloat (18 trits, 5 exp + 13 mant) ─────────────────
    // Оба поля — уравновешенные (balanced).
    //   exp: 5 trits, ∈ [-40, +40]
    //   mant: 13 trits, ∈ [-797161, +797161]
    //
    // Формула (Bias = 20):
    //   Норм (exp ≠ 0):  value = (h + mant·3⁻¹³) · 3^(|exp| − 20)
    //                     h = sign(exp)  (скрытый трит)
    //   Денорм (exp = 0): value = (h + mant·3⁻¹³) · 3^(1 − 20)
    //                     h = sign(mant)
    //
    // Округление F2I = truncation toward zero.
    private const long TfM13    = 1594323;   // 3¹³
    private const long TfMantB  = 797161;    // (3¹³−1)/2  — макс |mant|
    private const long TfMantBN = 797162;    // 3¹³ − MantB  — мин |full| для норм
    private const long TfMantBD = 1594324;   // 3¹³ + 1     — мин |full| для денорм
    private const long TfMantMX = 2391484;   // 3¹³ + MantB — макс |full|
    private const int  TfExpB   = 40;        // (3⁵−1)/2
    private const int  TfBias   = 20;        // bias = (1+39)/2 = 20

    private static long FloatAdd(long a, long b) => DoubleToFloat(FloatToDouble(a) + FloatToDouble(b));
    private static long FloatMul(long a, long b) => DoubleToFloat(FloatToDouble(a) * FloatToDouble(b));
    private static long FloatToInt(long f)
    {
        var (exp, mant, _) = DecomposeTfloat(f);
        if (Math.Abs(exp) == TfExpMax)
            return mant == 0 ? (exp > 0 ? long.MaxValue : long.MinValue) : 0;
        return (long)FloatToDouble(f);  // truncation toward zero
    }
    private static long IntToFloat(long i) => DoubleToFloat(i);

    private const int TfExpMax = 40;  // крайнее значение экспоненты — для спецзначений

    private static (int exp, long mant, int hidden) DecomposeTfloat(long f)
    {
        if (f == 0) return (0, 0, 0);
        long bias = (long)BigInteger.Pow(3, 18) / 2;
        long biased = f + bias;
        long m = biased % TfM13; biased /= TfM13;
        long e = biased % 243; // 3⁵
        m -= TfMantB; e -= TfExpB;
        int ex = (int)e;
        int h = 0;
        if (ex != 0)      h = ex > 0 ? 1 : -1;
        else if (m > 0)   h = 1;
        else if (m < 0)   h = -1;
        return (ex, m, h);
    }

    private static long PackTfloat(int e, long m)
    {
        long bias = (long)BigInteger.Pow(3, 18) / 2;
        return (m + TfMantB) + TfM13 * (e + TfExpB) - bias;
    }

    private static double FloatToDouble(long f)
    {
        var (exp, mant, hidden) = DecomposeTfloat(f);

        // Спецзначения: крайняя экспонента ±40
        if (Math.Abs(exp) == TfExpMax)
        {
            if (mant == 0) return exp > 0 ? double.PositiveInfinity : double.NegativeInfinity;
            return double.NaN;
        }

        if (exp == 0 && mant == 0) return 0;
        double frac = (double)(hidden * TfM13 + mant) / TfM13;
        double pow = Math.Pow(3.0, exp != 0 ? Math.Abs(exp) - TfBias : 1 - TfBias);
        return frac * pow;
    }

    // Bias + mant_trits = 20 + 13 = 33 — степень для денормализации
    private const int TfFullExp = 33;

    private static long DoubleToFloat(double d)
    {
        if (double.IsNaN(d))  return PackTfloat(TfExpMax, 1);   // → NaN
        if (double.IsPositiveInfinity(d)) return PackTfloat(TfExpMax, 0);   // → +∞
        if (double.IsNegativeInfinity(d)) return PackTfloat(-TfExpMax, 0);  // → −∞
        if (d == 0) return 0;

        double abs = Math.Abs(d);

        // ── Denormalized (exp = 0) ──
        // full = abs · 3^33 ∈ [TfMantBD, TfMantMX]
        double fullD = abs * Math.Pow(3.0, TfFullExp);
        if (fullD >= TfMantBD && fullD <= TfMantMX)
        {
            long m = (long)fullD - TfM13;
            return PackTfloat(0, d > 0 ? m : -m);
        }
        if (fullD < TfMantBD) return 0; // underflow

        // ── Normalized ──
        int absExp = (int)Math.Round(TfFullExp - Math.Log(TfM13 / Math.Max(abs, 1e-300), 3.0));
        if (absExp < 1) absExp = 1;
        if (absExp >= TfExpMax) absExp = TfExpMax - 1; // max finite = 39

        double full = abs * Math.Pow(3.0, TfFullExp - absExp);
        while (full > TfMantMX && absExp < TfExpMax - 1) { full /= 3; absExp++; }
        while (full < TfMantBN && absExp > 1) { full *= 3; absExp--; }

        // Overflow → +∞/-∞
        if (full > TfMantMX) return PackTfloat(d > 0 ? TfExpMax : -TfExpMax, 0);
        if (full < TfMantBN) return 0; // underflow

        long mant = (long)full - TfM13;
        if (mant < -TfMantB) mant = -TfMantB;
        if (mant > TfMantB)  mant = TfMantB;

        return PackTfloat(d > 0 ? absExp : -absExp, mant);
    }

    // Value <-> tryte conversion
    private static int[] LongToTrytes(long val)
    {
        long biased = val + (long)BigInteger.Pow(3, 27) / 2;
        var t = new int[3];
        for (int i = 0; i < 3; i++) { t[i] = (int)(biased % 19683) - TritMath.TryteMax; biased /= 19683; }
        return t;
    }

    private static long TrytesToLong(int[] t)
    {
        long val = 0;
        for (int i = 2; i >= 0; i--) val = val * 19683 + (t[i] + TritMath.TryteMax);
        return val - (long)BigInteger.Pow(3, 27) / 2;
    }

    public string DumpState()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"PC={_pc} CMP={_cmpFlag} OVF={_ovfFlag} MODE={_mode} MMU={_mmuOn} HALT={_halted} IC={_instrCount}");
        sb.AppendLine($"SP={ReadReg(-40)} PTBR={_ptbr} SCR={ReadReg(-33)}");
        return sb.ToString();
    }
}
