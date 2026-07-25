namespace VM;

/// <summary>
/// Виртуальный USB-хаб на шине PCIe.
/// Предоставляет 2 порта: мышь и клавиатуру.
///
/// Регистры (смещения относительно BarOffset, в трайтах):
///   0: COMMAND — запись триггерит команду
///   1: STATUS  — 0=ok, -1=busy, 1=error
///   2: PORT1_TYPE   — тип устройства на порту 1 (0=none, 1=mouse, 2=keyboard)
///   3: PORT1_EV     — 1 если есть новое событие на порту 1 (сброс после чтения)
///   4: PORT1_DATA0  — данные порта 1 (tryte 0)
///   5: PORT1_DATA1  — данные порта 1 (tryte 1)
///   6: PORT1_DATA2  — данные порта 1 (tryte 2)
///   7: PORT2_TYPE
///   8: PORT2_EV
///   9: PORT2_DATA0
///   10: PORT2_DATA1
///   11: PORT2_DATA2
///
/// Команды:
///   0 = NOP
///   1 = POLL — опрашивает все порты, заполняет EV и DATA регистры
///   2 = RESET_PORT1 — сброс порта 1
///   3 = RESET_PORT2 — сброс порта 2
///
/// Формат данных мыши (3 трайта):
///   DATA0: X-смещение (delta, -9841..+9841)
///   DATA1: Y-смещение (delta, -9841..+9841)
///   DATA2: кнопки (tryte: биты: 0=левая, 1=средняя, 2=правая)
///
/// Формат данных клавиатуры (3 трайта):
///   DATA0: код клавиши (-1 если нет нажатия)
///   DATA1: 0 = отпущена, 1 = нажата, -1 = повтор
///   DATA2: резерв
/// </summary>
public class VirtioUsbHub : PciDevice
{
    public override int VendorId => 0x1B;  // "USB"
    public override int DeviceId => 0x21;  // VirtIO USB Hub v1

    public override int BarOffset { get; }
    public override int BarSize => 12; // регистры, 12 трайтов

    // Регистры
    private int _command, _status;
    private int _port1Type, _port1Ev, _port2Type, _port2Ev;
    private readonly int[] _port1Data = new int[3];
    private readonly int[] _port2Data = new int[3];

    // Внутренние буферы событий (host → device)
    private const int MaxEvents = 64;
    private readonly Queue<(int x, int y, int buttons)> _mouseEvents = new();
    private readonly Queue<(int keycode, int press)> _keyEvents = new();

    // Host input thread
    private Thread? _inputThread;
    private volatile bool _running;

    public VirtioUsbHub(int barOffset)
    {
        BarOffset = barOffset;
        _port1Type = 1; // мышь
        _port2Type = 2; // клавиатура
    }

    /// <summary>Запустить поток ввода с реальной клавиатуры.</summary>
    public void StartHostInput()
    {
        if (_inputThread != null) return;
        _running = true;
        _inputThread = new Thread(HostInputLoop)
        {
            Name = "USB-HostInput",
            IsBackground = true
        };
        _inputThread.Start();
    }

    public void StopHostInput()
    {
        _running = false;
    }

    /// <summary>Программно внедрить событие мыши.</summary>
    public void InjectMouseEvent(int dx, int dy, int buttons)
    {
        lock (_mouseEvents)
        {
            if (_mouseEvents.Count < MaxEvents)
                _mouseEvents.Enqueue((dx, dy, buttons));
        }
    }

    /// <summary>Программно внедрить событие клавиатуры.</summary>
    public void InjectKeyEvent(int keycode, int press)
    {
        lock (_keyEvents)
        {
            if (_keyEvents.Count < MaxEvents)
                _keyEvents.Enqueue((keycode, press));
        }
    }

    public override int Read(int offset)
    {
        return offset switch
        {
            0 => _command,
            1 => _status,
            2 => _port1Type,
            3 => _port1Ev,
            4 => _port1Data[0],
            5 => _port1Data[1],
            6 => _port1Data[2],
            7 => _port2Type,
            8 => _port2Ev,
            9 => _port2Data[0],
            10 => _port2Data[1],
            11 => _port2Data[2],
            _ => -1
        };
    }

    public override void Write(int offset, int value)
    {
        switch (offset)
        {
            case 0:
                _command = value;
                _status = 0;
                ExecuteCommand();
                break;
            case 3:
                // Сброс EV флага порта 1 при чтении (запись 0 подтверждает)
                if (value == 0) _port1Ev = 0;
                break;
            case 8:
                if (value == 0) _port2Ev = 0;
                break;
        }
    }

    // ─── Команды ─────────────────────────────────────────────────

    private void ExecuteCommand()
    {
        switch (_command)
        {
            case 0: break; // NOP
            case 1: CmdPoll(); break;
            case 2: CmdResetPort(1); break;
            case 3: CmdResetPort(2); break;
            default: _status = 1; break;
        }
    }

    private void CmdPoll()
    {
        // Мышь
        lock (_mouseEvents)
        {
            if (_mouseEvents.TryDequeue(out var ev))
            {
                _port1Ev = 1;
                _port1Data[0] = ev.x;
                _port1Data[1] = ev.y;
                _port1Data[2] = ev.buttons;
            }
        }

        // Клавиатура
        lock (_keyEvents)
        {
            if (_keyEvents.TryDequeue(out var ev))
            {
                _port2Ev = 1;
                _port2Data[0] = ev.keycode;
                _port2Data[1] = ev.press;
                _port2Data[2] = 0;
            }
        }
    }

    private void CmdResetPort(int port)
    {
        if (port == 1)
        {
            _port1Ev = 0;
            Array.Clear(_port1Data, 0, 3);
            lock (_mouseEvents) _mouseEvents.Clear();
        }
        else
        {
            _port2Ev = 0;
            Array.Clear(_port2Data, 0, 3);
            lock (_keyEvents) _keyEvents.Clear();
        }
    }

    // ─── Поток ввода с хоста ────────────────────────────────────

    private void HostInputLoop()
    {
        // Пытаемся читать клавиатуру (консоль)
        // Console.KeyAvailable и Console.ReadKey(true) работают в .NET
        while (_running)
        {
            try
            {
                if (System.Console.KeyAvailable)
                {
                    var ki = System.Console.ReadKey(true);
                    int keycode = (int)ki.Key;
                    int press = ki.Key switch
                    {
                        ConsoleKey.Escape => -1, // сигнал завершения
                        _ => 1
                    };
                    InjectKeyEvent(keycode, press);

                    // Escape = стоп
                    if (ki.Key == ConsoleKey.Escape)
                    {
                        Console.Error.WriteLine("[USB-Hub] Escape pressed, stopping input thread.");
                        _running = false;
                        break;
                    }
                }

                // Можно добавить симуляцию мыши через клавиши WASD
                // (опционально)

                Thread.Sleep(50); // 20 Hz poll
            }
            catch
            {
                // Консоль может не поддерживать KeyAvailable в не-интерактивном режиме
                Thread.Sleep(500);
            }
        }
    }
}
