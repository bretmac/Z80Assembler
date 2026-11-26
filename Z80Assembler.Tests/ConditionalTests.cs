namespace Z80Assembler.Tests;

[TestFixture]
public class ConditionalTests
{
    [TestCase("1", "01")]
    [TestCase("0", "02")]
    public void IfElse(string condition, string hex) =>
        Assert.That(Asm.Hex(Asm.Src($"IF {condition}", "DB 1", "ELSE", "DB 2", "ENDIF")), Is.EqualTo(hex));

    [TestCase(1, "01")]
    [TestCase(2, "02")]
    [TestCase(3, "03")]
    [TestCase(9, "04")]
    public void ElseIfChain(int mode, string hex) =>
        Assert.That(Asm.Hex(Asm.Src(
            $"|mode EQU {mode}",
            "IF mode == 1", "DB 1",
            "ELSEIF mode == 2", "DB 2",
            "ELSIF mode == 3", "DB 3",
            "ELSE", "DB 4",
            "ENDIF")), Is.EqualTo(hex));

    [Test]
    public void OnlyTheFirstTrueBranchIsTaken() =>
        Assert.That(Asm.Hex(Asm.Src("IF 1", "DB 1", "ELSEIF 1", "DB 2", "ELSE", "DB 3", "ENDIF")), Is.EqualTo("01"));

    [Test]
    public void Nesting()
    {
        var hex = Asm.Hex(Asm.Src(
            "IF 1",
            "  IF 0", "  DB $88", "  ELSE", "  DB 1", "  ENDIF",
            "ELSE",
            "  IF 1", "  DB $99", "  ENDIF",
            "ENDIF"));
        Assert.That(hex, Is.EqualTo("01"));
    }

    [Test]
    public void IfDefAndIfNDef()
    {
        var hex = Asm.Hex(Asm.Src(
            "|known EQU 1",
            "IFDEF known", "DB 1", "ENDIF",
            "IFNDEF known", "DB $FF", "ENDIF",
            "IFDEF unknown", "DB $FF", "ENDIF",
            "IFNDEF unknown", "DB 2", "ENDIF"));
        Assert.That(hex, Is.EqualTo("01 02"));
    }

    [Test]
    public void IfDefOnlySeesSymbolsDefinedEarlier() =>
        Assert.That(Asm.Hex(Asm.Src("IFDEF later", "DB 1", "ELSE", "DB 2", "ENDIF", "|later: NOP")), Is.EqualTo("02 00"));

    [Test]
    public void IfDefSeesMacros() =>
        Assert.That(Asm.Hex(Asm.Src("|MYMAC MACRO", "ENDM", "IFDEF MYMAC", "DB 1", "ENDIF")), Is.EqualTo("01"));

    [Test]
    public void IfCanUseForwardReferences() =>
        Assert.That(Asm.Hex(Asm.Src("IF later == 5", "DB 1", "ENDIF", "|later EQU 5")), Is.EqualTo("01"));

    [Test]
    public void IfeCondAndEndc() =>
        Assert.That(Asm.Hex(Asm.Src("IFE 0", "DB 1", "ENDIF", "COND 1", "DB 2", "ENDC")), Is.EqualTo("01 02"));

    [TestCase("IFB <>", "01")]
    [TestCase("IFB", "01")]
    [TestCase("IFB <x>", "")]
    [TestCase("IFNB <x>", "01")]
    [TestCase("IFNB <>", "")]
    public void IfBlank(string directive, string hex) =>
        Assert.That(Asm.Hex(Asm.Src(directive, "DB 1", "ENDIF")), Is.EqualTo(hex));

    [Test]
    public void SkippedLinesAreNotAssembled() =>
        Assert.That(Asm.Hex(Asm.Src("IF 0", "not valid assembly at all !@#", "LD A,nosuch", "ENDIF", "DB 1")), Is.EqualTo("01"));

    [Test]
    public void LabelOnIfLineIsDefined() =>
        Assert.That(Asm.Hex(Asm.Src("ORG 5", "|here: IF 1", "DB LOW here", "ENDIF")), Is.EqualTo("05"));

    [Test]
    public void HashAndDotForms() =>
        Assert.That(Asm.Hex(Asm.Src("#if 1", "DB 1", "#else", "DB 2", "#endif", ".IF 0", "DB 3", ".ENDIF")), Is.EqualTo("01"));

    [TestCase("ENDIF", "ENDIF without IF")]
    [TestCase("ELSE", "ELSE without IF")]
    [TestCase("ELSEIF 1", "ELSEIF without IF")]
    [TestCase("IF 1", "IF without matching ENDIF")]
    [TestCase("IF 1\n ELSE\n ELSE\n ENDIF", "Duplicate ELSE")]
    [TestCase("IF 1\n ELSE\n ELSEIF 1\n ENDIF", "ELSEIF after ELSE")]
    [TestCase("IFDEF", "IFDEF needs a symbol name")]
    [TestCase("IF nosuch\n ENDIF", "Undefined symbol 'nosuch'")]
    public void Errors(string source, string message) =>
        Assert.That(Asm.Errors(" " + source), Has.Some.Contains(message));
}
