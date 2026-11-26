namespace Z80Assembler.Tests;

[TestFixture]
public class SymbolTests
{
    [Test]
    public void LabelForms()
    {
        var hex = Asm.Hex(Asm.Src(
            "ORG $100",
            "|colon: NOP",
            "|nocolon NOP",
            "|dbl:: NOP",
            "|tight:NOP",
            "   indented: NOP",
            "DB LOW colon, LOW nocolon, LOW dbl, LOW tight, LOW indented"));
        Assert.That(hex, Is.EqualTo("00 00 00 00 00 00 01 02 03 04"));
    }

    [Test]
    public void EquForms()
    {
        var hex = Asm.Hex(Asm.Src(
            "|a1 EQU 1",
            "|a2: EQU 2",
            "|a3 = 3",
            "   a4 equ 4",
            "   a5 = 5",
            "|a6 .EQU 6",
            "DB a1,a2,a3,a4,a5,a6"));
        Assert.That(hex, Is.EqualTo("01 02 03 04 05 06"));
    }

    [Test]
    public void RedefinableSymbols()
    {
        var hex = Asm.Hex(Asm.Src(
            "|n DEFL 1",
            "DB n",
            "|n DEFL n+1",
            "DB n",
            "|n SET n*10",
            "DB n",
            "|n := n+1",
            "DB n"));
        Assert.That(hex, Is.EqualTo("01 02 14 15"));
    }

    [Test]
    public void SetWithTwoOperandsIsTheInstruction() =>
        Assert.That(Asm.Hex(Asm.Src("|lbl: SET 3,A")), Is.EqualTo("CB DF"));

    [Test]
    public void ForwardReferences()
    {
        var r = Asm.Run(Asm.Src(
            "ORG $8000",
            "JP later",
            "LD A,size",
            "DS size",
            "|later: NOP",
            "|size EQU 2"));
        Assert.That(r.Errors, Is.Empty);
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("C3 07 80 3E 02 00 00 00"));
        Assert.That(r.Passes, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void ChainedForwardReferencesSettle()
    {
        var r = Asm.Run(Asm.Src("DW x1", "|x1 EQU x2+1", "|x2 EQU x3+1", "|x3 EQU 10"));
        Assert.That(r.Errors, Is.Empty);
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("0C 00"));
        Assert.That(r.Passes, Is.EqualTo(4));
    }

    [Test]
    public void LocalLabelsAreScopedToTheLastGlobalLabel()
    {
        var hex = Asm.Hex(Asm.Src(
            "ORG 0",
            "|first: NOP",
            "|.loop  DJNZ .loop",
            "|second:",
            "|.loop  JR .loop",
            "JR first.loop",
            "DB LOW first.loop, LOW second.loop"));
        Assert.That(hex, Is.EqualTo("00 10 FE 18 FE 18 FA 01 03"));
    }

    [Test]
    public void SymbolsAreCaseInsensitiveByDefault() =>
        Assert.That(Asm.Hex(Asm.Src("|Value EQU 5", "DB VALUE, value")), Is.EqualTo("05 05"));

    [Test]
    public void CaseSensitiveOption()
    {
        var options = new AssemblerOptions { CaseSensitive = true };
        Assert.That(Asm.Hex(Asm.Src("|v EQU 1", "|V EQU 2", "DB v,V"), options), Is.EqualTo("01 02"));
        Assert.That(Asm.Errors(Asm.Src("|v EQU 1", "DB V"), options), Has.Some.Contains("Undefined symbol 'V'"));
    }

    [Test]
    public void CommandLineDefines()
    {
        var options = new AssemblerOptions();
        options.Defines["DEBUG"] = 1;
        options.Defines["LEVEL"] = 7;
        Assert.That(Asm.Hex(Asm.Src("IFDEF DEBUG", "DB LEVEL", "ENDIF"), options), Is.EqualTo("07"));
    }

    [Test]
    public void SymbolTableIsReturned()
    {
        var r = Asm.Run(Asm.Src("ORG $8000", "|start: NOP", "|n DEFL 3"));
        Assert.That(r.Symbols.Select(s => (s.Name, s.Value, s.IsVariable)),
            Is.EquivalentTo(new[] { ("n", 3L, true), ("start", 0x8000L, false) }));
    }

    [TestCase("|dup: NOP\n|dup: NOP", "Symbol 'dup' is already defined")]
    [TestCase("|x EQU 1\n|x EQU 2", "Symbol 'x' is already defined")]
    [TestCase("|x EQU 1\n|x DEFL 2", "Symbol 'x' is already defined")]
    [TestCase("        LD A,nosuch", "Undefined symbol 'nosuch'")]
    [TestCase("|A: NOP", "'A' is a register or condition name")]
    [TestCase("|hl EQU 1", "'hl' is a register or condition name")]
    [TestCase("        EQU 5", "EQU needs a symbol name")]
    [TestCase("|1abc: NOP", "Invalid symbol name '1abc'")]
    public void SymbolErrors(string source, string message)
    {
        var lines = source.Split('\n').Select(l => l.StartsWith('|') ? l[1..] : l).ToArray();
        Assert.That(Asm.Errors(string.Join("\n", lines)), Has.Some.Contains(message));
    }

    [Test]
    public void ErrorsReportFileAndLine()
    {
        var r = Asm.Run("        NOP\n        LD A,nosuch\n", fileName: "where.asm");
        var error = r.Errors.Single();
        Assert.That(error.Line, Is.EqualTo(2));
        Assert.That(Path.GetFileName(error.File), Is.EqualTo("where.asm"));
        Assert.That(error.ToString(), Does.EndWith("where.asm(2): error: Undefined symbol 'nosuch'"));
    }
}
