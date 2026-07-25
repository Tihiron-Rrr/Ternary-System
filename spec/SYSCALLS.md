# T3A System Call Convention

> Соглашение о системных вызовах для архитектуры T3A.
> Номера syscall'ов соответствуют номерам Linux (где применимо).

---

## 1. Механизм вызова

Системный вызов выполняется через инструкцию `TRAP 4`:

```asm
MOV scr, <номер_функции>  ; SCR = R-33
MOV s0, <arg1>            ; аргумент 1
MOV s1, <arg2>            ; аргумент 2
MOV s2, <arg3>            ; аргумент 3
TRAP 4                     ; syscall
; результат в a0 (R13)
; код ошибки в a1 (R14, 0 = успех)
```

### Регистры при вызове

| Регистр | Назначение |
|---------|------------|
| `scr` (R-33) | Номер системного вызова |
| `s0` (R-22) | Аргумент 1 |
| `s1` (R-21) | Аргумент 2 |
| `s2` (R-20) | Аргумент 3 |
| `s3` (R-19) | Аргумент 4 |
| `s4` (R-18) | Аргумент 5 |
| `a0` (R-13) | Возвращаемое значение |
| `a1` (R-14) | Код ошибки (0 = успех) |

### Что происходит внутри TRAP

1. Процессор сохраняет PC и PSW на стек
2. Переключается в S-mode
3. Переходит к вектору 4 (syscall handler в ROM/RAM)

### Обработчик syscall (в ядре)

```asm
syscall_handler:
    ; SCR уже содержит номер syscall (сохранён как часть регистров)
    ; s0..s4 содержат аргументы
    CMP scr, 1
    B.EQ handle_write
    CMP scr, 2
    B.EQ handle_read
    CMP scr, 6
    B.EQ handle_exit
    ; ... остальные
    MOV a0, zr          ; по умолчанию возвращаем 0
    MOV a1, zr
    IRET
```

---

## 2. Таблица системных вызовов

| SCR | Имя | Аргументы | Описание | Аналог Linux |
|-----|-----|-----------|----------|--------------|
| 0 | `yield` | — | Отдать квант времени планировщику | `sched_yield` |
| 1 | `write` | s0=fd, s1=buf, s2=count | Запись в файловый дескриптор | `write` |
| 2 | `read` | s0=fd, s1=buf, s2=count | Чтение из файлового дескриптора | `read` |
| 3 | `open` | s0=path, s1=flags, s2=mode | Открыть файл | `open` |
| 4 | `close` | s0=fd | Закрыть файловый дескриптор | `close` |
| 5 | `mmap` | s0=addr, s1=len, s2=prot, s3=flags, s4=fd | Отобразить память / выделить память | `mmap` |
| 6 | `exit` | s0=code | Завершить текущий процесс | `exit` |
| 7 | `sbrk` | s0=increment | Изменить размер кучи (data segment) | `sbrk` |
| 8 | `ioctl` | s0=fd, s1=request, s2=arg | Управление устройством | `ioctl` |
| 9 | `getpid` | — | Получить PID текущего процесса | `getpid` |
| 10 | `fork` | — | Создать процесс (будущее) | `fork` |
| 11 | `exec` | s0=path, s1=args | Заменить процесс (будущее) | `execve` |
| 12 | `waitpid` | s0=pid, s1=status, s2=options | Ожидать процесс (будущее) | `waitpid` |
| 13 | `kill` | s0=pid, s1=sig | Отправить сигнал (будущее) | `kill` |
| 14 | `brk` | s0=addr | Установить границу кучи | `brk` |

> Номера до 13 соответствуют номерам syscall'ов в Linux/x86_64.
> В VM пока реализовать: yield (0), write (1), read (2), exit (6).

---

## 3. Файловые дескрипторы

Стандартные потоки (как в POSIX):

| fd | Назначение | В VM |
|----|------------|------|
| 0 | stdin | Ввод с клавиатуры (или pipe) |
| 1 | stdout | Вывод в консоль VM |
| 2 | stderr | Вывод ошибок в консоль VM |
| 3+ | Файлы | Через хост-файловую систему (в будущем) |

---

## 4. Возврат из syscall

После обработки ядро выполняет `IRET`:
```
POP psw
PC = mem[SP]; SP += 3
```

PSW был сохранён в начале TRAP. При IRET восстанавливается режим U-mode
(если так было до вызова).

---

## 5. Структура обработчика прерываний (скелет)

```asm
; Таблица векторов (первые трайты ROM):
; Каждый вектор — одна инструкция B handler_N
vec0:   B div_zero         ; TRAP 0
vec1:   B page_fault       ; TRAP 1
vec2:   B bad_instr        ; TRAP 2
vec3:   B priv_violation   ; TRAP 3
vec4:   B syscall_handler  ; TRAP 4
vec5:   B timer_irq        ; TRAP 5 (таймер)
vec6:   B ext_irq          ; TRAP 6 (внешнее прерывание 0)
; ...

; Обработчик:
syscall_handler:
    ; SCR = номер syscall (R-33)
    ; Аргументы: s0..s4
    ; Выполнить нужную операцию
    ; Результат: a0, a1 (0 = успех)
    IRET
```

---

## 6. Правила для компилятора

Для компилятора C-подобного языка:

```c
// Пользовательский код вызывает функцию-обёртку:
int sys_write(int fd, const void *buf, int count) {
    int result, error;
    asm {
        MOV scr, 1          // sys_write
        MOV s0, fd
        MOV s1, buf
        MOV s2, count
        TRAP 4
        MOV result, a0
        MOV error, a1
    }
    if (error != 0) errno = error;
    return result;
}
```

---

*T3A System Call Convention v0.1 — часть проекта Ternary Computer.*
