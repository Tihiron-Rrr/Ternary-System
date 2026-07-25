namespace Assembler;

public enum TokenType
{
    Mnemonic,       // ADD, LOAD, B, ...
    Register,       // R-40..R40, sp, zr, gp, tp, irq, irm, psw
    Number,         // 42, 0t1T01, 0vA0z
    LabelDef,       // label:  (definition)
    LabelRef,       // label   (reference / jump target)
    CondSuffix,     // .LT, .EQ, .GT, .NOP, .OLT, .OEQ, .OGT
    Directive,      // .word, .tryte, .bitryte, .third, .tfloat, .tdouble

    Comma,          // ,
    Plus,           // +
    Star,           // *
    LBracket,       // [
    RBracket,       // ]

    String,         // "..." quoted string literal

    Newline,
    EndOfFile
}

public readonly record struct Token(TokenType Type, string Value, int Line, int Col)
{
    public override string ToString() => $"{Type}('{Value}' @ {Line}:{Col})";
}
