namespace Assembler;

public abstract record AstNode
{
    public abstract int SizeTrytes { get; }
}

// ─── Instruction ──────────────────────────────────────────────────

public record InstructionNode(
    int Opcode,
    sbyte[] CondTrits,     // [trit21, trit20] — always set
    int? Rd,               // Destination register
    int? Rs1,              // Source register 1
    int? Rs2,              // Source register 2
    int? Rs3,              // Source register 3
    int? Imm,              // Encoded immediate (incl. scale for LOAD/STORE)
    string? LabelRef       // Unresolved label for B/CALL
) : AstNode
{
    public override int SizeTrytes => 3;

    /// <summary>Decoded LOAD/STORE scale (1, 2, or 3). Null if not LOAD/STORE.</summary>
    public int? LoadStoreScale { get; init; }
    /// <summary>Decoded LOAD/STORE offset. Null if not LOAD/STORE.</summary>
    public int? LoadStoreOffset { get; init; }
}

// ─── Directives ──────────────────────────────────────────────────

public abstract record DirectiveNode : AstNode;

public record WordDirective(long Value) : DirectiveNode { public override int SizeTrytes => 3; }
public record TryteDirective(long Value) : DirectiveNode { public override int SizeTrytes => 1; }
public record BitryteDirective(long Value) : DirectiveNode { public override int SizeTrytes => 2; }
public record ThirdDirective(long Value) : DirectiveNode { public override int SizeTrytes => 1; }
public record TfloatDirective(long Value) : DirectiveNode { public override int SizeTrytes => 2; }
public record TdoubleDirective(long Value) : DirectiveNode { public override int SizeTrytes => 3; }

/// <summary>Single character encoded as a tryte via CharTable.</summary>
public record CharDirective(int Codepoint) : DirectiveNode { public override int SizeTrytes => 1; }

/// <summary>String of characters, each encoded as 1 tryte via CharTable.</summary>
public record StringDirective(int[] Codepoints) : DirectiveNode
{
    public override int SizeTrytes => Codepoints.Length;
}

// ─── Label ────────────────────────────────────────────────────────

public record LabelDefinitionNode(string Name) : AstNode
{
    public override int SizeTrytes => 0;
}
