namespace Z80Assembler.Tests;

[TestFixture]
public class MacroTests
{
    [Test]
    public void NameMacroForm() =>
        Assert.That(Asm.Hex(Asm.Src("|LOADA MACRO v", "LD A,v", "ENDM", "LOADA 5", "LOADA $10")), Is.EqualTo("3E 05 3E 10"));

    [Test]
    public void MacroNameForm() =>
        Assert.That(Asm.Hex(Asm.Src("MACRO LOADA v", "LD A,v", "ENDM", "LOADA 5")), Is.EqualTo("3E 05"));

    [TestCase("ENDM")]
    [TestCase("ENDMACRO")]
    [TestCase("MEND")]
    public void EndMacroSpellings(string end) =>
        Assert.That(Asm.Hex(Asm.Src("|M1 MACRO", "NOP", end, "M1")), Is.EqualTo("00"));

    [Test]
    public void MultipleParametersAndDefaults() =>
        Assert.That(Asm.Hex(Asm.Src(
            "|FILL MACRO dest, count, value=0",
            "LD HL,dest", "LD BC,count", "LD (HL),value",
            "ENDM",
            "FILL $4000, 10",
            "FILL $5000, 20, $38")),
            Is.EqualTo("21 00 40 01 0A 00 36 00 21 00 50 01 14 00 36 38"));

    [Test]
    public void MissingArgumentWithoutDefaultIsEmpty() =>
        Assert.That(Asm.Hex(Asm.Src("|M1 MACRO a1, a2", "DB a1 a2", "ENDM", "M1 5")), Is.EqualTo("05"));

    [Test]
    public void ParametersAreWholeWordsOnly() =>
        Assert.That(Asm.Hex(Asm.Src("|M1 MACRO n", "|nn EQU 7", "DB n, nn", "ENDM", "M1 1")), Is.EqualTo("01 07"));

    [Test]
    public void LocalLabelsAreUniquePerExpansion() =>
        Assert.That(Asm.Hex(Asm.Src(
            "|WAIT MACRO n", "LOCAL again", "LD B,n", "|again: DJNZ again", "ENDM",
            "WAIT 1", "WAIT 2")),
            Is.EqualTo("06 01 10 FE 06 02 10 FE"));

    [Test]
    public void PositionalParameters() =>
        Assert.That(Asm.Hex(Asm.Src("|SWAP MACRO", "LD A,\\1", "LD \\1,\\2", "LD \\2,A", "ENDM", "SWAP B,C")),
            Is.EqualTo("78 41 4F"));

    [Test]
    public void UniqueExpansionNumber()
    {
        var r = Asm.Run(Asm.Src("|MK MACRO", "|lbl\\@: NOP", "ENDM", "MK", "MK"));
        Assert.That(r.Errors, Is.Empty);
        Assert.That(r.Symbols.Select(s => s.Name), Is.EquivalentTo(new[] { "lbl1", "lbl2" }));
    }

