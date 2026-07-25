using System.Text;

namespace Assembler;

/// <summary>Orchestrates assembly: lex → parse → encode → write.</summary>
public class AssemblerPipeline
{
    /// <summary>
    /// Assemble source text into .ter binary bytes (array of ushort trytes in LE).
    /// Returns (success, errorMessage, binaryBytes).
    /// </summary>
    public (bool ok, string? error, byte[]? binary) Assemble(string source)
    {
        try
        {
            // 1. Lex
            var lexer = new Lexer(source);
            var tokens = lexer.Tokenize();

            // 2. Parse (first pass: labels)
            var parser = new Parser(tokens);
            var syms = parser.FirstPass();

            // 3. Parse (second pass: AST)
            var nodes = parser.SecondPass(syms);

            // 4. Encode to trytes
            var encoder = new Encoder();
            var tryteList = new List<ushort>();

            foreach (var node in nodes)
            {
                switch (node)
                {
                    case LabelDefinitionNode:
                        break; // labels consume no space

                    case InstructionNode instr:
                        var word = encoder.EncodeInstruction(instr);
                        var trytes = Encoder.WordToTrytes(word);
                        tryteList.AddRange(Encoder.TrytesToStorage(trytes));
                        break;

                    case DirectiveNode dir:
                        var rawTrits = encoder.EncodeDirective(dir);
                        // Convert raw trits to trytes
                        int nTrytes = rawTrits.Length / 9;
                        for (int t = 0; t < nTrytes; t++)
                        {
                            int val = 0;
                            for (int i = 8; i >= 0; i--)
                            {
                                int idx = t * 9 + i;
                                val = val * 3 + (rawTrits[idx] + 1);
                            }
                            tryteList.Add((ushort)(val - TritMath.TryteMax + TritMath.TryteOffset));
                        }
                        break;
                }
            }

            // 5. Write binary: ushort LE
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            foreach (ushort u in tryteList)
            {
                bw.Write(u); // LE by default
            }
            bw.Flush();
            return (true, null, (byte[]?)ms.ToArray());
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
    }
}
