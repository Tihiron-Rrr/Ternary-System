using VM;
using System.Numerics;
if (args.Length == 0) { Console.Error.WriteLine("Usage: t3vm test|<prog.ter> [max]"); return 1; }
if (args[0] == "test") return Tests.RunAll();
string path = args[0];
int maxInstr = args.Length > 1 ? int.Parse(args[1]) : 100_000;
var mem = new Memory();
Loader.Load(path, mem);
var cpu = new Cpu(mem);
cpu.Run(maxInstr);
for (int addr = 0; addr < 60; addr += 3) {
    var word = mem.ReadWordPhys(0, addr); long res = 0;
    for (int i = 2; i >= 0; i--) res = res * 19683 + (word[i] + 9841);
    res -= (long)BigInteger.Pow(3, 27) / 2;
    if (res != 0) Console.WriteLine($"rom[{addr}]={res}");
}
Console.Error.WriteLine($"[VM] PCIe devices: {mem.Pci.Dump()}");
Console.Error.WriteLine($"s2(R-20)={cpu.ReadRegDirect(-20)}");
return 0;
