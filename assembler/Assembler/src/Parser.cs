namespace Assembler;

public class Parser
{
    private readonly List<Token> _tokens;
    private int _pos;
    private int _currentAddr; // tryte address for current instruction

    // Opcode mapping
    private static readonly Dictionary<string, int> OpcodeMap = new()
    {
        { "MOV", 0 }, { "LOAD", 1 }, { "STORE", 2 },
        { "LOADT", -1 }, { "STORET", -2 }, { "LOADB", -3 }, { "STOREB", -4 },
        { "ADD", 3 }, { "SUB", 4 }, { "MUL", 5 },
        { "AND", 6 }, { "OR", 7 }, { "NOT", 8 }, { "NEG", 9 },
        { "MUX", 10 }, { "CMP", 11 }, { "B", 12 }, { "CALL", 13 },
        { "RET", 14 }, { "TRAP", 15 }, { "SET", 16 },
        { "SHL", 17 }, { "SHR", 18 }, { "ROTL", 19 },
        { "EXT", 20 }, { "INS", 21 },
        { "FADD", 22 }, { "FMUL", 23 }, { "F2I", 24 }, { "I2F", 25 },
        { "CMPR", 26 },
        { "PUSH", 27 }, { "POP", 28 },
        { "IRET", 29 },
    };

    private static readonly HashSet<string> ZeroArg = new() { "RET", "IRET" };
    private static readonly HashSet<string> OneArg = new() { "PUSH", "POP" };
    private static readonly HashSet<string> TwoArg = new() { "MOV", "CMP", "NOT", "NEG", "F2I", "I2F" };
    private static readonly HashSet<string> ThreeArg = new() { "ADD", "SUB", "MUL", "AND", "OR", "SHL", "SHR", "ROTL", "FADD", "FMUL" };
    private static readonly HashSet<string> FourArg = new() { "MUX", "EXT", "INS" };
    private static readonly HashSet<string> ThreeArgCmp = new() { "CMPR" };
    private static readonly HashSet<string> LoadStore = new() { "LOAD", "STORE", "LOADT", "STORET", "LOADB", "STOREB" };
    private static readonly HashSet<string> Branch = new() { "B", "CALL", "TRAP" };
    private static readonly HashSet<string> SetInstr = new() { "SET" };

    private static readonly Dictionary<string, Func<long, DirectiveNode>> DirectiveMap = new()
    {
        { ".word", v => new WordDirective(v) },
        { ".tryte", v => new TryteDirective(v) },
        { ".bitryte", v => new BitryteDirective(v) },
    };

    // ─── Register name → number ─────────────────────────────────

    private static readonly Dictionary<string, int> NamedRegs = new()
    {
        { "sp", -40 }, { "psw", -39 }, { "zr", -38 },
        { "gp", -37 }, { "tp", -36 }, { "irq", -35 }, { "irm", -34 },
    };

    public Parser(List<Token> tokens)
    {
        _tokens = tokens;
    }

    // ─── First pass: collect labels ─────────────────────────────

    public SymbolTable FirstPass()
    {
        var syms = new SymbolTable();
        _pos = 0;
        _currentAddr = 0;

        while (_pos < _tokens.Count)
        {
            var tok = Peek();
            switch (tok.Type)
            {
                case TokenType.LabelDef:
                    syms.DefineLabel(tok.Value, _currentAddr);
                    Advance();
                    break;

                case TokenType.Mnemonic:
                    string mnem = tok.Value;
                    if (ZeroArg.Contains(mnem))
                        _currentAddr += 3; // one word
                    else if (OneArg.Contains(mnem))
                        _currentAddr += 3;
                    else if (TwoArg.Contains(mnem))
                        _currentAddr += 3;
                    else if (ThreeArg.Contains(mnem))
                        _currentAddr += 3;
                    else if (ThreeArgCmp.Contains(mnem))
                        _currentAddr += 3;
                    else if (FourArg.Contains(mnem))
                        _currentAddr += 3;
                    else if (LoadStore.Contains(mnem))
                        _currentAddr += 3;
                    else if (Branch.Contains(mnem))
                        _currentAddr += 3;
                    else if (SetInstr.Contains(mnem))
                        _currentAddr += 3;
                    else
                        _currentAddr += 3;

                    // Skip rest of line (skip to Newline or EndOfFile)
                    SkipToLineEnd();
                    break;

                case TokenType.Directive:
                    string dir = tok.Value;
                    int size = dir switch
                    {
                        ".word" or ".tdouble" => 3,
                        ".bitryte" or ".tfloat" => 2,
                        ".tryte" or ".third" => 1,
                        _ => 3
                    };
                    _currentAddr += size;
                    SkipToLineEnd();
                    break;

                case TokenType.Newline:
                    Advance();
                    break;

                case TokenType.EndOfFile:
                    Advance();
                    break;

                default:
                    Advance();
                    break;
            }
        }

        return syms;
    }

