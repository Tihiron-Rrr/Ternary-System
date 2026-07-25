namespace VM;

/// <summary>
/// Виртуальная видеокарта VirtIO-GPU на шине PCIe.
///
/// Регистры (смещения относительно BarOffset, в трайтах):
///   0-2: WIDTH  (word, 3 tryte) — ширина framebuffer в пикселях
///   3-5: HEIGHT (word) — высота framebuffer
///   6:   COMMAND — запись триггерит команду
///   7:   STATUS — после команды: 0=ok, -1=busy, 1=error
///   8:   RESERVED
///
/// Аргументы команд (word каждый):
///   9-11:  ARG0 (word)
///   12-14: ARG1 (word)
///   15-17: ARG2 (word)
///   18-20: ARG3 (word)
///   21-23: ARG4 (word)
///
/// Framebuffer (пиксели):
///   24+ : пиксели в формате RGB, 1 word = 1 пиксель:
///         триты 0-8   = Red   (9 trits, -9841..+9841)
///         триты 9-17  = Green (9 trits)
///         триты 18-26 = Blue  (9 trits)
///   Размер framebuffer = WIDTH * HEIGHT * 3 tryte
///
/// Команды:
///   0 = NOP
///   1 = SET_PIXEL  (x:ARG0, y:ARG1, color:ARG2) — записывает пиксель в буфер
///   2 = FILL_RECT  (x:ARG0, y:ARG1, w:ARG2, h:ARG3, color:ARG4)
///   3 = FLUSH      — рендерит framebuffer в PPM-файл
/// </summary>
public class VirtioGpu : PciDevice
{
    public override int VendorId => 0x01A; // "GPU"
    public override int DeviceId => 0x10;  // VirtIO GPU v1

    public override int BarOffset { get; }
    public override int BarSize  { get; }

    // Регистры
    private int _width, _height;
    private int _command;
    private int _status;
    private readonly int[] _args = new int[15]; // ARG0-ARG4, 3 tryte each
    private readonly int[] _framebuffer; // raw pixel words (trytes, word-aligned)

    private const int RegWidth    = 0;  // word (3 tryte)
    private const int RegHeight   = 3;
    private const int RegCommand  = 6;  // 1 tryte
    private const int RegStatus   = 7;
    private const int RegArgs     = 9;  // ARG0..ARG4, each = word
    private const int FbOffset    = 24; // framebuffer starts here (trytes)

    private int _frameCount;

    private static readonly string ScreenshotDir = "gpu_frames";

    public VirtioGpu(int barOffset, int defaultWidth = 320, int defaultHeight = 200)
    {
        BarOffset = barOffset;
        _width  = defaultWidth;
        _height = defaultHeight;
        _framebuffer = new int[_width * _height * 3]; // 3 trytes per pixel
        Array.Fill(_framebuffer, -9841); // black (all -1 in balanced ternary)

        // BAR size = registers + framebuffer
        BarSize = FbOffset + _width * _height * 3;

        if (!Directory.Exists(ScreenshotDir))
            Directory.CreateDirectory(ScreenshotDir);
    }

    public override int Read(int offset)
    {
        // Регистры управления
        if (offset >= RegWidth && offset < RegWidth + 3)
            return _width; // не совсем правильно для 3 tryte, но для простоты
        if (offset >= RegHeight && offset < RegHeight + 3)
            return _height;
        if (offset == RegCommand) return _command;
        if (offset == RegStatus)  return _status;

        // Аргументы
        if (offset >= RegArgs && offset < RegArgs + 15)
            return _args[offset - RegArgs];

        // Framebuffer
        int fbIdx = offset - FbOffset;
        if (fbIdx >= 0 && fbIdx < _framebuffer.Length)
            return _framebuffer[fbIdx];

        return -1;
    }

    public override void Write(int offset, int value)
    {
        if (offset == RegWidth && offset < RegWidth + 3)
        {
            // Для простоты — пишем все 3 трайта, но сейчас single tryte write
            // В реальности нужно писать word-ом через LOAD/STORE
            // Ограничим изменение размера через команду RESIZE позже
            return;
        }
        if (offset == RegHeight && offset < RegHeight + 3)
            return;

        if (offset == RegCommand)
        {
            _command = value;
            _status  = 0;
            ExecuteCommand();
            return;
        }

        // Аргументы
        if (offset >= RegArgs && offset < RegArgs + 15)
        {
            _args[offset - RegArgs] = value;
            return;
        }

        // Framebuffer (прямая запись пикселей)
        int fbIdx = offset - FbOffset;
        if (fbIdx >= 0 && fbIdx < _framebuffer.Length)
            _framebuffer[fbIdx] = value;
    }

