using System.Globalization;

namespace Assembler;

public class Lexer
{
    private readonly string _source;
    private int _pos;
    private int _line = 1;
    private int _col = 1;
    private readonly Queue<Token> _pending = new();

    private static readonly HashSet<string> Mnemonics = new()
    {
        "MOV", "LOAD", "STORE", "LOADT", "STORET", "LOADB", "STOREB",
        "ADD", "SUB", "MUL",
        "AND", "OR", "NOT", "NEG", "MUX",
        "CMP", "B", "CALL", "RET", "TRAP", "SET",
        "SHL", "SHR", "ROTL", "EXT", "INS",
        "FADD", "FMUL", "F2I", "I2F", "CMPR",
        "PUSH", "POP",
        "IRET",
    };

    private static readonly HashSet<string> Directives = new()
    {
        ".word", ".tryte", ".bitryte",
        ".third", ".tfloat", ".tdouble",
        ".char", ".string",
    };

    private static readonly HashSet<string> NamedRegisters = new()
    {
        "sp", "zr", "gp", "tp", "irq", "irm", "psw",
        "cs", "ds",
    };

    private static readonly HashSet<string> CondSuffixSet = new()
    {
        ".LT", ".EQ", ".GT", ".NOP", ".OLT", ".OEQ", ".OGT",
    };

    public Lexer(string source) { _source = source; }

    public List<Token> Tokenize()
    {
        var tokens = new List<Token>();
        while (true)
        {
            var t = NextToken();
            tokens.Add(t);
            if (t.Type == TokenType.EndOfFile) break;
        }
        return tokens;
    }

    private Token NextToken()
    {
        // Drain pending queue first
        if (_pending.Count > 0)
            return _pending.Dequeue();

        SkipWhitespaceAndComments();
        if (_pos >= _source.Length) return Eof();

        char c = Peek();

        // Newline
        if (c == '\n') { Advance(); return Tk(TokenType.Newline, "\n"); }

        // Single-char tokens
        switch (c)
        {
            case ',': Advance(); return Tk(TokenType.Comma, ",");
            case '+': Advance(); return Tk(TokenType.Plus, "+");
            case '*': Advance(); return Tk(TokenType.Star, "*");
            case '[': Advance(); return Tk(TokenType.LBracket, "[");
            case ']': Advance(); return Tk(TokenType.RBracket, "]");
        }

        // Number literal (starts with digit, or sign + digit)
        if (char.IsDigit(c) || ((c == '-' || c == '+') && _pos + 1 < _source.Length && char.IsDigit(_source[_pos + 1])))
            return Tk(TokenType.Number, ReadBalancedNumber());

        // String literal
        if (c == '"')
            return ReadString();

        // Word
        if (IsIdentStart(c))
            return ReadWordOrSpecial();

        // Fallback: skip unknown char
        Advance();
        return NextToken();
    }

    private Token ReadWordOrSpecial()
    {
        int sl = _line, sc = _col;
        string word = ReadIdent();

        // Label definition: word + colon
        if (Peek() == ':')
        {
            Advance();
            return new Token(TokenType.LabelDef, word, sl, sc);
        }

        // Check for mnemonic + optional cond suffix (e.g. "B.LT")
        int dotIdx = word.LastIndexOf('.');
        if (dotIdx >= 0)
        {
            string prefix = word[..dotIdx];
            string suffix = word[dotIdx..].ToUpperInvariant();
            string prefixUp = prefix.ToUpperInvariant();
            if (Mnemonics.Contains(prefixUp) && CondSuffixSet.Contains(suffix))
            {
                _pending.Enqueue(new Token(TokenType.CondSuffix, suffix, sl, sc + dotIdx));
                return new Token(TokenType.Mnemonic, prefixUp, sl, sc);
            }
        }

        // Plain mnemonic (no cond suffix)
        string upper = word.ToUpperInvariant();
        if (Mnemonics.Contains(upper))
            return new Token(TokenType.Mnemonic, upper, sl, sc);

        // Directive
        string lower = word.ToLowerInvariant();
        if (Directives.Contains(lower))
            return new Token(TokenType.Directive, lower, sl, sc);

        // Named register
        if (NamedRegisters.Contains(lower))
            return new Token(TokenType.Register, lower, sl, sc);

        // R-prefixed register
        if (word.StartsWith("R", StringComparison.OrdinalIgnoreCase) && word.Length > 1)
        {
            string rest = word[1..];
            if (int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int rn)
                && rn >= -40 && rn <= 40)
                return new Token(TokenType.Register, word.ToUpperInvariant(), sl, sc);
        }