    // ─── Second pass: parse AST ─────────────────────────────────

    public List<AstNode> SecondPass(SymbolTable syms)
    {
        var nodes = new List<AstNode>();
        _pos = 0;
        _currentAddr = 0;

        while (_pos < _tokens.Count)
        {
            var tok = Peek();
            switch (tok.Type)
            {
                case TokenType.LabelDef:
                    nodes.Add(new LabelDefinitionNode(tok.Value));
                    Advance();
                    break;

                case TokenType.Mnemonic:
                    var node = ParseInstruction(syms);
                    if (node != null)
                        nodes.Add(node);
                    _currentAddr += 3;
                    break;

                case TokenType.Directive:
                    var dirNode = ParseDirective();
                    if (dirNode != null)
                    {
                        nodes.Add(dirNode);
                        _currentAddr += dirNode.SizeTrytes;
                    }
                    break;

                case TokenType.Newline:
                    Advance();
                    break;

                case TokenType.EndOfFile:
                    Advance();
                    break;

                default:
                    SkipToLineEnd();
                    break;
            }
        }

        return nodes;
    }

    // ─── Parse one instruction ──────────────────────────────────

    private InstructionNode? ParseInstruction(SymbolTable syms)
    {
        var tok = Expect(TokenType.Mnemonic);
        string mnem = tok.Value;
        if (!OpcodeMap.TryGetValue(mnem, out int opcode))
            return null;

        // Check for cond suffix after mnemonic
        string? condSuffix = null;
        if (PeekType() == TokenType.CondSuffix)
        {
            condSuffix = Advance().Value;
        }

        int? rd = null, rs1 = null, rs2 = null, rs3 = null;
        int? imm = null;
        int? loadScale = null;
        int? loadOffset = null;
        string? labelRef = null;

        if (ZeroArg.Contains(mnem))
        {
            // No operands
        }
        else if (OneArg.Contains(mnem))
        {
            // PUSH Rs1, POP Rd — syntax: "PUSH R5", no comma
            var reg = Expect(TokenType.Register);
            if (mnem == "POP")
                rd = ParseRegister(reg);
            else
                rs1 = ParseRegister(reg);
        }
        else if (LoadStore.Contains(mnem))
        {
            // LOAD Rd, [addr]   or   STORE Rs3, [addr]
            var regTok = Expect(TokenType.Register);
            if (mnem == "LOAD" || mnem == "LOADT" || mnem == "LOADB")
                rd = ParseRegister(regTok);
            else
                rs3 = ParseRegister(regTok);

            Expect(TokenType.Comma);
            Expect(TokenType.LBracket);

            var baseReg = Expect(TokenType.Register);
            rs1 = ParseRegister(baseReg);

            // Check for optional + Rs2 [* scale] [+ offset] or + constant
            if (PeekType() == TokenType.Plus)
            {
                Advance(); // +

                // [Rs1 + constant] — shorthand for [Rs1 + zr + constant]
                if (PeekType() == TokenType.Number)
                {
                    var numTok = Advance();
                    int offset = (int)TritMath.ParseNumber(numTok.Value);
                    if (offset < -1093 || offset > 1093)
                        throw new FormatException($"LOAD/STORE offset must be in [-1093..+1093], got {offset}");
                    rs2 = -38; // zr
                    loadScale = 1;
                    loadOffset = offset;
                }
                else
                {
                    var idxReg = Expect(TokenType.Register);
                    rs2 = ParseRegister(idxReg);

                    // Check for * scale
                    if (PeekType() == TokenType.Star)
                    {
                        Advance(); // *
                        var scaleTok = Expect(TokenType.Number);
                        int scale = (int)TritMath.ParseNumber(scaleTok.Value);
                        if (scale != 1 && scale != 3 && scale != 9)
                            throw new FormatException($"LOAD/STORE scale must be 1, 3, or 9; got {scale}");

                        Expect(TokenType.Plus);
                        var offTok = Expect(TokenType.Number);
                        int offset = (int)TritMath.ParseNumber(offTok.Value);
                        if (offset < -1093 || offset > 1093)
                            throw new FormatException($"LOAD/STORE offset must be in [-1093..+1093], got {offset}");

                        loadScale = scale;
                        loadOffset = offset;
                    }
                    else
                    {
                        // [Rs1 + Rs2] form: ×1, no offset
                        loadScale = 1;
                        loadOffset = 0;
                    }
                }
            }
            else
            {
                // Simple [Rs1] form
                rs2 = -38; // zr
                loadScale = 1;
                loadOffset = 0;
            }

            Expect(TokenType.RBracket);

            // Encode Imm7 + Imm1 into 8-trit field
            // Imm1 trit at pos 7: T=×1(-1), 0=×3(0), 1=×9(+1)
            int s = loadScale ?? 1;
            int imm1Trit = s switch { 1 => -1, 3 => 0, 9 => 1, _ => -1 };
            int imm7 = loadOffset ?? 0;
            imm = imm7 + imm1Trit * 2187; // 3^7 = 2187
        }
        else if (TwoArg.Contains(mnem))
        {
            var reg1 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg2 = Expect(TokenType.Register);

            if (mnem == "CMP")
            {
                rs1 = ParseRegister(reg1);
                rs2 = ParseRegister(reg2);
            }
            else if (mnem == "MOV")
            {
                rd = ParseRegister(reg1);
                rs1 = ParseRegister(reg2);
            }
            else // NOT, NEG, F2I, I2F
            {
                rd = ParseRegister(reg1);
                rs1 = ParseRegister(reg2);
            }
        }
        else if (ThreeArg.Contains(mnem))
        {
            var reg1 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg2 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg3 = Expect(TokenType.Register);

            rd = ParseRegister(reg1);
            rs1 = ParseRegister(reg2);
            rs2 = ParseRegister(reg3);
        }
        else if (ThreeArgCmp.Contains(mnem))
        {
            var reg1 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg2 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg3 = Expect(TokenType.Register);

            rs1 = ParseRegister(reg1);
            rs2 = ParseRegister(reg2);
            rs3 = ParseRegister(reg3);
        }
        else if (FourArg.Contains(mnem))
        {
            var reg1 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg2 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg3 = Expect(TokenType.Register);
            Expect(TokenType.Comma);
            var reg4 = Expect(TokenType.Register);

            rd = ParseRegister(reg1);
            rs1 = ParseRegister(reg2);
            rs2 = ParseRegister(reg3);
            rs3 = ParseRegister(reg4);
        }
        else if (Branch.Contains(mnem))
        {
            // B, CALL: imm5 or label
            if (PeekType() == TokenType.Number)
            {
                var numTok = Advance();
                imm = (int)TritMath.ParseNumber(numTok.Value);
            }
            else if (PeekType() == TokenType.LabelRef)
            {
                var lblTok = Advance();
                labelRef = lblTok.Value;
                // Resolve if possible
                if (syms.TryGetAddress(lblTok.Value, out int targetAddr))
                {
                    imm = ResolveBranch(targetAddr);
                }
                else
                {
                    syms.AddUnresolved(new InstructionNode(
                        opcode, Encoder.GetCondTrits(condSuffix),
                        null, null, null, null, 0, lblTok.Value), lblTok.Value);
                    // placeholder, will be resolved later
                    imm = 0;
                }
            }
        }
        else if (SetInstr.Contains(mnem))
        {
            var reg = Expect(TokenType.Register);
            rs1 = ParseRegister(reg);
            Expect(TokenType.Comma);
            if (PeekType() == TokenType.Number)
            {
                var numTok = Advance();
                imm = (int)TritMath.ParseNumber(numTok.Value);
            }
            else if (PeekType() == TokenType.LabelRef)
            {
                var lblTok = Advance();
                if (syms.TryGetAddress(lblTok.Value, out int targetAddr))
                    imm = targetAddr - (_currentAddr + 3);
                else
                {
                    labelRef = lblTok.Value;
                    imm = 0; // placeholder, resolved at encode
                }
            }
            else
                throw new FormatException($"Expected number or label after SET at {Peek().Line}:{Peek().Col}");
        }
        else
        {
            // Skip to end of line for unknown mnemonics
            SkipToLineEnd();
            return null;
        }

        SkipToLineEnd();
        return new InstructionNode(
            opcode,
            Encoder.GetCondTrits(condSuffix),
            rd, rs1, rs2, rs3,
            imm,
            labelRef
        )
        {
            LoadStoreScale = loadScale,
            LoadStoreOffset = loadOffset,
        };
    }