    // ─── Исполнение команд ──────────────────────────────────────

    private void ExecuteCommand()
    {
        switch (_command)
        {
            case 1: CmdSetPixel();   break;
            case 2: CmdFillRect();   break;
            case 3: CmdFlush();      break;
            // 0 = NOP
        }
    }

    private void CmdSetPixel()
    {
        int x = ReadArgWord(0);
        int y = ReadArgWord(1);
        int color = ReadArgWord(2);
        WritePixel(x, y, color);
    }

    private void CmdFillRect()
    {
        int x  = ReadArgWord(0);
        int y  = ReadArgWord(1);
        int w  = ReadArgWord(2);
        int h  = ReadArgWord(3);
        int color = ReadArgWord(4);

        for (int py = y; py < y + h && py < _height; py++)
            for (int px = x; px < x + w && px < _width; px++)
                WritePixel(px, py, color);
    }

    private void CmdFlush()
    {
        _frameCount++;
        string path = Path.Combine(ScreenshotDir, $"frame_{_frameCount:D4}.ppm");
        WritePpm(path);
        Console.Error.WriteLine($"[GPU] Flushed frame {_frameCount} → {path}");
    }

    // ─── Пиксельные операции ────────────────────────────────────

    private void WritePixel(int x, int y, int colorWord)
    {
        if (x < 0 || x >= _width || y < 0 || y >= _height) return;
        int baseIdx = (y * _width + x) * 3;
        // colorWord: 27-trit value, decompose into 3 trytes
        // tryte 0 (trits 0-8) = R, tryte 1 (trits 9-17) = G, tryte 2 (trits 18-26) = B
        // Extract via TritMath style
        long biased = colorWord + (long)System.Numerics.BigInteger.Pow(3, 27) / 2;
        _framebuffer[baseIdx + 0] = (int)(biased % 19683) - TritMath.TryteMax; biased /= 19683;
        _framebuffer[baseIdx + 1] = (int)(biased % 19683) - TritMath.TryteMax; biased /= 19683;
        _framebuffer[baseIdx + 2] = (int)(biased % 19683) - TritMath.TryteMax;
    }

    // ─── Чтение word-аргумента (3 последовательных трайта) ─────

    private int ReadArgWord(int argIndex)
    {
        int baseIdx = argIndex * 3;
        int t0 = _args[baseIdx + 0] + TritMath.TryteMax;
        int t1 = _args[baseIdx + 1] + TritMath.TryteMax;
        int t2 = _args[baseIdx + 2] + TritMath.TryteMax;
        long val = t0 + t1 * 19683L + t2 * 19683L * 19683L;
        return (int)(val - (long)System.Numerics.BigInteger.Pow(3, 27) / 2);
    }

    // ─── PPM-рендеринг ──────────────────────────────────────────

    private void WritePpm(string path)
    {
        using var sw = new StreamWriter(path);
        // PPM P6 (binary) — проще всего
        sw.WriteLine("P6");
        sw.WriteLine($"{_width} {_height}");
        sw.WriteLine("255");

        // Преобразование tryte → 0..255 byte
        for (int y = 0; y < _height; y++)
        {
            for (int x = 0; x < _width; x++)
            {
                int baseIdx = (y * _width + x) * 3;
                int rTryte = _framebuffer[baseIdx + 0];
                int gTryte = _framebuffer[baseIdx + 1];
                int bTryte = _framebuffer[baseIdx + 2];

                byte r = TryteToByte(rTryte);
                byte g = TryteToByte(gTryte);
                byte b = TryteToByte(bTryte);

                sw.BaseStream.WriteByte(r);
                sw.BaseStream.WriteByte(g);
                sw.BaseStream.WriteByte(b);
            }
        }
    }

    /// <summary>Tryte (-9841..+9841) → byte (0..255), линейное отображение.</summary>
    private static byte TryteToByte(int tryteVal)
    {
        // clamp
        if (tryteVal < TritMath.TryteMin) tryteVal = TritMath.TryteMin;
        if (tryteVal > TritMath.TryteMax) tryteVal = TritMath.TryteMax;
        // map [-9841..+9841] → [0..255]
        double t = (tryteVal + 9841.0) / (2.0 * 9841.0);
        return (byte)(t * 255.0);
    }
}
