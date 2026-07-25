namespace VM;

/// <summary>
/// Виртуальная шина PCIe.
/// Маршрутизирует чтение/запись к зарегистрированным устройствам по их BAR.
/// </summary>
public class PciBus
{
    private readonly List<PciDevice> _devices = new();
    private readonly int[] _space; // flat PCI address space (trytes)

    // ─── Конфигурационное пространство шины ─────────────────────
    public const int ConfigVendor  = 0;  // T3A
    public const int ConfigDevice  = 1;  // BUS
    public const int ConfigCommand = 2;
    public const int ConfigStatus  = 3;
    public const int ConfigNumDevs = 4;
    public const int ConfigSize    = 9;  // 9 trytes for bus config

    public PciBus(int size = 4096)
    {
        _space = new int[size];
        Array.Fill(_space, -1);

        // Инициализация конфигурации шины
        _space[ConfigVendor]  = 0x1A3;  // "T3A" — условный код
        _space[ConfigDevice]  = 0x1B;   // "BUS"
        _space[ConfigNumDevs] = 0;
    }

    /// <summary>Зарегистрировать устройство на шине.</summary>
    public void RegisterDevice(PciDevice dev)
    {
        // Проверка пересечения BAR
        foreach (var existing in _devices)
        {
            bool overlap = dev.BarOffset < existing.BarOffset + existing.BarSize
                        && dev.BarOffset + dev.BarSize > existing.BarOffset;
            if (overlap)
                throw new InvalidOperationException(
                    $"PCI BAR overlap: device at {dev.BarOffset}+{dev.BarSize} " +
                    $"collides with {existing.GetType().Name} at {existing.BarOffset}+{existing.BarSize}");
        }

        _devices.Add(dev);
        _space[ConfigNumDevs] = _devices.Count;
    }

    /// <summary>Чтение трайта из PCI-пространства.</summary>
    public int Read(int offset)
    {
        // Сначала проверить конфигурационное пространство шины
        if (offset >= 0 && offset < ConfigSize)
            return _space[offset];

        // Маршрутизация к устройствам
        foreach (var dev in _devices)
        {
            if (offset >= dev.BarOffset && offset < dev.BarOffset + dev.BarSize)
                return dev.Read(offset - dev.BarOffset);
        }

        // Off the map
        return offset >= 0 && offset < _space.Length ? _space[offset] : -1;
    }

    /// <summary>Запись трайта в PCI-пространство.</summary>
    public void Write(int offset, int value)
    {
        // Конфигурационное пространство шины (только COMMAND доступен для записи)
        if (offset >= 0 && offset < ConfigSize)
        {
            if (offset == ConfigCommand)
                _space[ConfigCommand] = value;
            return;
        }

        // Маршрутизация к устройствам
        foreach (var dev in _devices)
        {
            if (offset >= dev.BarOffset && offset < dev.BarOffset + dev.BarSize)
            {
                dev.Write(offset - dev.BarOffset, value);
                return;
            }
        }

        if (offset >= 0 && offset < _space.Length)
            _space[offset] = value;
    }

    /// <summary>Снимок состояния устройств для отладки.</summary>
    public string Dump()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"PCI Bus: {_devices.Count} device(s)");
        for (int i = 0; i < _devices.Count; i++)
        {
            var d = _devices[i];
            sb.AppendLine($"  [{i}] VID={d.VendorId} DID={d.DeviceId} " +
                          $"BAR={d.BarOffset} size={d.BarSize} ({d.GetType().Name})");
        }
        return sb.ToString();
    }
}
