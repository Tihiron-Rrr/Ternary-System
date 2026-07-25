namespace Assembler;

class Program
{
    static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: input.tas [-o output.ter]");
            return 1;
        }

        string inputPath = args[0];
        string outputPath = "a.out.ter";

        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "-o" && i + 1 < args.Length)
                outputPath = args[i + 1];
        }

        if (!File.Exists(inputPath))
        {
            Console.Error.WriteLine($"Error: file not found: {inputPath}");
            return 1;
        }

        string source = File.ReadAllText(inputPath);
        var pipeline = new AssemblerPipeline();
        var (ok, error, binary) = pipeline.Assemble(source);

        if (!ok)
        {
            Console.Error.WriteLine($"Assembly error: {error}");
            return 1;
        }

        File.WriteAllBytes(outputPath, binary!);
        Console.WriteLine($"Wrote {binary!.Length} bytes to {outputPath}");
        return 0;
    }
}
