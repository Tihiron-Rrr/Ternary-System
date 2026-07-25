namespace VM;

/// <summary>Базовый класс устройства на шине PCIe.</summary>
public abstract class PciDevice
{
    /// <summary>ID производителя (tryte).</summary>
    public abstract int VendorId { get; }
    /// <summary>ID устройства (tryte).</summary>
    public abstract int DeviceId { get; }
    /// <summary>Базовое смещение в адресном пространстве PCI (в трайтах).</summary>
    public abstract int BarOffset { get; }
    /// <summary>Размер BAR в трайтах.</summary>
    public abstract int BarSize { get; }

    /// <summary>Чтение трайта по смещению относительно BarOffset.</summary>
    public abstract int Read(int offset);
    /// <summary>Запись трайта по смещению относительно BarOffset.</summary>
    public abstract void Write(int offset, int value);
}
