namespace Assembler;

public class SymbolTable
{
    private readonly Dictionary<string, int> _labels = new(); // name → address (in trytes)
    private readonly List<(InstructionNode node, string label)> _unresolved = new();

    public void DefineLabel(string name, int address)
    {
        if (!_labels.TryAdd(name, address))
            throw new InvalidOperationException($"Duplicate label '{name}'");
    }

    public int GetAddress(string name) => _labels[name];

    public bool TryGetAddress(string name, out int addr) => _labels.TryGetValue(name, out addr);

    public void AddUnresolved(InstructionNode node, string label)
        => _unresolved.Add((node, label));

    public IReadOnlyList<(InstructionNode node, string label)> Unresolved => _unresolved;
}
