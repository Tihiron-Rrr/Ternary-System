# T3A Virtual Machine Manual

**Виртуальная машина для архитектуры T3A (Ternary 3-Address).**  
Версия 0.4 · Дата: 2026-06-10

---

## Содержание

1. [Быстрый старт](#1-быстрый-старт)
2. [Архитектура VM](#2-архитектура-vm)
3. [Модель памяти](#3-модель-памяти)
4. [Процессор (CPU)](#4-процессор-cpu)
5. [MMU (Memory Management Unit)](#5-mmu)
6. [Шина PCIe](#6-шина-pcie)
7. [GPU (VirtIO)](#7-gpu)
8. [USB Hub (VirtIO)](#8-usb-hub)
9. [Системный таймер](#9-системный-таймер)
10. [Формат tfloat](#10-формат-tfloat)
11. [Формат .ter](#11-формат-ter)
12. [Загрузчик](#12-загрузчик)
13. [Тесты](#13-тесты)
14. [Внутреннее устройство](#14-внутреннее-устройство)

---

## 1. Быстрый старт

### Сборка

```bash
cd vm/VM
dotnet build
```

### Запуск программы (.ter)

```bash
dotnet run -- путь/к/program.ter [max_instr]

# Примеры:
dotnet run -- ../../programs/level0/01_add.ter
dotnet run -- ../../programs/level5/18_factorial.ter 50000
```

### Запуск тестов

```bash
dotnet run -- test
```

### Что происходит при запуске

```
1. Загрузка .ter → ROM (Loader читает little-endian ushort, снимает bias)
2. Инициализация CPU: pc=0, sp=-2, mmu=off, cs=ROM, ds=ROM, S-mode
3. Инициализация PCIe-шины: GPU, USB Hub, Timer
4. Выполнение инструкций до maxInstr или бесконечного цикла
5. Вывод содержимого памяти по адресам 80..120
6. Вывод информации об устройствах PCIe
```

**Важно:** VM принимает бинарные `.ter` файлы, не исходники `.tas`.
Для компиляции `.tas` → `.ter` используйте отдельный ассемблер
(`ternary/assembler/Assembler/`).

---

## 2. Архитектура VM

```
┌──────────────────────────────────────────────────────┐
│                       VM                              │
│  ┌──────────┐    ┌──────────┐                        │
│  │   CPU    │◄──►│  Memory  │  ┌─────┐              │
│  │ (Cpu.cs) │    │(Memory.cs)│  │ Mmu │              │
│  │          │    │  ┌──────┐│  │.cs  │              │
│  │ 81 regs  │    │  │ RAM  ││  └──┬──┘              │
│  │ PC, PSW  │    │  ├──────┤│     │                  │
│  │ PTBR     │    │  │ ROM  ││     │                  │
│  │ MMU_CTRL │    │  ├──────┤│     │                  │
│  │ SCR      │    │  │ PCI  ││     │                  │
│  └────┬─────┘    │  └──┬───┘│     │                  │
│       │          └─────┼────┘     │                  │
│       │                │          │                  │
│       │         ┌──────▼──────────▼──────┐           │
│       │         │        PciBus          │           │
│       │         │     (PciBus.cs)        │           │
│       ├─────────┤  ┌────────┬─────────┐  │           │
│       │         │  │  GPU   │ USB Hub │  │           │
│       │         │  │VirtIO  │ VirtIO  │  │           │
│       │         │  └────────┴─────────┘  │           │
│       │         └────────────────────────┘           │
└───────┼──────────────────────────────────────────────┘
        │
  Host keyboard (реальная клавиатура)
```

### Ключевые файлы

| Файл | Назначение |
|---|---|
| `Cpu.cs` | Процессор: fetch-decode-execute, 30 инструкций, MMU |
| `Mmu.cs` | MMU: page table walk, трансляция, page fault |
| `Memory.cs` | Физическая память (ROM/RAM/PCI), сегментный доступ |
| `PciBus.cs` | Шина PCIe с маршрутизацией по BAR |
| `PciDevice.cs` | Базовый класс устройства PCIe |
| `VirtioGpu.cs` | Виртуальная видеокарта с framebuffer |
| `VirtioUsbHub.cs` | USB-хаб (мышь + клавиатура) |
| `Loader.cs` | Загрузчик .ter файлов в ROM |
| `TritMath.cs` | Утилиты: триты ↔ tryte, поля, упаковка |
| `Program.cs` | Точка входа, CLI |
| `Tests.cs` | Набор модульных тестов |

---

## 3. Модель памяти

### Физическая память

Три независимых сегмента:

| Сегмент | Доступ | Размер (tryte) |
|---|---|---|
| ROM | Только чтение | 65 536 |
| RAM | Чтение/запись | 262 144 |
| PCI | Чтение/запись | 4 096+ (на шине) |

### Виртуальная память (через MMU)

Процессор оперирует **виртуальными адресами** (27 тритов, плоское пространство).
MMU транслирует виртуальный адрес в физический (сегмент + смещение).

Когда MMU **выключен** — используется старая сегментная адресация для обратной
совместимости (младший трит адреса определяет сегмент).

Когда MMU **включён** — все адреса проходят через page table.

### Функции Memory

```csharp
int ReadRam(int offset)              // прямой доступ к RAM (tryte)
void WriteRam(int offset, int val)
int ReadRom(int offset)
void WriteRom(int offset, int val)

int ReadPhys(int segment, int offset)       // физический доступ по сегменту
void WritePhys(int segment, int offset, int val)
int[] ReadWordPhys(int segment, int offset) // 3 tryte
void WriteWordPhys(int segment, int offset, int[] trytes)

int[] LoadWord(int baseAddr)        // старый доступ (low-trit сегмент)
void StoreWord(int baseAddr, int[] trytes)
```

---

## 4. Процессор (CPU)

### Регистры

**81 регистр** общего назначения: R-40 … R0 … R40. Нумерация уравновешенная.

Специальные:

| Номер | Псевдоним | Назначение |
|---|---|---|
| −40 | `sp` | Stack Pointer (−2 после сброса) |
| −39 | `psw` | Processor Status (CMP, OVF, MODE) |
| −38 | `zr` | Zero (чтение = 0, запись игнорируется) |
| −37 | `gp` | Global Pointer |
| −36 | `tp` | Thread Pointer |
| −35 | `irq` | Interrupt Vector |
| −34 | `irm` | Interrupt Mask |
| −33 | `scr` | System Call Register |
| −32 | (PTBR) | Page Table Base Register |
| −31 | (MMU_CTRL) | MMU control + mode |

Алиасы MMU (v0.4):
- **R-32** — запись устанавливает PTBR, чтение возвращает PTBR
- **R-31** — запись: trit0=MMU enable, trit1=mode (0=S, 1=U)

Внутренние (недоступны программисту):

| Регистр | Назначение |
|---|---|
| `PC` | Program Counter (tryte-адрес) |
| `FAR` | Fault Address Register (адрес page fault) |

### PSW

| Флаг | Значения | Устанавливается |
|---|---|---|
| CMP | T / 0 / 1 | CMP, CMPR |
| OVF | T / 0 / 1 | арифметика |
| MODE | 0=S, 1=U | TRAP/IRET |

### Выполнение инструкций

Процессор выполняет **34 инструкции** (opcode 0–29 и −1..−4). Все — одно слово (27 тритов).

| Opcode | Инструкция | Семантика |
|--------|-----------|-----------|
| 0–29 | (штатные) | См. ARCHITECTURE.md |
| −1 | `LOADT` | Загрузка 1 tryte в слово |
| −2 | `STORET` | Сохранение младшего tryte |
| −3 | `LOADB` | Загрузка 2 tryte (bitryte) в слово |
| −4 | `STOREB` | Сохранение младших 2 tryte |

LOADT/STORET/LOADB/STOREB используют тот же Imm8-формат адресации,
что и LOAD/STORE (база + индекс×scale + смещение).

**Цикл Step:**
1. FETCH: 3 tryte из памяти → 27-тритовое слово (через MMU, если включён)
2. DECODE: opcode, cond, rd, rs1, rs2, rs3, imm
3. COND: проверка cond → пропуск если не выполняется
4. PC += 3
5. EXECUTE: switch(opcode)

**Проверка cond:**
```csharp
if (t21 == 1) return t20 == 1;  // 11=unconditional
if (t21 == 0) return _cmpFlag == t20;
return _ovfFlag == t20;
```

### LOAD/STORE (с MMU)

Если MMU включён — LOAD/STORE проходят трансляцию через Mmu.Translate().
При page fault — _far = addr и TRAP 1.

### CALL/RET (v0.4)

CALL больше не использует скрытый RA. Вместо этого:
- CALL: SP−=3; mem[SP..SP+2] = PC+1; PC += imm4×3
- RET: PC = mem[SP..SP+2]; SP += 3

Вложенные вызовы работают «из коробки».

### TRAP (v0.4)

1. SP−=3; mem[SP..SP+2] = PSW
2. SP−=3; mem[SP..SP+2] = PC
3. Переключение в S-mode
4. PC = trapNum × 3

### IRET (opcode 29, новый)

1. PC = mem[SP..SP+2]; SP += 3
2. PSW = mem[SP..SP+2]; SP += 3
3. Режим (S/U) восстанавливается из PSW

### Состояние после сброса

| Регистр | Значение |
|---|---|
| PC | 0 (первый трайт ROM) |
| SP | −2 (T1) |
| Все R-40..R40 | 0 |
| MMU | выключен |
| CS | ROM |
| DS | ROM |
| Режим | S-mode |

---

## 5. MMU

Класс `Mmu.cs` реализует трансляцию виртуальных адресов.

### Параметры

| Параметр | Значение |
|---|---|
| Размер страницы | 27 tryte (9 слов, 243 трита) |
| Уровней page table | 2 |
| L1 index | VPN[23:12] = 12 тритов (0..531 440) |
| L2 index | VPN[11:3] = 9 тритов (0..19 682) |
| Offset | VPN[2:0] = 3 трита (0..26) |

### Формат PTE

**L1 Entry (1 word):**

| Поле | Триты | Описание |
|---|---|---|
| L2_table_base | 0–17 | Физический адрес L2 таблицы (tryte, word-aligned) |
| V | 18 | Valid (1 = запись действительна) |

**L2 Entry (1 word):**

| Поле | Триты | Описание |
|---|---|---|
| PFN | 0–17 | Номер физической страницы |
| V | 18 | Valid |
| U | 19 | User-accessible |
| R | 20 | Readable |
| W | 21 | Writable |
| X | 22 | Executable |
| SEG | 23–24 | Сегмент (0=ROM, 1=RAM, T=PCI) |

### Page fault

Если V=0 или нарушены права — генерируется TRAP 1.
Адрес, вызвавший fault, сохраняется в FAR.

### Алгоритм трансляции

```
1. VPN = virtualAddr / 27, offset = virtualAddr % 27
2. L1_index = VPN / 19683, L2_index = VPN % 19683
3. L1_entry = RAM[PTBR + L1_index × 3]
4. L2_table_base = L1_entry.L2_table_base
5. L2_entry = RAM[L2_table_base + L2_index × 3]
6. PFN = L2_entry.PFN, SEG = L2_entry.SEG
7. Проверить права: R/W/X/U
8. Физ.адрес = PFN × 27 + offset в сегменте SEG
```

---

## 6. Шина PCIe

```
PciBus
├─ Конфигурация (0..8 tryte)
│   0: Vendor ID (0x1A3 = "T3A")
│   1: Device ID (0x1B = "BUS")
│   2: COMMAND
│   3: STATUS
│   4: Число устройств
│   5-8: резерв
│
├─ VirtIO GPU (BAR = 9, размер = 192 024 tryte)
├─ VirtIO USB Hub (BAR = 192 033, размер = 12 tryte)
└─ Timer (BAR = 192 045, размер = 4 tryte)
```

---

## 7. GPU

### Регистры

| BAR offset | Тип | Описание |
|---|---|---|
| 0–2 | word | WIDTH |
| 3–5 | word | HEIGHT |
| 6 | tryte | COMMAND |
| 7 | tryte | STATUS |
| 9–23 | 5 слов | ARG0–ARG4 |
| 24+ | framebuffer | пиксели RGB (1 word = 1 пиксель) |

### Команды

| Команда | Описание |
|---|---|
| 0 | NOP |
| 1 | SET_PIXEL (x, y, color) |
| 2 | FILL_RECT (x, y, w, h, color) |
| 3 | FLUSH → PPM |

### Формат пикселя

Один word: триты 0–8 = Red, 9–17 = Green, 18–26 = Blue.

---

## 8. USB Hub

### Регистры

| BAR offset | Описание |
|---|---|
| 0 | COMMAND (0=NOP, 1=POLL, 2=RESET) |
| 1 | STATUS |
| 2 | PORT1_TYPE (0=none, 1=mouse, 2=keyboard) |
| 3 | PORT1_EV |
| 4–6 | PORT1_DATA (X, Y, buttons) |
| 7 | PORT2_TYPE |
| 8 | PORT2_EV |
| 9–11 | PORT2_DATA (keycode, press, резерв) |

---

## 9. Системный таймер

| BAR offset | Назначение |
|---|---|
| 0 | INTERVAL (в тиках) |
| 1 | CONTROL (0=stop, 1=start, T=reset) |
| 2 | STATUS |
| 3 | TICKS (read-only) |

Генерирует прерывание при достижении INTERVAL. Ядро настраивает таймер
для переключения контекста процессов.

---

## 10. Формат tfloat

**18 тритов:** 5 экспонента + 13 мантисса. Оба поля — уравновешенные.

### Bias

bias = (1 + max_abs_exp) / 2 = **(1 + 39) / 2 = 20**

### Формула

| Состояние | Формула |
|---|---|
| Норм (exp ≠ 0) | `value = (sign(exp) + mant·3⁻¹³) · 3^(|exp| − 20)` |
| Денорм (exp = 0) | `value = (sign(mant) + mant·3⁻¹³) · 3^(1 − 20)` |

### Спецзначения

| Экспонента | Мантисса | Значение |
|---|---|---|
| +40 | 0 | +∞ |
| −40 | 0 | −∞ |
| ±40 | ≠ 0 | NaN |

### Диапазон

| Величина | Значение |
|---|---|
| Макс. положительное | ≈ 1,74 × 10⁹ (влезает 5, 42…) |
| Мин. нормализованное | ≈ 4,3 × 10⁻¹⁰ |

### Упаковка в 18 тритов

```
Триты 0–12:  мантисса (bias +797 161 → 0..1 594 322)
Триты 13–17: экспонента (bias +40 → 0..80)
```

### Инструкции

| Инструкция | Семантика |
|---|---|
| `FADD Rd, Rs1, Rs2` | Rd = Rs1 + Rs2 (tfloat) |
| `FMUL Rd, Rs1, Rs2` | Rd = Rs1 × Rs2 (tfloat) |
| `F2I Rd, Rs1` | tfloat → целое (truncation) |
| `I2F Rd, Rs1` | целое → tfloat |

---

## 11. Формат .ter

Последовательность 16-битных значений **little-endian**. Каждое = tryte + 9841:

| tryte | .ter значение (ushort) |
|---|---|
| −9841 | 0x0000 |
| 0 | 0x2671 |
| +9841 | 0x4CE2 |

Три ushort = одна инструкция (27 тритов).

---

## 12. Загрузчик

```csharp
public static class Loader
{
    public static void Load(string path, Memory memory);
    public static void LoadFromBytes(byte[] bytes, Memory memory, int offset = 0);
}
```

Читает .ter файл, конвертирует ushort → tryte (−9841..+9841),
записывает в ROM, начиная с адреса 0.

---

## 13. Тесты

Запуск: `dotnet run -- test`

Набор модульных тестов в `Tests.cs`:

| Тест | Проверяет |
|---|---|
| `TestBasicArithmetic` | SET, ADD (7+7=14) |
| `TestCallRet` | CALL/RET через стек (21×2=42) |
| `TestPushPop` | PUSH/POP (LIFO, 20, 10) |
| `TestFloatRoundtrip` | FADD 5+3, FMUL 5×3 (bias=20) |
| `TestMmuOffCompat` | STORE/LoadWord (старый формат) |

---

## 14. Внутреннее устройство

### TritMath.cs

```csharp
public static class TritMath
{
    public const int TryteMax = 9841;
    public const int TryteOffset = 9841;

    public static long ParseNumber(string s);          // decimal/0t/0v
    public static long ParseBalancedTernary(string s);
    public static int TritsToTryte(sbyte[] trits);
    public static sbyte[] TryteToTrits(int val);
    public static int[] WordToTrytes(sbyte[] word);
    public static sbyte[] TrytesToWord(int[] trytes);
    public static int ExtractField(sbyte[] word, int pos, int width); // balanced
    public static int RegEncode(int r);  // −40..40 → 0..80
    public static int RegDecode(int e);  // 0..80 → −40..40
    public static ushort TryteToStorage(int v);
    public static int StorageToTryte(ushort s);
}
```

### PciDevice.cs

```csharp
public abstract class PciDevice
{
    public abstract int VendorId { get; }
    public abstract int DeviceId { get; }
    public abstract int BarOffset { get; }
    public abstract int BarSize { get; }
    public abstract int Read(int offset);
    public abstract void Write(int offset, int value);
}
```

### Производительность

- Простые программы: ~100 000 инструкций/сек
- Программы с float: ~50 000 инструкций/сек
- С программами, работающими с PCI: зависит от устройства

### Обработка ошибок

- Неизвестная инструкция → TRAP 2
- Page fault → TRAP 1 (FAR устанавливается)
- Нарушение прав (U-mode → привилегированная) → TRAP 3

---

## Приложение: Регистры PCIe-устройств

### GPU (BAR = 9)

| Адрес (tryte offset) | Регистр |
|---|---|
| 0 | WIDTH (word) |
| 3 | HEIGHT (word) |
| 6 | COMMAND (write) |
| 7 | STATUS (read) |
| 9–23 | ARG0–ARG4 (5 слов) |
| 24+ | Framebuffer pixels |

### USB Hub (BAR = 192 033)

| Адрес | Регистр |
|---|---|
| 0 | COMMAND |
| 1 | STATUS |
| 2 | PORT1_TYPE |
| 3 | PORT1_EV |
| 4–6 | PORT1_DATA |
| 7 | PORT2_TYPE |
| 8 | PORT2_EV |
| 9–11 | PORT2_DATA |

### Timer (BAR = 192 045)

| Адрес | Регистр |
|---|---|
| 0 | INTERVAL |
| 1 | CONTROL |
| 2 | STATUS |
| 3 | TICKS |

---

*T3A Virtual Machine Manual v0.4 — часть проекта Ternary Computer.*
*Изменения v0.4: MMU, page table, S/U-mode, TRAP/IRET, CALL/RET без RA,*
*tfloat bias 61→20, SET imm12→imm16, SCR, PTBR/MMU_CTRL алиасы, тесты.*