    // ─── Parse one directive ─────────────────────────────────────

    private static readonly CharTable CharMap = new();

    private DirectiveNode? ParseDirective()
    {
        var tok = Expect(TokenType.Directive);
        string dir = tok.Value;

        // .char — single character ("A" or number)
        if (dir == ".char")
        {
            int cp = ParseCharArg();
            SkipToLineEnd();
            return new CharDirective(cp);
        }

        // .string — "text" → array of characters
        if (dir == ".string")
        {
            var strTok = Expect(TokenType.String);
            SkipToLineEnd();
            int[] cps = new int[strTok.Value.Length];
            for (int i = 0; i < cps.Length; i++)
                cps[i] = strTok.Value[i];
            return new StringDirective(cps);
        }

        // Numeric directives (.word, .tryte, .bitryte, .third, .tfloat, .tdouble)
        if (!DirectiveMap.TryGetValue(dir, out var factory))
        {
            SkipToLineEnd();
            return null;
        }

        var numTok = Expect(TokenType.Number);
        long val = TritMath.ParseNumber(numTok.Value);
        SkipToLineEnd();
        return factory(val);
    }

    private int ParseCharArg()
    {
        if (PeekType() == TokenType.String)
        {
            string s = Advance().Value;
            if (s.Length != 1)
                throw new FormatException($".char expects a single character, got \"{s}\"");
            return s[0];
        }
        if (PeekType() == TokenType.Number)
        {
            var numTok = Advance();
            return (int)TritMath.ParseNumber(numTok.Value);
        }
        throw new FormatException($"Expected character or number after .char at {Peek().Line}:{Peek().Col}");
    }

