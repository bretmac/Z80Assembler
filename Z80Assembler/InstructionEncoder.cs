namespace Z80Assembler;

/// <summary>Encoding of Z80 instructions, including the undocumented IXH/IXL/IYH/IYL, SLL and DDCB/FDCB copy forms.</summary>
public sealed partial class Assembler
{
    private static readonly Dictionary<string, byte[]> Implied = new(StringComparer.Ordinal)
    {
        ["NOP"] = [0x00], ["RLCA"] = [0x07], ["RRCA"] = [0x0F], ["RLA"] = [0x17], ["RRA"] = [0x1F],
        ["DAA"] = [0x27], ["CPL"] = [0x2F], ["SCF"] = [0x37], ["CCF"] = [0x3F], ["HALT"] = [0x76],
        ["EXX"] = [0xD9], ["DI"] = [0xF3], ["EI"] = [0xFB],
        ["NEG"] = [0xED, 0x44], ["RETN"] = [0xED, 0x45], ["RETI"] = [0xED, 0x4D],
        ["RRD"] = [0xED, 0x67], ["RLD"] = [0xED, 0x6F],
        ["LDI"] = [0xED, 0xA0], ["CPI"] = [0xED, 0xA1], ["INI"] = [0xED, 0xA2], ["OUTI"] = [0xED, 0xA3],
        ["LDD"] = [0xED, 0xA8], ["CPD"] = [0xED, 0xA9], ["IND"] = [0xED, 0xAA], ["OUTD"] = [0xED, 0xAB],
        ["LDIR"] = [0xED, 0xB0], ["CPIR"] = [0xED, 0xB1], ["INIR"] = [0xED, 0xB2], ["OTIR"] = [0xED, 0xB3],
        ["LDDR"] = [0xED, 0xB8], ["CPDR"] = [0xED, 0xB9], ["INDR"] = [0xED, 0xBA], ["OTDR"] = [0xED, 0xBB],
    };

    private static readonly Dictionary<string, int> AluOps = new(StringComparer.Ordinal)
    {
        ["ADD"] = 0, ["ADC"] = 1, ["SUB"] = 2, ["SBC"] = 3, ["AND"] = 4, ["XOR"] = 5, ["OR"] = 6, ["CP"] = 7,
    };

    private static readonly Dictionary<string, int> RotateOps = new(StringComparer.Ordinal)
    {
        ["RLC"] = 0, ["RRC"] = 1, ["RL"] = 2, ["RR"] = 3, ["SLA"] = 4, ["SRA"] = 5,
        ["SLL"] = 6, ["SL1"] = 6, ["SLI"] = 6, ["SRL"] = 7,
    };

    private static readonly Dictionary<string, int> BitOps = new(StringComparer.Ordinal)
    {
        ["BIT"] = 0x40, ["RES"] = 0x80, ["SET"] = 0xC0,
    };

    internal static readonly HashSet<string> Mnemonics = new(
        Implied.Keys.Concat(AluOps.Keys).Concat(RotateOps.Keys).Concat(BitOps.Keys).Concat(
        [
            "LD", "PUSH", "POP", "EX", "INC", "DEC", "JP", "JR", "DJNZ", "CALL", "RET", "RST", "IM", "IN", "OUT",
        ]),
        StringComparer.Ordinal);

