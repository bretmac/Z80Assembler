namespace Z80Assembler;

internal enum OperandKind
{
    /// <summary>An expression: n, nn, label.</summary>
    Immediate,
    /// <summary>A B C D E H L I R IXH IXL IYH IYL.</summary>
    Reg8,
    /// <summary>AF AF' BC DE HL SP IX IY.</summary>
    Reg16,
    /// <summary>(BC) (DE) (HL) (SP) (C).</summary>
    IndirectReg,
    /// <summary>(IX+d) / (IY+d); <see cref="Operand.Expr"/> holds the signed displacement.</summary>
    Indexed,
    /// <summary>(nn): an expression in brackets.</summary>
    Memory,
}

internal sealed class Operand
{
    public OperandKind Kind { get; private init; }
    /// <summary>Canonical register name (upper case) for register / indirect / indexed operands.</summary>
    public string Reg { get; private init; } = "";
    /// <summary>Expression text for immediate, memory and indexed operands.</summary>
    public string Expr { get; private init; } = "";
    public string Raw { get; private init; } = "";

    private static readonly Dictionary<string, string> Reg8Names = new(StringComparer.Ordinal)
    {
        ["A"] = "A", ["B"] = "B", ["C"] = "C", ["D"] = "D", ["E"] = "E", ["H"] = "H", ["L"] = "L",
        ["I"] = "I", ["R"] = "R",
        ["IXH"] = "IXH", ["XH"] = "IXH", ["HX"] = "IXH",
        ["IXL"] = "IXL", ["XL"] = "IXL", ["LX"] = "IXL",
        ["IYH"] = "IYH", ["YH"] = "IYH", ["HY"] = "IYH",
        ["IYL"] = "IYL", ["YL"] = "IYL", ["LY"] = "IYL",
    };

    private static readonly HashSet<string> Reg16Names = new(StringComparer.Ordinal) { "AF", "BC", "DE", "HL", "SP", "IX", "IY" };
    private static readonly HashSet<string> IndirectNames = new(StringComparer.Ordinal) { "BC", "DE", "HL", "SP", "C" };

    public static readonly string[] Conditions = ["NZ", "Z", "NC", "C", "PO", "PE", "P", "M"];

    /// <summary>Register and condition names can't be used as symbols, since operands would be ambiguous.</summary>
    public static bool IsReservedWord(string name)
    {
        var up = name.ToUpperInvariant();
        return Reg8Names.ContainsKey(up) || Reg16Names.Contains(up) || Conditions.Contains(up);
    }

    public bool IsReg8(string name) => Kind == OperandKind.Reg8 && Reg == name;
    public bool IsReg16(string name) => Kind == OperandKind.Reg16 && Reg == name;
    public bool IsIndirect(string name) => Kind == OperandKind.IndirectReg && Reg == name;

    /// <summary>Index of a condition code (NZ=0 .. M=7) or -1.</summary>
    public int ConditionIndex => Array.IndexOf(Conditions, Raw.ToUpperInvariant());

    public static Operand Parse(string raw)
    {
        var s = raw.Trim();
        var up = s.ToUpperInvariant();

        if (Reg8Names.TryGetValue(up, out var r8)) return new Operand { Kind = OperandKind.Reg8, Reg = r8, Raw = s };
        if (up == "AF'") return new Operand { Kind = OperandKind.Reg16, Reg = "AF'", Raw = s };
        if (Reg16Names.Contains(up)) return new Operand { Kind = OperandKind.Reg16, Reg = up, Raw = s };

        if (SourceText.TryUnwrapBrackets(s, out var inner))
        {
            var innerUp = inner.ToUpperInvariant();
            if (IndirectNames.Contains(innerUp)) return new Operand { Kind = OperandKind.IndirectReg, Reg = innerUp, Raw = s };
            if (innerUp is "IX" or "IY") return new Operand { Kind = OperandKind.Indexed, Reg = innerUp, Expr = "0", Raw = s };
            if (innerUp.Length > 2 && innerUp[..2] is "IX" or "IY")
            {
                var rest = inner[2..].TrimStart();
                if (rest.Length > 0 && rest[0] is '+' or '-')
                    return new Operand { Kind = OperandKind.Indexed, Reg = innerUp[..2], Expr = rest, Raw = s };
            }
            return new Operand { Kind = OperandKind.Memory, Expr = inner, Raw = s };
        }

        return new Operand { Kind = OperandKind.Immediate, Expr = s, Raw = s };
    }
}