    [Test]
    public void AmpersandConcatenation()
    {
        var r = Asm.Run(Asm.Src(
            "|VAR MACRO name, value",
            "|name&_lo EQU LOW(value)",
            "|pre_&name EQU HIGH(value)",
            "ENDM",
            "VAR speed, $1234",
            "DB speed_lo, pre_speed"));
        Assert.That(r.Errors, Is.Empty);
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("34 12"));
    }

    [Test]
    public void AmpersandParameterInsideString() =>
        Assert.That(Asm.Hex(Asm.Src("|MSG MACRO t", "DB \"&t!\",0", "ENDM", "MSG Hi")), Is.EqualTo("48 69 21 00"));

    [Test]
    public void PlainParameterNameInsideStringIsNotReplaced() =>
        Assert.That(Asm.Hex(Asm.Src("|MSG MACRO t", "DB \"t\"", "ENDM", "MSG X")), Is.EqualTo("74"));

    [Test]
    public void AngleBracketsPassCommas() =>
        Assert.That(Asm.Hex(Asm.Src("|DBLIST MACRO items", "DB items", "ENDM", "DBLIST <1,2,3>")), Is.EqualTo("01 02 03"));

    [Test]
    public void ExitmLeavesEarly() =>
        Assert.That(Asm.Hex(Asm.Src(
            "|OPT MACRO v", "IFB <v>", "XOR A", "EXITM", "ENDIF", "LD A,v", "ENDM",
            "OPT", "OPT 7")),
            Is.EqualTo("AF 3E 07"));

    [Test]
    public void RecursiveMacro() =>
        Assert.That(Asm.Hex(Asm.Src(
            "|DOWN MACRO n", "IF n > 0", "DB n", "DOWN n-1", "ENDIF", "ENDM",
            "DOWN 4")),
            Is.EqualTo("04 03 02 01"));

    [Test]
    public void MacroCallingMacro() =>
        Assert.That(Asm.Hex(Asm.Src(
            "|ONE MACRO", "DB 1", "ENDM",
            "|TWO MACRO", "ONE", "ONE", "ENDM",
            "TWO")),
            Is.EqualTo("01 01"));

    [Test]
    public void LabelOnMacroCallLine() =>
        Assert.That(Asm.Hex(Asm.Src("ORG 3", "|M1 MACRO", "NOP", "ENDM", "|here: M1", "DB LOW here")), Is.EqualTo("00 03"));

    [Test]
    public void MacroDefinedInsideMacro() =>
        Assert.That(Asm.Hex(Asm.Src(
            "|OUTER MACRO", "|INNER MACRO", "DB 9", "ENDM", "ENDM",
            "OUTER", "INNER")),
            Is.EqualTo("09"));

    [Test]
    public void MacroNamesAreCaseInsensitive() =>
        Assert.That(Asm.Hex(Asm.Src("|Mac1 MACRO", "NOP", "ENDM", "MAC1", "mac1")), Is.EqualTo("00 00"));

    [Test]
    public void ErrorsInsideMacrosNameTheMacro()
    {
        var r = Asm.Run(Asm.Src("|BAD MACRO", "LD A,999", "ENDM", "BAD"));
        var error = r.Errors.Single();
        Assert.That(error.Line, Is.EqualTo(2));
        Assert.That(error.Context, Does.StartWith("macro BAD called from"));
    }

    [Test]
    public void RegisterNamedParameterWarns()
    {
        var r = Asm.Run(Asm.Src("|M1 MACRO a", "ENDM"));
        Assert.That(r.Warnings.Select(w => w.Message), Has.Some.Contains("also a register"));
    }

    [Test]
    public void MacroShadowedByInstructionWarns()
    {
        var r = Asm.Run(Asm.Src("|NOP MACRO", "ENDM"));
        Assert.That(r.Warnings.Select(w => w.Message), Has.Some.Contains("will never be called"));
    }

    [Test]
    public void TooManyArgumentsWarns()
    {
        var r = Asm.Run(Asm.Src("|M1 MACRO v", "DB v", "ENDM", "M1 1,2"));
        Assert.That(r.Warnings.Select(w => w.Message), Has.Some.Contains("takes 1 argument(s) but 2 were given"));
    }

    [TestCase("|M1 MACRO\n NOP", "MACRO block is not terminated")]
    [TestCase("|RECUR MACRO\n RECUR\n ENDM\n RECUR", "Macro nesting is too deep")]
    [TestCase(" ENDM", "ENDM without MACRO or REPT")]
    [TestCase(" EXITM", "EXITM outside a macro")]
    [TestCase(" LOCAL x", "LOCAL is only allowed at the start of a macro body")]
    [TestCase("|1M MACRO\n ENDM", "Invalid macro name")]
    [TestCase("|M1 MACRO 1p\n ENDM", "Invalid macro parameter")]
    [TestCase("|M1 MACRO\n IF 1\n ENDM\n M1", "IF without matching ENDIF inside macro")]
    public void Errors(string source, string message)
    {
        var lines = source.Split('\n').Select(l => l.StartsWith('|') ? l[1..] : l);
        Assert.That(Asm.Errors(string.Join("\n", lines)), Has.Some.Contains(message));
    }
}

[TestFixture]
public class RepeatTests
{
    [TestCase("REPT", "ENDR")]
    [TestCase("REPEAT", "ENDR")]
    [TestCase("REPT", "ENDM")]
    [TestCase("DUP", "EDUP")]
    [TestCase("REPT", "ENDREP")]
    public void RepeatSpellings(string start, string end) =>
        Assert.That(Asm.Hex(Asm.Src($"{start} 3", "NOP", end)), Is.EqualTo("00 00 00"));

    [Test]
    public void RepeatWithCounter() =>
        Assert.That(Asm.Hex(Asm.Src("|n DEFL 0", "REPT 4", "|n DEFL n+1", "DB n", "ENDR")), Is.EqualTo("01 02 03 04"));

    [Test]
    public void NestedRepeat() =>
        Assert.That(Asm.Hex(Asm.Src("REPT 2", "REPT 2", "DB $AA", "ENDR", "DB $BB", "ENDR")), Is.EqualTo("AA AA BB AA AA BB"));

    [Test]
    public void RepeatZeroTimes() => Assert.That(Asm.Hex(Asm.Src("REPT 0", "DB 1", "ENDR")), Is.Empty);

    [Test]
    public void RepeatCountFromForwardReference() =>
        Assert.That(Asm.Hex(Asm.Src("REPT count", "NOP", "ENDR", "|count EQU 2")), Is.EqualTo("00 00"));

    [Test]
    public void RepeatInsideMacro() =>
        Assert.That(Asm.Hex(Asm.Src("|ZEROS MACRO n", "REPT n", "DB 0", "ENDR", "ENDM", "ZEROS 3")), Is.EqualTo("00 00 00"));

    [Test]
    public void IrpWithAngleBrackets() =>
        Assert.That(Asm.Hex(Asm.Src("IRP r, <BC,DE,HL,IX>", "PUSH r", "ENDM")), Is.EqualTo("C5 D5 E5 DD E5"));

    [Test]
    public void IrpWithPlainList() =>
        Assert.That(Asm.Hex(Asm.Src("IRP v, 1, 2, 3", "DB v*2", "ENDM")), Is.EqualTo("02 04 06"));

    [TestCase("REPT -1\n ENDR", "Repeat count is negative")]
    [TestCase("REPT 2\n NOP", "REPT block is not terminated")]
    [TestCase("IRP x", "IRP expects a parameter name and a list of values")]
    [TestCase("ENDR", "ENDR without MACRO or REPT")]
    public void Errors(string source, string message) =>
        Assert.That(Asm.Errors(" " + source), Has.Some.Contains(message));
}