    private bool TryEncodeInstruction(string op, string operandText)
    {
        if (!Mnemonics.Contains(op)) return false;

        var raw = SourceText.SplitOperands(operandText);
        if (raw.Any(r => r.Length == 0)) throw new AsmException($"Missing operand for {op}");
        var ops = raw.Select(Operand.Parse).ToList();

        if (Implied.TryGetValue(op, out var bytes))
        {
            Expect(op, ops, 0);
            foreach (var b in bytes) Emit(b);
            return true;
        }

        if (AluOps.TryGetValue(op, out var alu)) { EncodeAlu(op, alu, ops); return true; }
        if (RotateOps.TryGetValue(op, out var rot)) { EncodeRotate(op, rot, ops); return true; }
        if (BitOps.TryGetValue(op, out var bitBase)) { EncodeBit(op, bitBase, ops); return true; }

        switch (op)
        {
            case "LD": EncodeLd(ops); break;
            case "PUSH": EncodePushPop(op, ops, 0xC5); break;
            case "POP": EncodePushPop(op, ops, 0xC1); break;
            case "EX": EncodeEx(ops); break;
            case "INC": EncodeIncDec(op, ops, 0x03, 0x04); break;
            case "DEC": EncodeIncDec(op, ops, 0x0B, 0x05); break;
            case "JP": EncodeJp(ops); break;
            case "JR": EncodeJr(ops); break;
            case "DJNZ":
                Expect(op, ops, 1);
                Emit(0x10);
                EmitRelative(RequireImmediate(op, ops[0]));
                break;
            case "CALL": EncodeCall(ops); break;
            case "RET": EncodeRet(ops); break;
            case "RST": EncodeRst(ops); break;
            case "IM": EncodeIm(ops); break;
            case "IN": EncodeIn(ops); break;
            case "OUT": EncodeOut(ops); break;
            default: return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ helpers

    private static void Expect(string op, List<Operand> ops, int count)
    {
        if (ops.Count != count)
            throw new AsmException(count == 0 ? $"{op} takes no operands" : $"{op} expects {count} operand(s)");
    }

    private static AsmException Invalid(string op, List<Operand> ops) =>
        new($"Invalid operands for {op}: {string.Join(",", ops.Select(o => o.Raw))}");

    private static string RequireImmediate(string op, Operand o) =>
        o.Kind == OperandKind.Immediate ? o.Expr : throw new AsmException($"{op} expects an address or value, not '{o.Raw}'");

    /// <summary>
    /// Resolves an 8-bit register operand to its 3-bit code: B C D E H L (HL) A, plus IXH/IXL/IYH/IYL
    /// and (IX+d)/(IY+d), which add a DD/FD prefix (and a displacement for the indexed forms).
    /// </summary>
    private static bool TryR(Operand o, out int code, out byte prefix, out string? disp)
    {
        code = -1;
        prefix = 0;
        disp = null;
        switch (o.Kind)
        {
            case OperandKind.Reg8:
                (code, prefix) = o.Reg switch
                {
                    "B" => (0, (byte)0), "C" => (1, (byte)0), "D" => (2, (byte)0), "E" => (3, (byte)0),
                    "H" => (4, (byte)0), "L" => (5, (byte)0), "A" => (7, (byte)0),
                    "IXH" => (4, (byte)0xDD), "IXL" => (5, (byte)0xDD),
                    "IYH" => (4, (byte)0xFD), "IYL" => (5, (byte)0xFD),
                    _ => (-1, (byte)0),
                };
                return code >= 0;
            case OperandKind.IndirectReg when o.Reg == "HL":
                code = 6;
                return true;
            case OperandKind.Indexed:
                code = 6;
                prefix = IndexPrefix(o.Reg);
                disp = o.Expr;
                return true;
            default:
                return false;
        }
    }

    /// <summary>A plain register B C D E H L A (no (HL), no index halves).</summary>
    private static bool TryPlainR(Operand o, out int code) =>
        TryR(o, out code, out var prefix, out _) && prefix == 0 && code != 6;

    private static byte IndexPrefix(string reg) => reg == "IX" ? (byte)0xDD : (byte)0xFD;

    /// <summary>16-bit register pair code: BC=0 DE=1 HL/IX/IY=2 and SP=3 (or AF=3 when <paramref name="afTable"/>).</summary>
    private static bool TryRp(Operand o, bool afTable, out int p, out byte prefix)
    {
        p = -1;
        prefix = 0;
        if (o.Kind != OperandKind.Reg16) return false;
        switch (o.Reg)
        {
            case "BC": p = 0; break;
            case "DE": p = 1; break;
            case "HL": p = 2; break;
            case "IX" or "IY": p = 2; prefix = IndexPrefix(o.Reg); break;
            case "SP" when !afTable: p = 3; break;
            case "AF" when afTable: p = 3; break;
            default: return false;
        }
        return true;
    }

    private void EmitPrefix(byte prefix)
    {
        if (prefix != 0) Emit(prefix);
    }

    private void EmitDisplacement(string? expr)
    {
        if (expr is null) return;
        var v = Eval(expr);
        if (v is < -128 or > 127) Error($"Index displacement {v} is outside -128..127");
        Emit((byte)v);
    }

    /// <summary>Emits a relative jump offset; the offset is relative to the end of the 2-byte instruction.</summary>
    private void EmitRelative(string expr)
    {
        var target = Eval(expr);
        var offset = target - (_pc + 1);
        // The Z80's program counter wraps at 64K, so JR at $FFF0 can reach $0006.
        if (target is >= 0 and <= 0xFFFF && _pc + 1 <= 0x10000) offset = (short)(offset & 0xFFFF);
        if (offset is < -128 or > 127) Error($"Relative jump to ${target & 0xFFFF:X4} is out of range ({offset} bytes)");
        Emit((byte)offset);
    }

    /// <summary>Emits [prefix] opcode [displacement] for an 8-bit register operand.</summary>
    private void EmitR(byte prefix, int opcode, string? disp)
    {
        EmitPrefix(prefix);
        Emit((byte)opcode);
        EmitDisplacement(disp);
    }

    // ------------------------------------------------------------------ LD

    private void EncodeLd(List<Operand> ops)
    {
        Expect("LD", ops, 2);
        var (d, s) = (ops[0], ops[1]);

        if (d.IsReg8("A"))
        {
            if (s.IsIndirect("BC")) { Emit(0x0A); return; }
            if (s.IsIndirect("DE")) { Emit(0x1A); return; }
            if (s.Kind == OperandKind.Memory) { Emit(0x3A); EmitWord(Eval(s.Expr)); return; }
            if (s.IsReg8("I")) { Emit(0xED); Emit(0x57); return; }
            if (s.IsReg8("R")) { Emit(0xED); Emit(0x5F); return; }
        }

        if (s.IsReg8("A"))
        {
            if (d.IsIndirect("BC")) { Emit(0x02); return; }
            if (d.IsIndirect("DE")) { Emit(0x12); return; }
            if (d.Kind == OperandKind.Memory) { Emit(0x32); EmitWord(Eval(d.Expr)); return; }
            if (d.IsReg8("I")) { Emit(0xED); Emit(0x47); return; }
            if (d.IsReg8("R")) { Emit(0xED); Emit(0x4F); return; }
        }

        if (TryR(d, out var dc, out var dp, out var dd))
        {
            if (TryR(s, out var sc, out var sp, out var sd))
            {
                if (dc == 6 && sc == 6) throw Invalid("LD", ops);
                var indexed = dd is not null || sd is not null;
                if (dp != 0 && sp != 0 && (dp != sp || indexed)) throw Invalid("LD", ops);
                // IXH/IXL replace H/L, so they can't be combined with H, L or (HL) in one instruction.
                if (!indexed && (dp | sp) != 0 && ((dp == 0 && dc is 4 or 5 or 6) || (sp == 0 && sc is 4 or 5 or 6)))
                    throw Invalid("LD", ops);
                EmitR((byte)(dp | sp), 0x40 | (dc << 3) | sc, dd ?? sd);
                return;
            }

            if (s.Kind == OperandKind.Immediate)
            {
                EmitR(dp, 0x06 | (dc << 3), dd);
                EmitByte(Eval(s.Expr));
                return;
            }
        }

        if (TryRp(d, afTable: false, out var p, out var prefix))
        {
            if (s.Kind == OperandKind.Immediate)
            {
                EmitPrefix(prefix);
                Emit((byte)(0x01 | (p << 4)));
                EmitWord(Eval(s.Expr));
                return;
            }
            if (s.Kind == OperandKind.Memory)
            {
                if (p == 2)
                {
                    EmitPrefix(prefix);
                    Emit(0x2A);
                }
                else
                {
                    Emit(0xED);
                    Emit((byte)(0x4B | (p << 4)));
                }
                EmitWord(Eval(s.Expr));
                return;
            }
            if (d.Reg == "SP" && TryRp(s, afTable: false, out var sp2, out var sPrefix) && sp2 == 2)
            {
                EmitPrefix(sPrefix);
                Emit(0xF9);
                return;
            }
        }

        if (d.Kind == OperandKind.Memory && TryRp(s, afTable: false, out var ps, out var psPrefix))
        {
            if (ps == 2)
            {
                EmitPrefix(psPrefix);
                Emit(0x22);
            }
            else
            {
                Emit(0xED);
                Emit((byte)(0x43 | (ps << 4)));
            }
            EmitWord(Eval(d.Expr));
            return;
        }

        throw Invalid("LD", ops);
    }

    // ------------------------------------------------------------------ stack and exchange

    private void EncodePushPop(string op, List<Operand> ops, int baseOpcode)
    {
        if (ops.Count == 0) throw new AsmException($"{op} expects a register pair");
        foreach (var o in ops) // PUSH BC,DE,HL is accepted as shorthand
        {
            if (!TryRp(o, afTable: true, out var p, out var prefix)) throw Invalid(op, [o]);
            EmitPrefix(prefix);
            Emit((byte)(baseOpcode | (p << 4)));
        }
    }

    private void EncodeEx(List<Operand> ops)
    {
        Expect("EX", ops, 2);
        var (a, b) = (ops[0], ops[1]);

        if ((a.IsReg16("DE") && b.IsReg16("HL")) || (a.IsReg16("HL") && b.IsReg16("DE"))) { Emit(0xEB); return; }
        if (a.IsReg16("AF") && (b.IsReg16("AF'") || b.IsReg16("AF"))) { Emit(0x08); return; }

        var (sp, reg) = a.IsIndirect("SP") ? (a, b) : (b, a);
        if (sp.IsIndirect("SP") && TryRp(reg, afTable: false, out var p, out var prefix) && p == 2)
        {
            EmitPrefix(prefix);
            Emit(0xE3);
            return;
        }

        throw Invalid("EX", ops);
    }

    // ------------------------------------------------------------------ arithmetic

    private void EncodeAlu(string op, int y, List<Operand> ops)
    {
        if (ops.Count == 2 && ops[0].Kind == OperandKind.Reg16)
        {
            Encode16BitArithmetic(op, ops);
            return;
        }

        // "ADD A,B" and "ADD B" are equivalent (likewise SUB A,B / AND A,B ...).
        if (ops.Count == 2 && ops[0].IsReg8("A")) ops = [ops[1]];
        if (ops.Count != 1) throw Invalid(op, ops);

        var o = ops[0];
        if (TryR(o, out var code, out var prefix, out var disp))
        {
            EmitR(prefix, 0x80 | (y << 3) | code, disp);
            return;
        }
        if (o.Kind == OperandKind.Immediate)
        {
            Emit((byte)(0xC6 | (y << 3)));
            EmitByte(Eval(o.Expr));
            return;
        }
        throw Invalid(op, ops);
    }

    private void Encode16BitArithmetic(string op, List<Operand> ops)
    {
        if (!TryRp(ops[0], afTable: false, out var dp, out var dPrefix) || dp != 2) throw Invalid(op, ops);
        if (!TryRp(ops[1], afTable: false, out var sp, out var sPrefix)) throw Invalid(op, ops);

        // The source may only be the same index register as the destination (ADD IX,IX), never another one.
        if (sPrefix != 0 && sPrefix != dPrefix) throw Invalid(op, ops);
        if (dPrefix != 0 && sp == 2 && sPrefix == 0) throw Invalid(op, ops);

        switch (op)
        {
            case "ADD":
                EmitPrefix(dPrefix);
                Emit((byte)(0x09 | (sp << 4)));
                return;
            case "ADC" or "SBC" when dPrefix == 0:
                Emit(0xED);
                Emit((byte)((op == "ADC" ? 0x4A : 0x42) | (sp << 4)));
                return;
            default:
                throw Invalid(op, ops);
        }
    }

    private void EncodeIncDec(string op, List<Operand> ops, int rpBase, int rBase)
    {
        Expect(op, ops, 1);
        var o = ops[0];
        if (TryRp(o, afTable: false, out var p, out var prefix))
        {
            EmitPrefix(prefix);
            Emit((byte)(rpBase | (p << 4)));
            return;
        }
        if (TryR(o, out var code, out var rPrefix, out var disp))
        {
            EmitR(rPrefix, rBase | (code << 3), disp);
            return;
        }
        throw Invalid(op, ops);
    }

    // ------------------------------------------------------------------ jumps and calls

    private int Condition(string op, Operand o, int max)
    {
        var cc = o.ConditionIndex;
        if (cc < 0 || cc >= max) throw new AsmException($"Invalid condition '{o.Raw}' for {op}");
        return cc;
    }

    private void EncodeJp(List<Operand> ops)
    {
        if (ops.Count == 1)
        {
            var o = ops[0];
            if (o.IsIndirect("HL") || o.IsReg16("HL")) { Emit(0xE9); return; }
            if ((o.Kind == OperandKind.Indexed && o.Expr == "0") || o.IsReg16("IX") || o.IsReg16("IY"))
            {
                Emit(IndexPrefix(o.Reg));
                Emit(0xE9);
                return;
            }
            Emit(0xC3);
            EmitWord(Eval(RequireImmediate("JP", o)));
            return;
        }

        Expect("JP", ops, 2);
        var cc = Condition("JP", ops[0], 8);
        Emit((byte)(0xC2 | (cc << 3)));
        EmitWord(Eval(RequireImmediate("JP", ops[1])));
    }

    private void EncodeJr(List<Operand> ops)
    {
        if (ops.Count == 1)
        {
            Emit(0x18);
            EmitRelative(RequireImmediate("JR", ops[0]));
            return;
        }

        Expect("JR", ops, 2);
        var cc = Condition("JR", ops[0], 4);
        Emit((byte)(0x20 | (cc << 3)));
        EmitRelative(RequireImmediate("JR", ops[1]));
    }

    private void EncodeCall(List<Operand> ops)
    {
        if (ops.Count == 1)
        {
            Emit(0xCD);
            EmitWord(Eval(RequireImmediate("CALL", ops[0])));
            return;
        }

        Expect("CALL", ops, 2);
        var cc = Condition("CALL", ops[0], 8);
        Emit((byte)(0xC4 | (cc << 3)));
        EmitWord(Eval(RequireImmediate("CALL", ops[1])));
    }

    private void EncodeRet(List<Operand> ops)
    {
        if (ops.Count == 0) { Emit(0xC9); return; }
        Expect("RET", ops, 1);
        Emit((byte)(0xC0 | (Condition("RET", ops[0], 8) << 3)));
    }

    private void EncodeRst(List<Operand> ops)
    {
        Expect("RST", ops, 1);
        var v = Eval(RequireImmediate("RST", ops[0]));
        // Accept the address ($00, $08 ... $38) or, as some assemblers do, the restart number 1-7.
        if (v is >= 1 and <= 7) v *= 8;
        if (v is < 0 or > 0x38 || v % 8 != 0) throw new AsmException($"Invalid RST address {v}");
        Emit((byte)(0xC7 | v));
    }

    private void EncodeIm(List<Operand> ops)
    {
        Expect("IM", ops, 1);
        var mode = Eval(RequireImmediate("IM", ops[0]));
        Emit(0xED);
        Emit(mode switch
        {
            0 => 0x46,
            1 => 0x56,
            2 => 0x5E,
            _ => throw new AsmException($"Invalid interrupt mode {mode}"),
        });
    }

    // ------------------------------------------------------------------ I/O

    private void EncodeIn(List<Operand> ops)
    {
        if (ops.Count == 1 && ops[0].IsIndirect("C")) { Emit(0xED); Emit(0x70); return; }
        Expect("IN", ops, 2);
        var (d, s) = (ops[0], ops[1]);

        if (d.IsReg8("A") && s.Kind == OperandKind.Memory)
        {
            Emit(0xDB);
            EmitByte(Eval(s.Expr));
            return;
        }
        if (s.IsIndirect("C"))
        {
            if (d.Raw.Equals("F", StringComparison.OrdinalIgnoreCase)) { Emit(0xED); Emit(0x70); return; }
            if (TryPlainR(d, out var code)) { Emit(0xED); Emit((byte)(0x40 | (code << 3))); return; }
        }
        throw Invalid("IN", ops);
    }

    private void EncodeOut(List<Operand> ops)
    {
        Expect("OUT", ops, 2);
        var (d, s) = (ops[0], ops[1]);

        if (d.Kind == OperandKind.Memory && s.IsReg8("A"))
        {
            Emit(0xD3);
            EmitByte(Eval(d.Expr));
            return;
        }
        if (d.IsIndirect("C"))
        {
            if (TryPlainR(s, out var code)) { Emit(0xED); Emit((byte)(0x41 | (code << 3))); return; }
            if (s.Kind == OperandKind.Immediate && Eval(s.Expr) == 0) { Emit(0xED); Emit(0x71); return; }
        }
        throw Invalid("OUT", ops);
    }

    // ------------------------------------------------------------------ CB-prefixed

    private void EncodeRotate(string op, int y, List<Operand> ops)
    {
        if (ops.Count is < 1 or > 2) throw Invalid(op, ops);
        if (!TryR(ops[0], out var code, out var prefix, out var disp) || (prefix != 0 && disp is null))
            throw Invalid(op, ops);

        if (ops.Count == 2)
        {
            // Undocumented: RLC (IX+d),B also copies the result into B.
            if (disp is null || !TryPlainR(ops[1], out code)) throw Invalid(op, ops);
        }

        EmitCb(prefix, disp, (y << 3) | code);
    }

    private void EncodeBit(string op, int baseOpcode, List<Operand> ops)
    {
        if (ops.Count is < 2 or > 3) throw Invalid(op, ops);
        var bit = Eval(RequireImmediate(op, ops[0]));
        if (bit is < 0 or > 7) throw new AsmException($"Bit number {bit} is outside 0-7");
        if (!TryR(ops[1], out var code, out var prefix, out var disp) || (prefix != 0 && disp is null))
            throw Invalid(op, ops);

        if (ops.Count == 3)
        {
            // Undocumented: RES/SET b,(IX+d),r also copies the result into r.
            if (op == "BIT" || disp is null || !TryPlainR(ops[2], out code)) throw Invalid(op, ops);
        }

        EmitCb(prefix, disp, baseOpcode | ((int)bit << 3) | code);
    }

    /// <summary>CB opcodes; the indexed form is DD/FD CB d op (displacement before the opcode).</summary>
    private void EmitCb(byte prefix, string? disp, int opcode)
    {
        EmitPrefix(prefix);
        Emit(0xCB);
        EmitDisplacement(disp);
        Emit((byte)opcode);
    }
}
