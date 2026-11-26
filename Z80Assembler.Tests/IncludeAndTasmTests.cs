namespace Z80Assembler.Tests;

[TestFixture]
public class IncludeTests
{
    [TestCase("INCLUDE \"inc/bytes.inc\"")]
    [TestCase("INCLUDE 'inc/bytes.inc'")]
    [TestCase("INCLUDE inc/bytes.inc")]
    [TestCase("INCLUDE <inc/bytes.inc>")]
    [TestCase("#include \"inc/bytes.inc\"")]
    [TestCase(".include \"inc/bytes.inc\"")]
    [TestCase("INCLUDE \"inc\\bytes.inc\"")]
    public void IncludeForms(string line) =>
        // bytes.inc emits $5A and includes nested.inc (found next to bytes.inc), which emits $A5.
        Assert.That(Asm.Line(line), Is.EqualTo("5A A5"));

    [Test]
    public void IncludedMacrosAndSymbolsAreUsable() =>
        Assert.That(Asm.Hex(Asm.Src("INCLUDE \"inc/defs.inc\"", "DW SCREEN", "SWAP2 B,C")), Is.EqualTo("00 40 78 41 4F"));

    [Test]
    public void IncludePathOptionIsSearched()
    {
        var options = new AssemblerOptions();
        options.IncludePaths.Add(Path.Combine(Asm.TestDataDir, "inc"));
        var r = new Assembler(options).AssembleSource("        INCLUDE \"nested.inc\"", Path.Combine(Path.GetTempPath(), "elsewhere.asm"));
        Assert.That(r.Errors, Is.Empty);
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("A5"));
    }

    [Test]
    public void ErrorsInIncludedFilesNameThatFile()
    {
        var dir = Directory.CreateTempSubdirectory("z80inc").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "bad.inc"), "        NOP\n        LD A,999\n");
            var r = new Assembler().AssembleSource("        INCLUDE \"bad.inc\"", Path.Combine(dir, "main.asm"));
            var error = r.Errors.Single();
            Assert.That(Path.GetFileName(error.File), Is.EqualTo("bad.inc"));
            Assert.That(error.Line, Is.EqualTo(2));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void RecursiveIncludeIsStopped()
    {
        var dir = Directory.CreateTempSubdirectory("z80inc").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "self.inc"), "        INCLUDE \"self.inc\"\n");
            var r = new Assembler().AssembleSource("        INCLUDE \"self.inc\"", Path.Combine(dir, "main.asm"));
            Assert.That(r.Errors.Select(e => e.Message), Has.Some.Contains("INCLUDE nesting is too deep"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void SourceFilesMayBeLatin1OrUtf8WithBom()
    {
        var dir = Directory.CreateTempSubdirectory("z80enc").FullName;
        try
        {
            // "DB "©"" with © as the single Latin-1 byte $A9 (not valid UTF-8).
            File.WriteAllBytes(Path.Combine(dir, "latin1.inc"),
                [.. System.Text.Encoding.ASCII.GetBytes("        DB \""), 0xA9, (byte)'"', (byte)'\n']);
            File.WriteAllText(Path.Combine(dir, "utf8.inc"), "        DB \"©\"\n", new System.Text.UTF8Encoding(true));
            var r = new Assembler().AssembleSource("        INCLUDE latin1.inc\n        INCLUDE utf8.inc", Path.Combine(dir, "main.asm"));
            Assert.That(r.Errors, Is.Empty);
            Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("A9 A9"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void MissingIncludeIsAnError() =>
        Assert.That(Asm.Errors("        INCLUDE \"no-such.inc\""), Has.Some.Contains("File not found: no-such.inc"));

    [Test]
    public void MissingSourceFileIsAnError()
    {
        var r = new Assembler().Assemble(Path.Combine(Path.GetTempPath(), "definitely-missing.asm"));
        Assert.That(r.Errors.Select(e => e.Message), Has.Some.Contains("File not found"));
    }

    [Test]
    public void AssemblerInstanceIsSingleUse()
    {
        var asm = new Assembler();
        asm.AssembleSource("        NOP", Path.Combine(Asm.TestDataDir, "a.asm"));
        Assert.Throws<InvalidOperationException>(() => asm.AssembleSource("        NOP", Path.Combine(Asm.TestDataDir, "b.asm")));
    }
}

[TestFixture]
public class TextDefineTests
{
    [Test]
    public void DefineReplacesWholeWords() =>
        Assert.That(Asm.Hex(Asm.Src("#define VAL $42", "#define emit DB", "emit VAL, VALUE", "|VALUE EQU 1")), Is.EqualTo("42 01"));

    [Test]
    public void DefineDoesNotReplaceInsideStrings() =>
        Assert.That(Asm.Hex(Asm.Src("#define X 1", "DB \"X\", X")), Is.EqualTo("58 01"));

    [Test]
    public void DefineCanRenameDirectives() =>
        Assert.That(Asm.Hex(Asm.Src("#define DEFB .BYTE", "#define EQU .EQU", "|v EQU 3", "DEFB v")), Is.EqualTo("03"));

    [Test]
    public void IfDefTestsTheDefinedNameItself() =>
        Assert.That(Asm.Hex(Asm.Src("#define FLAG 0", "#ifdef FLAG", "DB 1", "#endif", "#ifndef FLAG", "DB 2", "#endif")), Is.EqualTo("01"));

    [Test]
    public void EmptyDefineJustDefinesTheName() =>
        Assert.That(Asm.Hex(Asm.Src("#define DEBUG", "IFDEF DEBUG", "DB 1", "ENDIF")), Is.EqualTo("01"));

    [Test]
    public void UndefRemovesADefine() =>
        Assert.That(Asm.Hex(Asm.Src("#define X 1", "#undef X", "IFDEF X", "DB 1", "ELSE", "DB 2", "ENDIF")), Is.EqualTo("02"));

    [Test]
    public void DefineWithParametersIsRejected() =>
        Assert.That(Asm.Errors("#define SQ(x) x*x"), Has.Some.Contains("#define with parameters is not supported"));
}

[TestFixture]
public class TasmModeTests
{
    private static readonly AssemblerOptions Tasm = new() { LeftToRightExpressions = true };

    [TestCase("DB 2+3*4", "14")]
    [TestCase("DB 2+(3*4)", "0E")]
    [TestCase("DB $1AE0 + 1 % 256", "E1")]
    [TestCase("LD A,4 + 4 * 2", "3E 10")]
    [TestCase("LD (IX+1+1*2),A", "DD 77 04")]
    public void LeftToRight(string line, string hex) => Assert.That(Asm.Line(line, Tasm), Is.EqualTo(hex));

    [Test]
    public void DefaultModeUsesPrecedence() => Assert.That(Asm.Line("DB 2+3*4"), Is.EqualTo("0E"));

    [Test]
    public void TasmDirectives() =>
        Assert.That(Asm.Hex(Asm.Src(".ORG $100", ".BYTE 1", ".WORD $1234", ".TEXT \"A\"", "#end", ".BYTE 2"), Tasm),
            Is.EqualTo("01 34 12 41"));
}
