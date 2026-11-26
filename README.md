# Z80Assembler

A multi-pass Z80 assembler (.NET 10) that produces a raw binary or Intel HEX file, with optional listing and symbol files.

```
Z80Assembler game.asm -o game.bin -l game.lst -s game.sym -I include -D DEBUG
Z80Assembler game.asm --hex
```

Run `Z80Assembler --help` for every option. Errors are written as `file(line): error: message`.

## Solution layout

Open `Z80Assembler.sln` in Visual Studio, or use the `dotnet` CLI from this folder.

| Path | Contents |
|---|---|
| `Z80Assembler/` | The assembler: console app and `Assembler` class |
| `Z80Assembler.Tests/` | NUnit tests, with test programs and reference binaries in `TestData/` |
| `../Z80Disassembler/` | The disassembler, which has its own solution. `Z80Assembler.Tests` references it for the round-trip tests, and it builds automatically |
| `Test-RoundTrip.ps1` | Disassembles any binary, reassembles it and compares the result |

```powershell
dotnet build Z80Assembler.sln
```
```powershell
dotnet test Z80Assembler.sln
```
```powershell
dotnet run --project Z80Assembler -- game.asm -o game.bin
```

To assemble from code, create one `Assembler` per program. Call `Assemble(path)` for a file or `AssembleSource(text, virtualPath)` for text in memory. Then use `ToBinary()`, `Errors`, `Listing` and `Symbols` on the result.

## Source syntax

- **Labels:** `name:` or `name::`, or a name in column 0 without a colon. Labels that start with `.` are local to the last global label (`.loop` becomes `start.loop`).
- **Comments:** `;` anywhere on a line, or `*` in column 0.
- **Case:** Mnemonics, directives and registers are case-insensitive. Symbols are case-insensitive too, unless you pass `--case-sensitive`.
- **Directive prefixes:** You can write directives with a leading `.` or `#`, such as `.org`, `.db` or `#include`.
- **Numbers:** `123`, `123d`, `$FF`, `#FF`, `0xFF`, `0FFh`, `%1010`, `0b1010`, `1010b`, `17o`, `17q`, `'A'`, `"AB"`.
- **Expressions:** C-style operators: `|| && | ^ & == != < <= > >= << >> + - * / % ~ !`. The word forms `OR XOR AND SHL SHR MOD NOT HIGH LOW EQ NE LT LE GT GE` also work. `$` is the current address.
- **Operands:** `(nn)` and `[nn]` are memory operands. `(IX+d)`, `(IX-d)` and `(IX)` are indexed operands.

## Instructions

The full documented Z80 set, plus these undocumented instructions:

- `IXH`/`IXL`/`IYH`/`IYL`, also written `XH`, `HX`, `LX` and so on.
- `SLL` (also written `SL1` or `SLI`).
- `IN (C)` / `IN F,(C)` and `OUT (C),0`.
- The DDCB copy forms, such as `RLC (IX+d),B` and `SET 3,(IY+d),A`.

These shorthand forms are also accepted:

- `ADD A,r` and `ADD r` are equivalent, and so are `SUB A,r` and `SUB r`.
- `PUSH BC,DE,HL` pushes several register pairs.
- `JP HL` means `JP (HL)`.
- `RST 1` through `RST 7` mean `RST $08` through `RST $38`.

## Directives

| Directive | Purpose |
|---|---|
| `ORG addr` | Set the address |
| `PHASE addr` / `DEPHASE` (`DISP` / `ENT`) | Assemble for another address while output continues in place |
| `name EQU v`, `name = v` | Constant |
| `name DEFL v`, `name SET v`, `name := v` | Redefinable symbol |
| `DB` `DEFB` `BYTE` `DM` `DEFM` `TEXT` `ASCII` | Bytes and strings. In double-quoted strings, `\n \r \t \0 \\ \"` are escapes. `"abc"+80h` adds to the last character |
| `DW` `DEFW` `WORD` / `DD` `DEFD` `DWORD` | 16-bit / 32-bit little-endian values |
| `DZ` `ASCIZ` / `DC` | Zero-terminated string / last character with bit 7 set |
| `DS` `DEFS` `BLOCK` `RMEM` `n[,fill]` | Reserve n bytes, filled with the fill value |
| `ALIGN n[,fill]` | Pad to a multiple of n |
| `INCLUDE "file"` | Include a source file. Searched in the including file's folder, then the `-I` folders, then the current folder |
| `INCBIN "file"[,offset[,length]]` (`BINARY`) | Include a binary file |
| `IF` `IFE` `IFDEF` `IFNDEF` `IFB` `IFNB` / `ELSEIF` / `ELSE` / `ENDIF` (`COND`/`ENDC`) | Conditional assembly |
| `name MACRO p1,p2=default` … `ENDM`, or `MACRO name p1,p2` | Macro definition |
| `LOCAL a,b` | Labels that are unique to each macro expansion (first lines of a macro) |
| `EXITM` | Leave the macro early |
| `REPT n` … `ENDR` (`REPEAT`, `DUP`/`EDUP`) | Repeat a block n times |
| `IRP p,<a,b,c>` … `ENDM` | Repeat a block once for each value |
| `ASSERT expr[,"msg"]`, `ERROR "msg"`, `WARNING "msg"`, `DISPLAY "text",expr` | Checks and messages |
| `END [entry]` | Stop assembling; the entry point goes in the HEX file |
| `#define NAME text` / `#undef NAME` | TASM / C style whole-word text replacement in later lines (no parameters). A `#define` with no text just makes NAME defined for `IFDEF` |
| `TITLE` `PAGE` `LIST` `NOLIST` `NAME` `.Z80` `PUBLIC` … | Accepted and ignored |

