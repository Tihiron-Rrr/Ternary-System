using Assembler;

var source = File.ReadAllText("../../programs/level0/01_add.tas");
Console.WriteLine("=== PARSING ===");
var lex = new Lexer(source);
var toks = lex.Tokenize();
var parser = new Parser(toks);
var syms = parser.FirstPass();
Console.WriteLine("\nFirst pass labels:");
// Can't access symbol table directly... let me try another approach.
Console.WriteLine("\nSecond pass:");
var nodes = parser.SecondPass(syms);
int addr = 0;
foreach (var n in nodes)
{
    Console.WriteLine($"  addr={addr,3}: {n}");
    addr += n.SizeTrytes;
}

Console.WriteLine($"\nTotal trytes: {addr}");
