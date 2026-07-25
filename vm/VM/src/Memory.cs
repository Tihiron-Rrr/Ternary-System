namespace VM;

/// <summary>Segmented memory: RAM, ROM, PCI.</summary>
public class Memory
{
    private readonly int[] _ram;  // flat array of trytes
    private readonly int[] _rom;
    private readonly PciBus _pci;

    public const int RamSizeTrytes = 2097152; // 2M tryte — хватает на L1 (1.6M) + L2 + данные
    public const int RomSizeTrytes = 65536;   // plenty for a program

    public Memory()
    {
        _ram = new int[RamSizeTrytes];
        _rom = new int[RomSizeTrytes];
        _pci = new PciBus();

        // Инициализация устройств PCIe
        var gpu = new VirtioGpu(barOffset: PciBus.ConfigSize); // сразу после конфига шины
        _pci.RegisterDevice(gpu);

        int usbOffset = gpu.BarOffset + gpu.BarSize;
        var usb = new VirtioUsbHub(usbOffset);
        _pci.RegisterDevice(usb);

        // Запуск потока ввода с хоста
        usb.StartHostInput();
    }

    // ─── Physical segment access ─────────────────────────────
    // segment: 0=ROM, 1=RAM, -1=PCI

    public int ReadPhys(int segment, int offset)
    {
        return segment switch
        {
            0 => ReadRom(offset),
            1 => ReadRam(offset),
            -1 => _pci.Read(offset),
            _ => 0
        };
    }

    public void WritePhys(int segment, int offset, int val)
    {
        switch (segment)
        {
            case 1: WriteRam(offset, val); break;
            case -1: _pci.Write(offset, val); break;
        }
    }

    public int[] ReadWordPhys(int segment, int offset)
    {
        var result = new int[3];
        for (int i = 0; i < 3; i++)
            result[i] = ReadPhys(segment, offset + i);
        return result;
    }

    public void WriteWordPhys(int segment, int offset, int[] trytes)
    {
        for (int i = 0; i < 3; i++)
            WritePhys(segment, offset + i, trytes[i]);
    }

    /// <summary>Read 2 consecutive tryte (bitryte) from physical segment.</summary>
    public (int low, int high) ReadBitrytePhys(int segment, int offset)
    {
        return (ReadPhys(segment, offset), ReadPhys(segment, offset + 1));
    }

    /// <summary>Write 2 consecutive tryte (bitryte) to physical segment.</summary>
    public void WriteBitrytePhys(int segment, int offset, int low, int high)
    {
        WritePhys(segment, offset, low);
        WritePhys(segment, offset + 1, high);
    }

    // ─── Segment access (simple) ────────────────────────────────

    public void WriteRam(int offset, int val)
    {
        if (offset >= 0 && offset < _ram.Length)
            _ram[offset] = val;
    }

    public int ReadRam(int offset)
    {
        if (offset >= 0 && offset < _ram.Length)
            return _ram[offset];
        return 0;
    }

    public void WriteRom(int offset, int val)
    {
        if (offset >= 0 && offset < _rom.Length)
            _rom[offset] = val;
    }

    public int ReadRom(int offset)
    {
        if (offset >= 0 && offset < _rom.Length)
            return _rom[offset];
        return 0;
    }

    public PciBus Pci => _pci;

    // ─── Dump for verification ─────────────────────────────────

    /// <summary>Save RAM contents to a file (can be read back by the VM later).</summary>
    public void SaveRam(string path)
    {
        var bytes = new List<byte>();
        foreach (int tryte in _ram)
        {
            ushort s = TritMath.TryteToStorage(tryte);
            bytes.Add((byte)(s & 0xFF));
            bytes.Add((byte)((s >> 8) & 0xFF));
        }
        File.WriteAllBytes(path, bytes.ToArray());
    }

    /// <summary>Load RAM contents from a file.</summary>
    public void LoadRam(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int n = bytes.Length / 2;
        for (int i = 0; i < n && i < _ram.Length; i++)
        {
            ushort s = (ushort)(bytes[i * 2] | (bytes[i * 2 + 1] << 8));
            _ram[i] = TritMath.StorageToTryte(s);
        }
    }
}
