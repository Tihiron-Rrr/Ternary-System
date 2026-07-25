# Ассемблер T3A — план разработки

> C#, консольное приложение.
> Вход: `.tas` (Ternary ASsembly) → выход: `.tbin` (Ternary BINary).

---

## Уровень 0: Фундамент (utils)

### 0.1 TritMath
- Конвертация строк `0t...`, `0v...`, десятичных чисел в `BigInteger`
- Кодирование/декодирование 27-тритного слова как массива из 27 signed byte (+1/0/-1)
- Базовые операции: pack 27 trits в BigInteger, unpack BigInteger в 27 trits

### 0.2 CharTable
- Отображение `char → tryte` (9 тритов = одно значение)
- По умолчанию заполнить: пробел = 0, `A..Z` = 1..26
- Заглушка на расширение (пользователь может переопределить таблицу)

### 0.3 Token
- Токены: Mnemonic, Register, Number, LabelDef, LabelRef, Comma, Plus, LBracket, RBracket, Colon, Directive, Endl
- Позиция в исходнике (строка, столбец) для сообщений об ошибках

---

## Уровень 1: Лексер (Lexer)

- Чтение входного файла построчно
- Пропуск комментариев (`;`)
- Распознавание:
  - Метка: `identifier:` (LabelDef)
  - Мнемоника: `ADD`, `LOAD`, `B` и т.д. (Mnemonic)
  - Регистр: `R-40`..`R40`, или `sp`, `zr`, `gp`, `tp`, `irq`, `irm`, `psw` (Register)
  - Числа: `42`, `0t1T01`, `0vA0z` (Number)
  - Директивы: `.word`, `.tryte`, `.bitryte`, `.third`, `.tfloat`, `.tdouble` (Directive)
  - Разделители: `,`, `+`, `[`, `]`, `:`
- Возврат: `List<Token>`

---

## Уровень 2: Парсер (Parser) — два прохода

### 2.1 Первый проход — сбор меток
- Проход по токенам, сбор `LabelDef → адрес`
- Адрес = счётчик трайтов
- Каждая инструкция занимает 3 трайта (1 слово)
- Каждая директива — своё количество трайтов

### 2.2 Второй проход — разбор в AST
- Распознавание трёх форм `LOAD`/`STORE`:
  - `LOAD Rd, [Rs1]` → Rs2 = zr, Imm1 = 0, Imm7 = 0
  - `LOAD Rd, [Rs1 + Rs2]` → Imm1 = T (×1), Imm7 = 0
  - `LOAD Rd, [Rs1 + Rs2 × Imm1 + Imm7]` — полная форма
- Разбор остальных инструкций по их сигнатуре:
  - `MOV Rd, Rs1`
  - `ADD Rd, Rs1, Rs2`
  - `B target` — вычисление imm5 = target − PC − 1
  - `CALL target` — аналогично
  - `PUSH Rs1`, `POP Rd`
  - `RET` — без операндов
  - и т.д.
- AST-узлы:
  - `InstructionNode` — opcode, cond, регистры, imm
  - `DirectiveNode` — тип (.word/.tryte/...), значения
  - `LabelNode` — ссылка на метку (разрешается в адрес при кодогенерации)

### 2.3 Проверка границ
- imm5: −40..+40 для `B`, `CALL`, `TRAP`
- imm7: −1093..+1093
- imm12: −797161..+797161
- Регистры: −40..+40

---

## Уровень 3: Генератор кода (Encoder)

### 3.1 Кодирование полей
- Opcode (5 тритов, позиции 22-26)
- Cond (2 трита, позиции 20-21)
- Регистры (4 трита каждый, позиции 16-19, 12-15, 8-11, 4-7)
- Imm переменной длины (позиции 0-3, 0-7, 0-11, 0-15, 0-19)

### 3.2 Форматы инструкций

По числу явных операндов:

| Формат | Поля | Применение |
|--------|------|------------|
| 0 операндов | opcode + cond | `RET` |
| 1 регистр | opcode + cond + reg | `NOT`, `NEG`, `PUSH`, `POP`, `F2I`, `I2F` |
| 2 регистра | opcode + cond + Rd + Rs1 | `MOV` |
| 3 регистра | opcode + cond + Rd + Rs1 + Rs2 | `ADD`, `SUB`, `MUL`, `AND`, `OR`, `SHL`, `SHR`, `ROTL`, `FADD`, `FMUL` |
| 4 регистра | opcode + cond + Rd + Rs1 + Rs2 + Rs3 | `MUX`, `EXT`, `INS` |
| 2 регистра + cmp | opcode + cond + Rs1 + Rs2 | `CMP` |
| 3 регистра + cmp | opcode + cond + Rs1 + Rs2 + Rs3 | `CMPR` |
| Load/Store | opcode + cond + Rd(Rs3) + Rs1 + Rs2 + Imm1+Imm7 | `LOAD`, `STORE` |
| imm5 | opcode + cond + imm5 | `B`, `CALL`, `TRAP` |
| imm12 | opcode + cond + Rd + imm12 | `SET` |

### 3.3 Сборка бинарника
- Последовательность 27-тритных слов
- Каждое слово = массив из 27 тритов (sbyte: -1, 0, +1)
- Запись в файл `.tbin` (формат: 27 тритов, упакованные в BigInteger → little-endian байты)

---

## Уровень 4: Точка входа (Program)

- `t3as input.tas [-o output.tbin]`
- Вызов: Lexer → Parser (pass 1 → pass 2) → Encoder → write
- Сообщения об ошибках с позицией в исходнике

---

## Файловая структура проекта

```
assembler/
├── Assembler.csproj
└── src/
    ├── Program.cs
    ├── TritMath.cs
    ├── CharTable.cs
    ├── Token.cs
    ├── Lexer.cs
    ├── Ast.cs
    ├── Parser.cs
    ├── Encoder.cs
    ├── SymbolTable.cs
    └── Assembler.cs
```

---

## Проверка плана (self-check)

- [x] Все 29 инструкций покрыты форматами
- [x] cond (2 трита) — unconditional, NEVER и 6 условий по флагам
- [x] Три синтаксические формы LOAD/STORE — один opcode
- [x] Имена регистров: R-40..R40 + псевдонимы (sp, zr, gp, tp, irq, irm, psw)
- [x] Числовые литералы: десятичные, 0t, 0v
- [x] CharTable: 1 символ = 1 трайт, по умолчанию пробел + A-Z
- [x] Двухпроходный парсер (метки могут использоваться до определения)
- [x] Проверка границ imm
- [x] Комментарии `;`
- [x] Директивы: .word, .tryte, .bitryte, .third, .tfloat, .tdouble
- [x] ✅ **cond на уровне синтаксиса** — суффикс `.LT`, `.EQ`, `.GT`, `.NOP`, `.OLT`, `.OEQ`, `.OGT`. Без суффикса = unconditional.
- [x] ✅ **Формат .ter** — потрайтово, каждый трайт = ushort LE со смещением +9841 (-9841→0, 0→9841, +9841→19682).
