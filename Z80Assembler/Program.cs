using System.Globalization;
using System.Text;
using Z80Assembler;

const string Usage = """
    Z80 assembler

    Usage: Z80Assembler <source.asm> [options]

    Options:
      -o, --output <file>     Output file (default: source name with .bin, or .hex with --hex)
          --hex               Write Intel HEX instead of a raw binary
      -l, --listing <file>    Write a listing file
      -s, --symbols <file>    Write a symbol file (NAME EQU $xxxx)
      -I, --include <dir>     Add a directory to search for INCLUDE / INCBIN files (repeatable)
      -D, --define <name[=v]> Define a symbol before assembly (default value 1, repeatable)
          --fill <byte>       Value for gaps between ORG blocks in binary output (default 0)
          --case-sensitive    Treat symbol names as case-sensitive (default: case-insensitive)
          --tasm              TASM expression rules: operators evaluate left to right with no
                              precedence (so 1 + 2 * 3 = 9)
      -h, --help              Show this help

    The binary covers the lowest to the highest address written.
    """;

string? source = null, output = null, listing = null, symbolFile = null;
var hex = false;
byte fill = 0;
var options = new AssemblerOptions();

try
{
    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        string Value() => i + 1 < args.Length && args[i + 1].Length > 0
            ? args[++i]
            : throw new ArgumentException(
                $"Missing value for {arg}. If you typed a $ number in PowerShell, quote it ('$C000') or use 0xC000 / C000h.");

        switch (arg)
        {
            case "-h" or "--help" or "/?":
                Console.WriteLine(Usage);
                return 0;
            case "-o" or "--output":
                output = Value();
                break;
            case "--hex":
                hex = true;
                break;
            case "-l" or "--listing":
                listing = Value();
                break;
            case "-s" or "--symbols":
                symbolFile = Value();
                break;
            case "-I" or "--include":
                options.IncludePaths.Add(Path.GetFullPath(Value()));
                break;
            case "-D" or "--define":
            {
                var def = Value();
                var eq = def.IndexOf('=');
                var name = eq >= 0 ? def[..eq] : def;
                var value = eq >= 0 ? ExpressionValue(def[(eq + 1)..]) : 1;
                options.Defines[name] = value;
                break;
            }
            case "--fill":
                fill = (byte)ExpressionValue(Value());
                break;
            case "--case-sensitive":
                options.CaseSensitive = true;
                break;
            case "--tasm":
                options.LeftToRightExpressions = true;
                break;
            default:
                if (arg.StartsWith("-I", StringComparison.Ordinal) && arg.Length > 2)
                    options.IncludePaths.Add(Path.GetFullPath(arg[2..]));
                else if (arg.StartsWith("-D", StringComparison.Ordinal) && arg.Length > 2)
                {
                    var def = arg[2..];
                    var eq = def.IndexOf('=');
                    options.Defines[eq >= 0 ? def[..eq] : def] = eq >= 0 ? ExpressionValue(def[(eq + 1)..]) : 1;
                }
                else if (arg.StartsWith('-') && arg.Length > 1)
                    throw new ArgumentException($"Unknown option {arg}");
                else if (source is not null)
                    throw new ArgumentException("Only one source file may be given");
                else
                    source = arg;
                break;
        }
    }

    if (source is null)
    {
        Console.Error.WriteLine(Usage);
        return 1;
    }
    if (!File.Exists(source)) throw new ArgumentException($"Source file not found: {source}");

    var result = new Assembler(options).Assemble(source);

    foreach (var m in result.Messages) Console.WriteLine(m);
    foreach (var d in result.Diagnostics.OrderBy(d => d.IsWarning))
        (d.IsWarning ? Console.Out : Console.Error).WriteLine(d);

    var errors = result.Diagnostics.Count(d => !d.IsWarning);
    var warnings = result.Diagnostics.Count - errors;

    if (listing is not null) File.WriteAllText(listing, BuildListing(result));
    if (symbolFile is not null) File.WriteAllText(symbolFile, BuildSymbols(result));

    if (errors > 0)
    {
        Console.Error.WriteLine($"{errors} error(s), {warnings} warning(s). No output written.");
        if (!options.LeftToRightExpressions && result.Diagnostics.Any(d => d.Message.Contains("does not fit")))
            Console.Error.WriteLine("Hint: if this source was written for TASM (which has no operator precedence), try --tasm.");
        return 1;
    }

    output ??= Path.ChangeExtension(source, hex ? ".hex" : ".bin");
    if (result.Start < 0)
    {
        File.WriteAllBytes(output, []);
        Console.WriteLine($"No code generated. Wrote empty {output}");
        return 0;
    }

    if (hex) File.WriteAllText(output, BuildIntelHex(result));
    else File.WriteAllBytes(output, result.ToBinary(fill));

    Console.WriteLine($"Assembled {result.Written.Count(w => w)} bytes, ${result.Start:X4}-${result.End:X4}, " +
                      $"{result.Passes} passes, {warnings} warning(s) -> {output}");
    return 0;
}
catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or AsmException)
{
    Console.Error.WriteLine("Error: " + ex.Message);
    return 1;
}