        // Temporary register alias: t0..t5 → R35..R40
        if ((word[0] == 't' || word[0] == 'T') && word.Length > 1)
        {
            string rest = word[1..];
            if (int.TryParse(rest, out int n) && n >= 0 && n <= 5)
                return new Token(TokenType.Register, $"t{n}", sl, sc);
        }

        // Callee-saved register alias: s0..s34 → R-22..R12
        if ((word[0] == 's' || word[0] == 'S') && word.Length > 1)
        {
            string rest = word[1..];
            if (int.TryParse(rest, out int n) && n >= 0 && n <= 34)
                return new Token(TokenType.Register, $"s{n}", sl, sc);
        }

        // Caller-saved register alias: a0..a21 → R13..R34
        if ((word[0] == 'a' || word[0] == 'A') && word.Length > 1)
        {
            string rest = word[1..];
            if (int.TryParse(rest, out int n) && n >= 0 && n <= 21)
                return new Token(TokenType.Register, $"a{n}", sl, sc);
        }

        // Number with prefix (0t or 0v)
        if (word.StartsWith("0t") || word.StartsWith("0v"))
            return new Token(TokenType.Number, word, sl, sc);

        // Fallback: label reference
        return new Token(TokenType.LabelRef, word, sl, sc);
    }

    // ─── Utility ───────────────────────────────────────────────────

    private char Peek() => _pos < _source.Length ? _source[_pos] : '\0';
    private void Advance()
    {
        if (_pos < _source.Length)
        {
            if (_source[_pos] == '\n') { _line++; _col = 1; }
            else { _col++; }
            _pos++;
        }
    }

    private Token Tk(TokenType type, string value)
        => new(type, value, _line, _col - value.Length);

    private Token Eof() => new(TokenType.EndOfFile, "", _line, _col);

    private void SkipWhitespaceAndComments()
    {
        while (_pos < _source.Length)
        {
            char c = _source[_pos];
            if (c == ';')
            {
                // Skip comment content but STOP at \n — let the main tokenizer handle it
                while (_pos < _source.Length && _source[_pos] != '\n') _pos++;
                // Don't consume \n here; break out so main loop sees it and emits Newline
                break;
            }
            if (char.IsWhiteSpace(c) && c != '\n') { Advance(); continue; }
            break;
        }
    }

    private string ReadIdent()
    {
        int start = _pos;
        while (_pos < _source.Length && IsIdentChar(_source[_pos]))
            Advance();
        return _source[start.._pos];
    }

    private string ReadBalancedNumber()
    {
        int start = _pos;
        if (_pos < _source.Length && (_source[_pos] == '-' || _source[_pos] == '+'))
            Advance();
        while (_pos < _source.Length && char.IsDigit(_source[_pos]))
            Advance();
        return _source[start.._pos];
    }

    private Token ReadString()
    {
        int sl = _line, sc = _col;
        Advance(); // skip opening "
        var sb = new System.Text.StringBuilder();
        while (_pos < _source.Length)
        {
            char c = _source[_pos];
            if (c == '"') { Advance(); break; }
            if (c == '\\' && _pos + 1 < _source.Length)
            {
                Advance();
                char esc = _source[_pos];
                switch (esc)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case '0': sb.Append('\0'); break;
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    default: sb.Append(esc); break;
                }
                Advance();
            }
            else
            {
                sb.Append(c);
                Advance();
            }
        }
        return new Token(TokenType.String, sb.ToString(), sl, sc);
    }

    private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '.' || c == '_' || c == 'R';
    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-' || c == '+';
}
