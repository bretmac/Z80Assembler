namespace Z80Assembler;

/// <summary>An error in the source being assembled; reported against the current line.</summary>
public sealed class AsmException(string message) : Exception(message);

/// <summary>One line of source, remembering where it came from (file and line, plus macro context).</summary>
public sealed record SourceLine(string Text, string File, int LineNumber, string? Context = null);

public sealed record Diagnostic(string File, int Line, string Message, bool IsWarning, string? Context)
{
    public override string ToString() =>
        $"{File}({Line}): {(IsWarning ? "warning" : "error")}: {Message}{(Context is null ? "" : $" [{Context}]")}";
}

/// <summary>A line of the listing: source text, address (if it generated any) and the bytes produced.</summary>
public sealed record ListingLine(SourceLine Source, int? Address, byte[] Bytes);

public sealed record SymbolInfo(string Name, long Value, bool IsVariable);

public sealed class AssemblerOptions
{
    public List<string> IncludePaths { get; } = [];
    public Dictionary<string, long> Defines { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool CaseSensitive { get; set; }
    /// <summary>TASM-style expressions: binary operators evaluate strictly left to right, with no precedence.</summary>
    public bool LeftToRightExpressions { get; set; }
    public int MaxPasses { get; set; } = 30;
}

public sealed class AssemblyResult
{
    public required byte[] Memory { get; init; }
    public required bool[] Written { get; init; }
    /// <summary>Lowest address written, or -1 if nothing was produced.</summary>
    public int Start { get; init; } = -1;
    /// <summary>Highest address written, or -1 if nothing was produced.</summary>
    public int End { get; init; } = -1;
    public int? EntryPoint { get; init; }
    public int Passes { get; init; }
    public required List<Diagnostic> Diagnostics { get; init; }
    public required List<ListingLine> Listing { get; init; }
    public required List<SymbolInfo> Symbols { get; init; }
    public required List<string> Messages { get; init; }

    public bool HasErrors => Diagnostics.Any(d => !d.IsWarning);

    public IEnumerable<Diagnostic> Errors => Diagnostics.Where(d => !d.IsWarning);
    public IEnumerable<Diagnostic> Warnings => Diagnostics.Where(d => d.IsWarning);

    /// <summary>The bytes from <see cref="Start"/> to <see cref="End"/>, with unwritten gaps set to <paramref name="fill"/>.</summary>
    public byte[] ToBinary(byte fill = 0)
    {
        if (Start < 0) return [];
        var bytes = new byte[End - Start + 1];
        for (var a = Start; a <= End; a++)
            bytes[a - Start] = Written[a] ? Memory[a] : fill;
        return bytes;
    }
}