static long ExpressionValue(string s)
{
    s = s.Trim();
    if (s.StartsWith('$') || s.StartsWith('#')) return long.Parse(s[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return long.Parse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    if (s.EndsWith('h') || s.EndsWith('H')) return long.Parse(s[..^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
        ? v
        : throw new ArgumentException($"Invalid number '{s}'");
}

static string BuildListing(AssemblyResult result)
{
    const int bytesPerLine = 4;
    const int maxBytes = 32;
    var sb = new StringBuilder();
    string? lastFile = null;

    foreach (var line in result.Listing)
    {
        if (line.Source.File != lastFile && line.Source.Context is null)
        {
            lastFile = line.Source.File;
            sb.AppendLine($"; ---- {lastFile}");
        }

        var addr = line.Address is { } a ? a.ToString("X4") : "    ";
        var shown = line.Bytes.Take(maxBytes).ToArray();
        var first = string.Join(' ', shown.Take(bytesPerLine).Select(b => b.ToString("X2")));
        var marker = line.Source.Context is null ? ' ' : '+';
        sb.AppendLine($"{line.Source.LineNumber,6}{marker} {addr}  {first,-11}  {line.Source.Text}");

        for (var k = bytesPerLine; k < shown.Length; k += bytesPerLine)
        {
            var more = string.Join(' ', shown.Skip(k).Take(bytesPerLine).Select(b => b.ToString("X2")));
            sb.AppendLine($"{"",7} {(line.Address + k) & 0xFFFF:X4}  {more}");
        }
        if (line.Bytes.Length > maxBytes)
            sb.AppendLine($"{"",7}       ... {line.Bytes.Length - maxBytes} more byte(s)");
    }

    sb.AppendLine();
    sb.AppendLine("; ---- symbols");
    sb.Append(BuildSymbols(result));
    return sb.ToString();
}

static string BuildSymbols(AssemblyResult result)
{
    var sb = new StringBuilder();
    foreach (var s in result.Symbols.Where(s => !s.Name.StartsWith("??", StringComparison.Ordinal)))
        sb.AppendLine($"{s.Name,-32} {(s.IsVariable ? "DEFL" : "EQU ")} ${s.Value & 0xFFFF:X4}");
    return sb.ToString();
}

static string BuildIntelHex(AssemblyResult result)
{
    var sb = new StringBuilder();
    var a = result.Start;
    while (a <= result.End)
    {
        if (!result.Written[a]) { a++; continue; }
        var start = a;
        var data = new List<byte>();
        while (a <= result.End && result.Written[a] && data.Count < 16) data.Add(result.Memory[a++]);
        AppendHexRecord(sb, start, 0x00, data);
    }
    if (result.EntryPoint is { } entry)
        AppendHexRecord(sb, 0, 0x05, [0, 0, (byte)(entry >> 8), (byte)entry]);
    AppendHexRecord(sb, 0, 0x01, []);
    return sb.ToString();
}

static void AppendHexRecord(StringBuilder sb, int address, byte type, List<byte> data)
{
    var sum = data.Count + (address >> 8) + (address & 0xFF) + type + data.Sum(b => b);
    sb.Append(':')
      .Append(data.Count.ToString("X2"))
      .Append(address.ToString("X4"))
      .Append(type.ToString("X2"));
    foreach (var b in data) sb.Append(b.ToString("X2"));
    sb.Append(((byte)-sum).ToString("X2")).Append('\n');
}
