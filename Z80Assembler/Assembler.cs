using System.Text;

namespace Z80Assembler;

/// <summary>
/// Multi-pass Z80 assembler. Every pass processes the whole source (expanding includes, macros and
/// repeat blocks as it goes); passes repeat until no label changes value, so forward references
/// resolve. Diagnostics, listing and output come from the last pass.
/// </summary>
public sealed partial class Assembler
{
    private sealed class Symbol
    {
        public required string Name;
        public long Value;
        public int Pass;
        public bool IsVariable;
    }

    private sealed record MacroDef(string Name, string[] Params, string?[] Defaults, string[] Locals, List<SourceLine> Body);

    private sealed class LineSource
    {
        public required List<SourceLine> Lines;
        public int Index;
        public int Repeat = 1;
        public int CondDepth;
        public bool IsMacro;
        public bool IsInclude;
    }

    private sealed class Conditional
    {
        public bool ParentActive;
        public bool Active;
        public bool Taken;
        public bool SeenElse;
        public required SourceLine Opened;
    }

    private enum BlockKind { Macro, Rept, Irp }

    private sealed class BlockCollector
    {
        public BlockKind Kind;
        public string Name = "";
        public string[] Params = [];
        public string?[] Defaults = [];
        public long Count;
        public List<string> IrpValues = [];
        public int Depth = 1;
        public List<SourceLine> Body = [];
        public required SourceLine Start;
    }

    internal static readonly HashSet<string> Directives = new(StringComparer.Ordinal)
    {
        "ORG", "EQU", "=", ":=", "DEFL", "PHASE", "DISP", "DEPHASE", "UNPHASE", "ENT",
        "DB", "DEFB", "BYTE", "DM", "DEFM", "TEXT", "ASCII", "DW", "DEFW", "WORD", "DD", "DEFD", "DWORD",
        "DS", "DEFS", "BLOCK", "RMEM", "DZ", "ASCIZ", "STRZ", "DC",
        "INCLUDE", "INCBIN", "BINARY", "END", "ALIGN", "ASSERT", "ERROR", "WARNING", "DISPLAY", "ECHO",
        "MACRO", "ENDM", "ENDMACRO", "MEND", "EXITM", "LOCAL", "REPT", "REPEAT", "DUP", "ENDR", "EDUP", "ENDREP", "IRP",
        "TITLE", "SUBTTL", "PAGE", "EJECT", "LIST", "NOLIST", "NAME", "Z80", "ASEG", "PUBLIC", "GLOBAL", "ENTRY",
        "EXTERN", "EXTRN", "EXT", "DEFINE", "UNDEF",
    };

    internal static readonly HashSet<string> Conditionals = new(StringComparer.Ordinal)
    {
        "IF", "COND", "IFE", "IFDEF", "IFNDEF", "IFB", "IFNB", "ELSE", "ELSEIF", "ELSIF", "ENDIF", "ENDC",
    };

    private static readonly HashSet<string> BlockStarts = new(StringComparer.Ordinal) { "MACRO", "REPT", "REPEAT", "DUP", "IRP" };
    private static readonly HashSet<string> BlockEnds = new(StringComparer.Ordinal) { "ENDM", "ENDMACRO", "MEND", "ENDR", "EDUP", "ENDREP" };
    private static readonly HashSet<string> IgnoredDirectives = new(StringComparer.Ordinal)
    {
        "TITLE", "SUBTTL", "PAGE", "EJECT", "LIST", "NOLIST", "NAME", "Z80", "ASEG", "PUBLIC", "GLOBAL", "ENTRY",
    };

    private const int MaxMacroDepth = 256;
    private const int MaxIncludeDepth = 64;

    private readonly AssemblerOptions _options;
    private readonly Dictionary<string, Symbol> _symbols;
    private readonly Dictionary<string, MacroDef> _macros = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _textDefines;
    private readonly Dictionary<string, List<SourceLine>> _fileCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _binaryCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<LineSource> _sources = new();
    private readonly Stack<Conditional> _conds = new();
    private readonly byte[] _memory = new byte[0x10000];
    private readonly bool[] _written = new bool[0x10000];
    private readonly List<byte> _lineBytes = [];

    private List<Diagnostic> _diagnostics = [];
    private List<ListingLine> _listing = [];
    private List<string> _messages = [];
    private BlockCollector? _collector;
    private SourceLine _line = new("", "<command line>", 0);
    private int _pass;
    private bool _changed;
    private bool _ended;
    private bool _overflowReported;
    private int _pc;          // logical address ($)
    private int _out;         // physical output address (differs from _pc inside PHASE)
    private int _lineStartPc;
    private int? _listValue;
    private int? _entry;
    private int _macroCounter;
    private string _scope = "";

    public Assembler(AssemblerOptions? options = null)
    {
        _options = options ?? new AssemblerOptions();
        var comparer = _options.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        _symbols = new Dictionary<string, Symbol>(comparer);
        _textDefines = new Dictionary<string, string>(comparer);
    }