    // ─── Branch resolution ──────────────────────────────────────

    private int ResolveBranch(int targetAddr)
    {
        // B: PC += 1 + imm5 (PC in words, each = 3 trytes)
        // current PC (tryte) = _currentAddr
        // PC after fetch = _currentAddr + 3
        // targetAddr = _currentAddr + (1 + imm5) * 3
        // imm5 = (targetAddr - _currentAddr) / 3 - 1
        int delta = targetAddr - (_currentAddr + 3);
        // delta is in trytes; imm5 must be in words
        // Wait, let me re-examine:
        // The instruction says "PC += 1 + imm5" where PC is in words
        // PC (words) = PC_trytes / 3
        // After fetch: PC_word += 1 (next word)
        // Then: PC_word += imm5 
        // So: target_word = (current_tryte / 3) + 1 + imm5
        // Try form: target_tryte = current_tryte + (1 + imm5) * 3
        // So: imm5 = (target_tryte - current_tryte) / 3 - 1
        
        if (delta % 3 != 0)
            throw new FormatException($"Branch target misaligned: target {targetAddr}, current {_currentAddr}");
        return delta / 3;
    }

    public void ResolvePending(SymbolTable syms, List<AstNode> nodes)
    {
        foreach (var (instr, label) in syms.Unresolved)
        {
            int targetAddr = syms.GetAddress(label);
            // Find the InstructionNode in nodes list and update its Imm
            // Actually, since we already created the node, we need to find it.
            // Better approach: resolve during second pass.
        }
    }

    // ─── Helpers ─────────────────────────────────────────────────

    private int ParseRegister(Token t)
    {
        if (NamedRegs.TryGetValue(t.Value, out int named))
            return named;

        string val = t.Value;

        // R-prefix: R-40..R40
        if (val[0] == 'R')
        {
            string numStr = val[1..];
            return int.Parse(numStr, System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture);
        }

        // Temporary alias: t0..t5 → R35..R40
        if (val[0] == 't')
        {
            int n = int.Parse(val[1..]);
            return 35 + n;
        }

        // Callee-saved alias: s0..s34 → R-22..R12
        if (val[0] == 's')
        {
            int n = int.Parse(val[1..]);
            return -22 + n;
        }

        // Caller-saved alias: a0..a21 → R13..R34
        if (val[0] == 'a')
        {
            int n = int.Parse(val[1..]);
            return 13 + n;
        }

        throw new FormatException($"Unknown register '{val}' at {t.Line}:{t.Col}");
    }

    private Token Peek() => _pos < _tokens.Count ? _tokens[_pos] : Eof();
    private TokenType PeekType() => Peek().Type;
    private Token Advance() => _pos < _tokens.Count ? _tokens[_pos++] : Eof();
    private static Token Eof() => new(TokenType.EndOfFile, "", 0, 0);

    private Token Expect(TokenType type)
    {
        var tok = Peek();
        if (tok.Type != type)
            throw new FormatException($"Expected {type} at {tok.Line}:{tok.Col}, got {tok.Type}('{tok.Value}')");
        return Advance();
    }

    private void SkipToLineEnd()
    {
        while (_pos < _tokens.Count && PeekType() != TokenType.Newline && PeekType() != TokenType.EndOfFile)
            Advance();
    }
}