### TASM sources

TASM directives such as `.ORG`, `.BYTE`, `.WORD`, `.TEXT`, `.EQU`, `#define`, `#include`, `#ifdef` and `#end` all work. TASM has no operator precedence and evaluates expressions strictly left to right, so `1 + 2 * 3` is 9. Pass `--tasm` to get the same results. For example, the well-known commented ZX Spectrum ROM disassembly (`48.asm`) needs it. With `--tasm` the output is identical to the original ROM:

```powershell
dotnet run --project Z80Assembler -- 48.asm --tasm -o 48.bin
```

### Macro parameters

Inside a macro body, parameters are replaced wherever they appear as whole words.

- `label&param` and `param&_suffix` join a parameter to other text.
- `&param` also works inside strings.
- `\1`…`\9` are the arguments by position.
- `\@` is a number that is unique to each expansion.
- Wrap an argument in `<...>` to pass commas inside it.

## Tests

```powershell
dotnet test Z80Assembler.sln
```

The NUnit project has about 580 tests:

| Fixture | What it covers |
|---|---|
| `ExpressionParserTests` | Number formats, character constants, every operator, precedence, `--tasm` left-to-right mode, expression errors |
| `SourceTextTests`, `OperandTests` | Comment stripping, operand splitting, string escapes, how each operand form is classified |
| `InstructionTests` | Each encoder path, undocumented forms, syntax variants, boundary values, invalid instructions |
| `DirectiveTests` | Data directives, `ORG`, `ALIGN`, `PHASE`, `INCBIN`, `END`, `ASSERT`, messages, the listing |
| `SymbolTests` | Label forms, `EQU`/`DEFL`, forward references, local labels, case sensitivity, defines, symbol errors |
| `ConditionalTests` | `IF`/`ELSEIF`/`ELSE`, `IFDEF`, `IFB`, nesting, conditional errors |
| `MacroTests`, `RepeatTests` | Every macro feature, `REPT`/`DUP`/`IRP`, and their warnings and errors |
| `IncludeTests`, `TextDefineTests`, `TasmModeTests` | Include forms and search paths, file encodings, `#define`, TASM mode |
| `RegressionTests` | The programs in `TestData`, described below, plus round trips through the disassembler |

`RegressionTests` uses these files in `Z80Assembler.Tests/TestData`:

| File | What it covers |
|---|---|
| `test.asm` + `test.bin` | Every instruction encoding (`opcodes.inc`: 1,146 lines), alternative syntax, number formats, expression precedence, symbols, local labels, conditionals, every macro feature, `REPT`/`DUP`/`IRP`, every data directive, nested includes, `INCBIN`, `#define`, `PHASE`, ORG gaps and `ASSERT` |
| `tasm.asm` + `tasm.bin` | TASM syntax assembled with `--tasm` |
| `errors.asm` | 34 errors that must each be reported on the right line, with no others |

A `; => xx xx` comment gives the bytes a line must produce. On a macro call, an `INCLUDE`, or the line that closes a `REPT`/`IRP` block, it covers all the bytes produced by the expansion. The tests check all 1,320 of these comments against the listing. They then compare each output byte for byte with its saved `.bin`. They also check that `opcodes.inc` contains every standard encoding the disassembler knows, and round-trip `test.bin` and random 64K images through the disassembler.

After an intended change to `test.asm` or `tasm.asm`, run the tests with `Z80_UPDATE_REFERENCE=1` set to save new reference binaries in the source folder. They are only written if every `; =>` check passes. Then run the tests again without it:

```powershell
$env:Z80_UPDATE_REFERENCE = "1"; dotnet test Z80Assembler.sln; Remove-Item Env:Z80_UPDATE_REFERENCE
```

## Round-trip check

`Z80Disassembler --asm` writes source that this assembler turns back into exactly the same bytes. The script below disassembles a binary, assembles the result and compares the two byte for byte:

```powershell
./Test-RoundTrip.ps1 Z80Assembler.Tests/TestData/test.bin -Org 0x8000
```
```powershell
./Test-RoundTrip.ps1 game.bin -Org 0x8000 -KeepFiles
```

Some byte sequences are a non-standard way of writing an instruction, for example a redundant `DD` prefix or `ED 4C` for `NEG`. The disassembler writes those as `DB`, with the decoded instruction in the comment, so the bytes are preserved.

## How passes work

The assembler repeats passes until no label changes value. That lets you use any symbol before it is defined, including in `IF`, `DS` and `ORG`. `IFDEF` only sees symbols that are defined earlier in the source.