    /// <summary>
    /// Assembles source text held in memory. <paramref name="virtualPath"/> names it in diagnostics and is the
    /// folder that relative INCLUDE / INCBIN paths are resolved from; the file itself need not exist.
    /// An <see cref="Assembler"/> instance assembles one program: create a new one for each.
    /// </summary>
    public AssemblyResult AssembleSource(string source, string virtualPath = "source.asm")
    {
        var path = Path.GetFullPath(virtualPath);
        _fileCache[path] = SplitLines(source, path);
        return Assemble(path);
    }

    private static List<SourceLine> SplitLines(string text, string path)
    {
        var raw = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);
        if (raw.Length > 0 && raw[^1].Length == 0) raw = raw[..^1];
        return raw.Select((t, idx) => new SourceLine(t, path, idx + 1)).ToList();
    }

    /// <summary>Assembles a source file. An <see cref="Assembler"/> instance assembles one program: create a new one for each.</summary>
    public AssemblyResult Assemble(string sourcePath)
    {
        if (_pass > 0) throw new InvalidOperationException("This Assembler has already been used; create a new instance.");
        var path = Path.GetFullPath(sourcePath);
        var converged = false;
        while (_pass < _options.MaxPasses)
        {
            RunPass(path);
            if (_pass >= 2 && !_changed)
            {
                converged = true;
                break;
            }
        }

        if (!converged)
            _diagnostics.Add(new Diagnostic(path, 0, $"Symbol values did not settle after {_pass} passes", false, null));

        var start = Array.IndexOf(_written, true);
        var end = Array.LastIndexOf(_written, true);
        return new AssemblyResult
        {
            Memory = _memory,
            Written = _written,
            Start = start,
            End = end,
            EntryPoint = _entry,
            Passes = _pass,
            Diagnostics = _diagnostics,
            Listing = _listing,
            Messages = _messages,
            Symbols = _symbols.Values
                .Where(s => s.Pass == _pass)
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Select(s => new SymbolInfo(s.Name, s.Value, s.IsVariable))
                .ToList(),
        };
    }

    // ------------------------------------------------------------------ passes

    private void RunPass(string path)
    {
        _pass++;
        _changed = false;
        _ended = false;
        _overflowReported = false;
        _pc = _out = 0;
        _entry = null;
        _scope = "";
        _macroCounter = 0;
        _collector = null;
        _macros.Clear();
        _textDefines.Clear();
        _sources.Clear();
        _conds.Clear();
        Array.Clear(_memory);
        Array.Clear(_written);
        _diagnostics = [];
        _listing = [];
        _messages = [];

        _line = new SourceLine("", "<command line>", 0);
        foreach (var (name, value) in _options.Defines)
        {
            try { DefineSymbol(name, value, variable: false); }
            catch (AsmException e) { Error(e.Message); }
        }

        try
        {
            PushFile(path, isInclude: false);
        }
        catch (AsmException e)
        {
            _diagnostics.Add(new Diagnostic(path, 0, e.Message, false, null));
            return;
        }

        while (!_ended && NextLine() is { } line)
            ProcessLine(line);

        if (_collector is not null)
        {
            _line = _collector.Start;
            Error($"{_collector.Kind.ToString().ToUpperInvariant()} block is not terminated");
        }

        foreach (var c in _conds)
        {
            _line = c.Opened;
            Error("IF without matching ENDIF");
        }
    }

    private SourceLine? NextLine()
    {
        while (_sources.Count > 0)
        {
            var top = _sources.Peek();
            if (top.Index < top.Lines.Count) return top.Lines[top.Index++];
            if (top.Repeat > 1)
            {
                top.Repeat--;
                top.Index = 0;
                continue;
            }
            PopSource();
        }
        return null;
    }

    private void PopSource()
    {
        var src = _sources.Pop();
        if ((src.IsMacro || !src.IsInclude) && _conds.Count > src.CondDepth && _sources.Count > 0)
        {
            Error("IF without matching ENDIF inside macro or repeat block");
            while (_conds.Count > src.CondDepth) _conds.Pop();
        }
    }

    private bool IsActive => _conds.Count == 0 || _conds.Peek().Active;

    // ------------------------------------------------------------------ lines

    private void ProcessLine(SourceLine line)
    {
        _line = line;
        _lineBytes.Clear();
        _lineStartPc = _pc;
        _listValue = null;

        try
        {
            ProcessLineCore(line);
        }
        catch (AsmException e)
        {
            Error(e.Message);
        }

        _listing.Add(new ListingLine(line, _lineBytes.Count > 0 ? _lineStartPc : _listValue, _lineBytes.ToArray()));
    }

    private void ProcessLineCore(SourceLine line)
    {
        var text = SourceText.StripComment(line.Text);

        if (_collector is not null)
        {
            CollectBlockLine(line, text);
            return;
        }

        if (text.Length > 0 && text[0] == '*') return; // old-style full-line comment

        var (label, op, operands) = ParseLine(text);
        var opU = Normalize(op);

        if (opU is "DEFINE" or "UNDEF" && label is null)
        {
            if (IsActive) TextDefine(opU, operands);
            return;
        }

        // As with C's #ifdef, IFDEF/IFNDEF test the name itself, so it must not be replaced.
        if (_textDefines.Count > 0 && opU is not ("IFDEF" or "IFNDEF"))
        {
            var replaced = ReplaceTextDefines(text);
            if (!ReferenceEquals(replaced, text))
            {
                (label, op, operands) = ParseLine(replaced);
                opU = Normalize(op);
            }
        }

        if (opU is not null && Conditionals.Contains(opU))
        {
            if (label is not null && IsActive)
            {
                DefineLabel(label);
                _listValue = _lineStartPc;
            }
            HandleConditional(opU, operands);
            return;
        }

        if (!IsActive || (label is null && op is null)) return;

        _listValue = _lineStartPc;

        switch (opU)
        {
            case "EQU" or "=":
                RequireLabel(label, op!);
                var value = Eval(operands);
                DefineSymbol(label!, value, variable: false);
                _listValue = (int)(value & 0xFFFF);
                return;
            case "DEFL" or ":=":
            case "SET" when label is not null && SourceText.SplitOperands(operands).Count == 1:
                RequireLabel(label, op!);
                var v = Eval(operands);
                DefineSymbol(label!, v, variable: true);
                _listValue = (int)(v & 0xFFFF);
                return;
            case "MACRO":
                BeginMacro(label, operands);
                _listValue = null;
                return;
        }

        // A label on these lines names the address that results from them.
        var labelAfter = opU is "ORG" or "PHASE" or "DISP" or "DEPHASE" or "UNPHASE" or "ENT" or "ALIGN";

        if (label is not null && !labelAfter) DefineLabel(label);

        if (op is not null)
        {
            if (TryDirective(opU!, operands))
            {
                // handled
            }
            else if (TryEncodeInstruction(opU!, operands))
            {
                // handled
            }
            else if (_macros.TryGetValue(op, out var macro) || _macros.TryGetValue(opU!, out macro))
            {
                ExpandMacro(macro, operands);
            }
            else
            {
                throw new AsmException($"Unknown instruction, directive or macro '{op}'");
            }
        }

        if (label is not null && labelAfter)
        {
            DefineLabel(label);
            _listValue = _pc;
        }
    }

    private static void RequireLabel(string? label, string op)
    {
        if (label is null) throw new AsmException($"{op} needs a symbol name");
    }

    /// <summary>Upper-cases a mnemonic/directive and strips a leading '.' or '#' (".org", "#include").</summary>
    private static string? Normalize(string? op)
    {
        if (op is null) return null;
        var up = op.ToUpperInvariant();
        if (up.Length > 1 && up[0] is '.' or '#')
        {
            var stripped = up[1..];
            if (Directives.Contains(stripped) || Conditionals.Contains(stripped) || Mnemonics.Contains(stripped))
                return stripped;
        }
        return up;
    }

    private bool IsKnownOp(string word)
    {
        var n = Normalize(word)!;
        return Directives.Contains(n) || Conditionals.Contains(n) || Mnemonics.Contains(n) || _macros.ContainsKey(word);
    }

    /// <summary>
    /// Splits a comment-free line into label, operation and operand text.
    /// A label is a word followed by ':', any word in column 0 that isn't a known operation,
    /// or a word followed by EQU / = / DEFL / SET / MACRO.
    /// </summary>
    private (string? Label, string? Op, string Operands) ParseLine(string text)
    {
        var i = 0;
        var column0 = text.Length > 0 && !char.IsWhiteSpace(text[0]);
        SkipWs(text, ref i);
        if (i >= text.Length) return (null, null, "");

        string? label = null;
        var first = ReadWord(text, ref i);
        if (first.Length == 0) throw new AsmException($"Cannot parse '{text.Trim()}'");

        if (i < text.Length && text[i] == ':' && !(i + 1 < text.Length && text[i + 1] == '='))
        {
            label = first;
            while (i < text.Length && text[i] == ':') i++;
        }
        else if (column0 && !IsKnownOp(first))
        {
            label = first;
        }
        else if (Normalize(first) is "DEFINE" or "UNDEF")
        {
            // "#define EQU .EQU": the word after #define is the name being defined, not an operation.
        }
        else
        {
            var j = i;
            SkipWs(text, ref j);
            if (j < text.Length && (text[j] == '=' || (text[j] == ':' && j + 1 < text.Length && text[j + 1] == '=')))
            {
                label = first;
            }
            else
            {
                var next = Normalize(ReadWord(text, ref j));
                if (next is "EQU" or "DEFL" or "MACRO" ||
                    (next == "SET" && SourceText.SplitOperands(text[j..]).Count == 1 && text[j..].Trim().Length > 0))
                    label = first;
            }
        }

        if (label is null) return (null, first, text[i..].Trim());

        SkipWs(text, ref i);
        if (i >= text.Length) return (label, null, "");

        string op;
        if (text[i] == '=') { op = "="; i++; }
        else if (text[i] == ':' && i + 1 < text.Length && text[i + 1] == '=') { op = ":="; i += 2; }
        else op = ReadWord(text, ref i);

        if (op.Length == 0) throw new AsmException($"Cannot parse '{text.Trim()}'");
        return (label, op, text[i..].Trim());
    }

    private static void SkipWs(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
    }

    private static string ReadWord(string s, ref int i)
    {
        var start = i;
        while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not (':' or '=' or ',' or ';')) i++;
        return s[start..i];
    }

    // ------------------------------------------------------------------ conditionals

    private void HandleConditional(string op, string operands)
    {
        switch (op)
        {
            case "IF" or "COND" or "IFE" or "IFDEF" or "IFNDEF" or "IFB" or "IFNB":
            {
                var parent = IsActive;
                var cond = parent && EvalCondition(op, operands);
                _conds.Push(new Conditional { ParentActive = parent, Active = cond, Taken = cond, Opened = _line });
                break;
            }
            case "ELSEIF" or "ELSIF":
            {
                var top = CurrentConditional(op);
                if (top.SeenElse) throw new AsmException($"{op} after ELSE");
                if (top.Taken || !top.ParentActive)
                {
                    top.Active = false;
                }
                else
                {
                    top.Active = EvalCondition("IF", operands);
                    top.Taken = top.Active;
                }
                break;
            }
            case "ELSE":
            {
                var top = CurrentConditional(op);
                if (top.SeenElse) throw new AsmException("Duplicate ELSE");
                top.SeenElse = true;
                top.Active = top.ParentActive && !top.Taken;
                top.Taken = true;
                break;
            }
            default: // ENDIF / ENDC
                CurrentConditional(op);
                _conds.Pop();
                break;
        }
    }

    private Conditional CurrentConditional(string op) =>
        _conds.Count > 0 ? _conds.Peek() : throw new AsmException($"{op} without IF");

    private bool EvalCondition(string op, string operands)
    {
        switch (op)
        {
            case "IFDEF":
            case "IFNDEF":
            {
                var name = operands.Trim();
                if (name.Length == 0) throw new AsmException($"{op} needs a symbol name");
                var defined = (_symbols.TryGetValue(Qualify(name), out var s) && s.Pass == _pass)
                              || _macros.ContainsKey(name) || _textDefines.ContainsKey(name);
                return op == "IFDEF" ? defined : !defined;
            }
            case "IFB":
            case "IFNB":
            {
                var t = operands.Trim();
                if (t.Length >= 2 && t[0] == '<' && t[^1] == '>') t = t[1..^1].Trim();
                return op == "IFB" ? t.Length == 0 : t.Length > 0;
            }
            case "IFE":
                return Eval(operands) == 0;
            default:
                return Eval(operands) != 0;
        }
    }

    // ------------------------------------------------------------------ #define

    /// <summary>
    /// TASM / C-preprocessor style "#define NAME replacement text" (whole-word textual substitution
    /// applied to later lines) and "#undef NAME". A define with no text just makes NAME defined for IFDEF.
    /// </summary>
    private void TextDefine(string op, string operands)
    {
        var k = 0;
        while (k < operands.Length && SourceText.IsIdentChar(operands[k])) k++;
        var name = operands[..k];
        if (!IsValidSymbolName(name)) throw new AsmException($"{op} needs a name");
        if (op == "UNDEF")
        {
            _textDefines.Remove(name);
            return;
        }
        if (k < operands.Length && operands[k] == '(')
            throw new AsmException("#define with parameters is not supported; use MACRO instead");
        _textDefines[name] = operands[k..].Trim();
    }

    /// <summary>Replaces whole identifiers outside strings. Returns the same instance if nothing changed.</summary>
    private string ReplaceTextDefines(string text)
    {
        StringBuilder? sb = null;
        var i = 0;
        var copied = 0;
        while (i < text.Length)
        {
            if (SourceText.OpensQuote(text, i)) { i = SourceText.SkipString(text, i); continue; }
            if (char.IsDigit(text[i]))
            {
                while (i < text.Length && char.IsLetterOrDigit(text[i])) i++;
                continue;
            }
            if (SourceText.IsIdentStart(text[i]))
            {
                var end = ScanIdent(text, i);
                if (_textDefines.TryGetValue(text[i..end], out var rep))
                {
                    sb ??= new StringBuilder(text.Length + 16);
                    sb.Append(text, copied, i - copied).Append(rep);
                    copied = end;
                }
                i = end;
                continue;
            }
            i++;
        }
        if (sb is null) return text;
        sb.Append(text, copied, text.Length - copied);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ symbols

    private string Qualify(string name) =>
        name.Length > 1 && name[0] == '.' ? _scope + name : name;

    private void DefineLabel(string name)
    {
        if (name[0] != '.' && !name.StartsWith("??", StringComparison.Ordinal)) _scope = name;
        DefineSymbol(name, _pc, variable: false);
    }

    private void DefineSymbol(string name, long value, bool variable)
    {
        if (!IsValidSymbolName(name)) throw new AsmException($"Invalid symbol name '{name}'");
        if (Operand.IsReservedWord(name)) throw new AsmException($"'{name}' is a register or condition name and can't be used as a symbol");

        var key = Qualify(name);
        if (_symbols.TryGetValue(key, out var sym))
        {
            if (sym.Pass == _pass && (!variable || !sym.IsVariable))
                throw new AsmException($"Symbol '{name}' is already defined");
            if (!variable && sym.Value != value) _changed = true;
            sym.Value = value;
            sym.Pass = _pass;
            sym.IsVariable = variable;
        }
        else
        {
            _symbols[key] = new Symbol { Name = key, Value = value, Pass = _pass, IsVariable = variable };
            _changed = true;
        }
    }

    private static bool IsValidSymbolName(string name) =>
        name.Length > 0 && SourceText.IsIdentStart(name[0]) && name.All(SourceText.IsIdentChar);

    private long? Lookup(string name)
    {
        if (_symbols.TryGetValue(Qualify(name), out var sym)) return sym.Value;
        Error($"Undefined symbol '{name}'");
        return null;
    }

    private long Eval(string expr) =>
        ExpressionParser.Evaluate(expr, Lookup, _lineStartPc, _options.LeftToRightExpressions);

    // ------------------------------------------------------------------ diagnostics

    private void Error(string message) =>
        _diagnostics.Add(new Diagnostic(_line.File, _line.LineNumber, message, false, _line.Context));

    private void Warning(string message) =>
        _diagnostics.Add(new Diagnostic(_line.File, _line.LineNumber, message, true, _line.Context));

    // ------------------------------------------------------------------ output

    private void Emit(byte b)
    {
        if (_out > 0xFFFF && !_overflowReported)
        {
            Error("Code extends beyond address $FFFF");
            _overflowReported = true;
        }
        var a = _out & 0xFFFF;
        _memory[a] = b;
        _written[a] = true;
        _out++;
        _pc++;
        _lineBytes.Add(b);
    }

    private void EmitByte(long v)
    {
        if (v is < -128 or > 255) Error($"Value {v} (${v & 0xFFFFFFFF:X}) does not fit in a byte");
        Emit((byte)v);
    }

    private void EmitWord(long v)
    {
        if (v is < -32768 or > 65535) Error($"Value {v} (${v & 0xFFFFFFFF:X}) does not fit in a word");
        Emit((byte)v);
        Emit((byte)(v >> 8));
    }

    // ------------------------------------------------------------------ directives

    private bool TryDirective(string op, string operands)
    {
        switch (op)
        {
            case "ORG":
                _pc = _out = CheckAddress(Eval(operands));
                _listValue = _pc;
                return true;
            case "PHASE" or "DISP":
                _pc = CheckAddress(Eval(operands));
                _listValue = _pc;
                return true;
            case "DEPHASE" or "UNPHASE" or "ENT":
                _pc = _out;
                _listValue = _pc;
                return true;
            case "DB" or "DEFB" or "BYTE" or "DM" or "DEFM" or "TEXT" or "ASCII":
                EmitData(operands, 1);
                return true;
            case "DW" or "DEFW" or "WORD":
                EmitData(operands, 2);
                return true;
            case "DD" or "DEFD" or "DWORD":
                EmitData(operands, 4);
                return true;
            case "DZ" or "ASCIZ" or "STRZ":
                EmitData(operands, 1);
                Emit(0);
                return true;
            case "DC":
                EmitDc(operands);
                return true;
            case "DS" or "DEFS" or "BLOCK" or "RMEM":
                EmitSpace(operands);
                return true;
            case "ALIGN":
                EmitAlign(operands);
                return true;
            case "INCLUDE":
                IncludeSource(operands);
                return true;
            case "INCBIN" or "BINARY":
                IncludeBinary(operands);
                return true;
            case "END":
                if (operands.Length > 0) _entry = CheckAddress(Eval(operands));
                _ended = true;
                return true;
            case "ASSERT":
                Assert(operands);
                return true;
            case "ERROR":
                Error(FormatMessage(operands, "ERROR"));
                return true;
            case "WARNING":
                Warning(FormatMessage(operands, "WARNING"));
                return true;
            case "DISPLAY" or "ECHO":
                _messages.Add(FormatMessage(operands, ""));
                return true;
            case "REPT" or "REPEAT" or "DUP":
                _collector = new BlockCollector { Kind = BlockKind.Rept, Count = Eval(operands), Start = _line };
                if (_collector.Count < 0) throw new AsmException("Repeat count is negative");
                return true;
            case "IRP":
                BeginIrp(operands);
                return true;
            case "EXITM":
                ExitMacro();
                return true;
            case "ENDM" or "ENDMACRO" or "MEND" or "ENDR" or "EDUP" or "ENDREP":
                throw new AsmException($"{op} without MACRO or REPT");
            case "LOCAL":
                throw new AsmException("LOCAL is only allowed at the start of a macro body");
            case "EXTERN" or "EXTRN" or "EXT":
                throw new AsmException("External symbols are not supported: this assembler produces absolute output");
            default:
                return IgnoredDirectives.Contains(op);
        }
    }

    private static int CheckAddress(long v) =>
        v is >= 0 and <= 0xFFFF ? (int)v : throw new AsmException($"Address {v} is outside $0000-$FFFF");

    private void EmitData(string operands, int size)
    {
        var items = SourceText.SplitOperands(operands);
        if (items.Count == 0) throw new AsmException("Missing data");

        foreach (var item in items)
        {
            if (item.Length == 0) throw new AsmException("Empty data item");

            if (size == 1 && item[0] is '"' or '\'')
            {
                var end = SourceText.SkipString(item, 0);
                var literal = item[..end];
                var rest = item[end..].Trim();
                if (SourceText.TryParseString(literal, out var str))
                {
                    if (rest.Length == 0)
                    {
                        foreach (var ch in str) EmitByte(CharCode(ch));
                        continue;
                    }
                    if (str.Length > 1)
                    {
                        // "text"+$80 style: the expression applies to the final character.
                        foreach (var ch in str[..^1]) EmitByte(CharCode(ch));
                        EmitByte(Eval(QuoteChar(str[^1]) + rest));
                        continue;
                    }
                }
            }

            var v = Eval(item);
            switch (size)
            {
                case 1: EmitByte(v); break;
                case 2: EmitWord(v); break;
                default:
                    for (var k = 0; k < 4; k++) Emit((byte)(v >> (8 * k)));
                    break;
            }
        }
    }

    private static string QuoteChar(char c) => c == '\'' ? "''''" : $"'{c}'";

    private static long CharCode(char c) =>
        c <= 0xFF ? c : throw new AsmException($"Character '{c}' can't be represented in a single byte");

    /// <summary>DC: strings with bit 7 set on their last character.</summary>
    private void EmitDc(string operands)
    {
        foreach (var item in SourceText.SplitOperands(operands))
        {
            if (SourceText.TryParseString(item, out var str) && str.Length > 0)
            {
                for (var k = 0; k < str.Length; k++)
                    EmitByte(CharCode(str[k]) | (k == str.Length - 1 ? 0x80L : 0L));
            }
            else
            {
                EmitByte(Eval(item));
            }
        }
    }

    private void EmitSpace(string operands)
    {
        var parts = SourceText.SplitOperands(operands);
        if (parts.Count is 0 or > 2) throw new AsmException("DS expects a count and an optional fill value");
        var count = Eval(parts[0]);
        var fill = parts.Count > 1 ? Eval(parts[1]) : 0;
        if (count is < 0 or > 0x10000) throw new AsmException($"Invalid DS size {count}");
        for (var k = 0; k < count; k++) EmitByte(fill);
    }

    private void EmitAlign(string operands)
    {
        var parts = SourceText.SplitOperands(operands);
        if (parts.Count is 0 or > 2) throw new AsmException("ALIGN expects a boundary and an optional fill value");
        var boundary = Eval(parts[0]);
        var fill = parts.Count > 1 ? Eval(parts[1]) : 0;
        if (boundary is < 1 or > 0x10000) throw new AsmException($"Invalid ALIGN boundary {boundary}");
        while (_pc % boundary != 0) EmitByte(fill);
    }

    private void Assert(string operands)
    {
        var parts = SourceText.SplitOperands(operands);
        if (parts.Count == 0) throw new AsmException("ASSERT needs an expression");
        if (Eval(parts[0]) == 0)
            Error(parts.Count > 1 ? FormatMessage(string.Join(",", parts.Skip(1)), "") : $"Assertion failed: {parts[0]}");
    }

    /// <summary>Joins string items and expression values (shown as hex and decimal) into a message.</summary>
    private string FormatMessage(string operands, string fallback)
    {
        var parts = SourceText.SplitOperands(operands);
        if (parts.Count == 0) return fallback;
        var sb = new StringBuilder();
        foreach (var p in parts)
        {
            if (SourceText.TryParseString(p, out var s)) sb.Append(s);
            else
            {
                var v = Eval(p);
                sb.Append($"${v & 0xFFFF:X4} ({v})");
            }
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ includes

    private void IncludeSource(string operands)
    {
        var name = SourceText.ParseFileName(operands);
        if (name.Length == 0) throw new AsmException("INCLUDE needs a file name");
        if (_sources.Count(s => s.IsInclude) >= MaxIncludeDepth) throw new AsmException("INCLUDE nesting is too deep (recursive include?)");
        PushFile(ResolvePath(name), isInclude: true);
    }

    private void IncludeBinary(string operands)
    {
        var parts = SourceText.SplitOperands(operands);
        if (parts.Count is 0 or > 3) throw new AsmException("INCBIN expects a file name, optional offset and optional length");
        var path = ResolvePath(SourceText.ParseFileName(parts[0]));
        if (!_binaryCache.TryGetValue(path, out var data))
        {
            data = File.ReadAllBytes(path);
            _binaryCache[path] = data;
        }

        var offset = parts.Count > 1 ? Eval(parts[1]) : 0;
        if (offset < 0 || offset > data.Length) throw new AsmException($"INCBIN offset {offset} is outside the file ({data.Length} bytes)");
        var length = parts.Count > 2 ? Eval(parts[2]) : data.Length - offset;
        if (length < 0 || offset + length > data.Length) throw new AsmException($"INCBIN length {length} runs past the end of the file");

        for (var k = 0; k < length; k++) Emit(data[offset + k]);
    }

    private string ResolvePath(string name)
    {
        if (Path.DirectorySeparatorChar != '\\') name = name.Replace('\\', Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(name))
        {
            if (File.Exists(name)) return Path.GetFullPath(name);
        }
        else
        {
            var candidates = new List<string>();
            var currentDir = Path.GetDirectoryName(_line.File);
            if (!string.IsNullOrEmpty(currentDir)) candidates.Add(currentDir);
            candidates.AddRange(_options.IncludePaths);
            candidates.Add(Directory.GetCurrentDirectory());

            foreach (var dir in candidates)
            {
                var full = Path.GetFullPath(Path.Combine(dir, name));
                if (File.Exists(full)) return full;
            }
        }

        throw new AsmException($"File not found: {name}");
    }

    private void PushFile(string path, bool isInclude)
    {
        if (!_fileCache.TryGetValue(path, out var lines))
        {
            if (!File.Exists(path)) throw new AsmException($"File not found: {path}");
            lines = SplitLines(DecodeSource(File.ReadAllBytes(path)), path);
            _fileCache[path] = lines;
        }

        _sources.Push(new LineSource { Lines = lines, CondDepth = _conds.Count, IsInclude = isInclude });
    }

    /// <summary>Reads UTF-8 (with or without BOM); falls back to Latin-1 so 8-bit characters map to their byte value.</summary>
    private static string DecodeSource(byte[] bytes)
    {
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    // ------------------------------------------------------------------ macros and repeat blocks

    private void BeginMacro(string? label, string operands)
    {
        string name, paramText;
        if (label is not null)
        {
            name = label;
            paramText = operands;
        }
        else
        {
            // "MACRO name p1,p2" form
            var k = 0;
            while (k < operands.Length && !char.IsWhiteSpace(operands[k]) && operands[k] != ',') k++;
            name = operands[..k];
            paramText = operands[k..].TrimStart().TrimStart(',');
        }

        if (!IsValidSymbolName(name)) throw new AsmException($"Invalid macro name '{name}'");

        var names = new List<string>();
        var defaults = new List<string?>();
        foreach (var p in SourceText.SplitOperands(paramText))
        {
            var eq = p.IndexOf('=');
            var pname = (eq >= 0 ? p[..eq] : p).Trim().TrimStart('&', '%');
            if (!IsValidSymbolName(pname)) throw new AsmException($"Invalid macro parameter '{p}'");
            if (Operand.IsReservedWord(pname))
                Warning($"Macro parameter '{pname}' is also a register/condition name; every '{pname}' in the body will be replaced");
            names.Add(pname);
            defaults.Add(eq >= 0 ? p[(eq + 1)..].Trim() : null);
        }

        _collector = new BlockCollector
        {
            Kind = BlockKind.Macro,
            Name = name,
            Params = names.ToArray(),
            Defaults = defaults.ToArray(),
            Start = _line,
        };
    }

    private void BeginIrp(string operands)
    {
        var parts = SourceText.SplitOperands(operands, angleBrackets: true);
        if (parts.Count < 2) throw new AsmException("IRP expects a parameter name and a list of values");
        var name = parts[0].Trim();
        if (!IsValidSymbolName(name)) throw new AsmException($"Invalid IRP parameter '{name}'");

        var values = parts.Skip(1).ToList();
        if (values.Count == 1 && values[0].StartsWith('<') && values[0].EndsWith('>'))
            values = SourceText.SplitOperands(values[0][1..^1], angleBrackets: true);

        _collector = new BlockCollector
        {
            Kind = BlockKind.Irp,
            Params = [name],
            IrpValues = values.Select(StripAngles).ToList(),
            Start = _line,
        };
    }

    private void CollectBlockLine(SourceLine line, string text)
    {
        var c = _collector!;
        foreach (var w in FirstTwoWords(text))
        {
            if (BlockStarts.Contains(w))
            {
                c.Depth++;
                break;
            }
            if (BlockEnds.Contains(w))
            {
                if (--c.Depth == 0)
                {
                    _collector = null;
                    FinishBlock(c);
                    return;
                }
                break;
            }
        }
        c.Body.Add(line);
    }

    private static IEnumerable<string> FirstTwoWords(string text)
    {
        var words = text.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        foreach (var w in words.Take(2))
            yield return Normalize(w.TrimEnd(':'))!;
    }

    private void FinishBlock(BlockCollector c)
    {
        switch (c.Kind)
        {
            case BlockKind.Macro:
            {
                var locals = new List<string>();
                var body = new List<SourceLine>();
                foreach (var l in c.Body)
                {
                    var t = SourceText.StripComment(l.Text).Trim();
                    var words = t.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length > 0 && Normalize(words[0]) == "LOCAL")
                    {
                        locals.AddRange(SourceText.SplitOperands(words.Length > 1 ? words[1] : "").Where(n => n.Length > 0));
                        continue;
                    }
                    body.Add(l);
                }
                if (Mnemonics.Contains(c.Name.ToUpperInvariant()) || Directives.Contains(c.Name.ToUpperInvariant()))
                    Warning($"Macro '{c.Name}' has the same name as a built-in instruction or directive and will never be called");
                _macros[c.Name] = new MacroDef(c.Name, c.Params, c.Defaults, locals.ToArray(), body);
                break;
            }
            case BlockKind.Rept:
                if (c.Count > 0 && c.Body.Count > 0)
                {
                    if (c.Count > 0x100000) throw new AsmException("Repeat count is too large");
                    _sources.Push(new LineSource { Lines = c.Body, Repeat = (int)c.Count, CondDepth = _conds.Count });
                }
                break;
            case BlockKind.Irp:
            {
                var expanded = new List<SourceLine>();
                foreach (var value in c.IrpValues)
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [c.Params[0]] = value };
                    foreach (var l in c.Body)
                        expanded.Add(l with { Text = Substitute(SourceText.StripComment(l.Text), map, [value], 0) });
                }
                if (expanded.Count > 0)
                    _sources.Push(new LineSource { Lines = expanded, CondDepth = _conds.Count });
                break;
            }
        }
    }

    private void ExpandMacro(MacroDef macro, string operands)
    {
        if (_sources.Count(s => s.IsMacro) >= MaxMacroDepth)
            throw new AsmException($"Macro nesting is too deep expanding '{macro.Name}' (recursive macro?)");

        var args = SourceText.SplitOperands(operands, angleBrackets: true).Select(StripAngles).ToList();
        if (args.Count > macro.Params.Length && macro.Params.Length > 0)
            Warning($"Macro '{macro.Name}' takes {macro.Params.Length} argument(s) but {args.Count} were given");

        var uniq = ++_macroCounter;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var k = 0; k < macro.Params.Length; k++)
        {
            var arg = k < args.Count && args[k].Length > 0 ? args[k] : macro.Defaults[k] ?? "";
            map[macro.Params[k]] = arg;
        }
        foreach (var local in macro.Locals)
            map[local] = $"??{local}_{uniq}";

        var context = _line.Context is null
            ? $"macro {macro.Name} called from {Path.GetFileName(_line.File)}({_line.LineNumber})"
            : $"macro {macro.Name}, {_line.Context}";

        var lines = macro.Body
            .Select(l => new SourceLine(Substitute(SourceText.StripComment(l.Text), map, args, uniq), l.File, l.LineNumber, context))
            .ToList();

        _sources.Push(new LineSource { Lines = lines, CondDepth = _conds.Count, IsMacro = true });
    }

    private void ExitMacro()
    {
        if (!_sources.Any(s => s.IsMacro)) throw new AsmException("EXITM outside a macro");
        while (_sources.Count > 0)
        {
            var src = _sources.Pop();
            while (_conds.Count > src.CondDepth) _conds.Pop();
            if (src.IsMacro) break;
        }
    }

    private static string StripAngles(string s)
    {
        s = s.Trim();
        return s.Length >= 2 && s[0] == '<' && s[^1] == '>' ? s[1..^1] : s;
    }

    /// <summary>
    /// Replaces macro parameters in a body line. Parameters are matched as whole identifiers outside strings;
    /// '&amp;' next to a parameter concatenates (label&amp;N), &amp;name also works inside strings,
    /// \name, \1..\9 (positional) and \@ (unique expansion number) are also supported.
    /// </summary>
    private static string Substitute(string text, Dictionary<string, string> map, IReadOnlyList<string> args, int uniq)
    {
        if (map.Count == 0 && args.Count == 0 && !text.Contains('\\')) return text;

        var sb = new StringBuilder(text.Length + 16);
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];

            if (c == '\\' && i + 1 < text.Length)
            {
                var n = text[i + 1];
                if (n == '@')
                {
                    sb.Append(uniq);
                    i += 2;
                    continue;
                }
                if (n is >= '1' and <= '9')
                {
                    var idx = n - '1';
                    sb.Append(idx < args.Count ? args[idx] : "");
                    i += 2;
                    continue;
                }
                if (SourceText.IsIdentStart(n))
                {
                    var end = ScanIdent(text, i + 1);
                    if (map.TryGetValue(text[(i + 1)..end], out var rep))
                    {
                        sb.Append(rep);
                        i = end;
                        continue;
                    }
                }
            }

            if (SourceText.OpensQuote(text, i))
            {
                var end = SourceText.SkipString(text, i);
                sb.Append(SubstituteInString(text[i..end], map));
                i = end;
                continue;
            }

            if (char.IsDigit(c))
            {
                // Numbers such as 0FFh must not be treated as identifiers.
                var end = i;
                while (end < text.Length && char.IsLetterOrDigit(text[end])) end++;
                sb.Append(text, i, end - i);
                i = end;
                continue;
            }

            if (SourceText.IsIdentStart(c))
            {
                var end = ScanIdent(text, i);
                var ident = text[i..end];
                if (map.TryGetValue(ident, out var rep))
                {
                    if (sb.Length > 0 && sb[^1] == '&') sb.Length--;
                    sb.Append(rep);
                    i = end;
                    if (i + 1 < text.Length && text[i] == '&' && SourceText.IsIdentChar(text[i + 1])) i++;
                }
                else
                {
                    sb.Append(ident);
                    i = end;
                }
                continue;
            }

            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static string SubstituteInString(string literal, Dictionary<string, string> map)
    {
        if (!literal.Contains('&')) return literal;
        var sb = new StringBuilder();
        for (var i = 0; i < literal.Length; i++)
        {
            if (literal[i] == '&' && i + 1 < literal.Length && SourceText.IsIdentStart(literal[i + 1]))
            {
                var end = ScanIdent(literal, i + 1);
                if (map.TryGetValue(literal[(i + 1)..end], out var rep))
                {
                    sb.Append(rep);
                    i = end - 1;
                    continue;
                }
            }
            sb.Append(literal[i]);
        }
        return sb.ToString();
    }

    private static int ScanIdent(string s, int i)
    {
        while (i < s.Length && SourceText.IsIdentChar(s[i])) i++;
        return i;
    }
}
