namespace Z80Assembler.Tests;

[TestFixture]
public class DirectiveTests
{
    [TestCase("DB 1,2,3", "01 02 03")]
    [TestCase("DEFB $FF", "FF")]
    [TestCase("BYTE -1", "FF")]
    [TestCase("DB \"Hi\",0", "48 69 00")]
    [TestCase("DB 'it''s'", "69 74 27 73")]
    [TestCase("DB \"a,b\"", "61 2C 62")]
    [TestCase("DB \"\\t\\n\\0\\\\\"", "09 0A 00 5C")]
    [TestCase("DB 'A'+1", "42")]
    [TestCase("DB \"Hi\"+$80", "48 E9")]
    [TestCase("DM \"AB\"", "41 42")]
    [TestCase("DEFM \"AB\"", "41 42")]
    [TestCase("TEXT \"AB\"", "41 42")]
    [TestCase("ASCII \"AB\"", "41 42")]
    [TestCase("DW $1234,-1", "34 12 FF FF")]
    [TestCase("DEFW 'AB'", "42 41")]
    [TestCase("WORD 1", "01 00")]
    [TestCase("DD $12345678", "78 56 34 12")]
    [TestCase("DEFD -2", "FE FF FF FF")]
    [TestCase("DWORD 1", "01 00 00 00")]
    [TestCase("DZ \"ok\"", "6F 6B 00")]
    [TestCase("ASCIZ \"a\"", "61 00")]
    [TestCase("STRZ \"\"", "00")]
    [TestCase("DC \"OK\",\"X\"", "4F CB D8")]
    [TestCase("DC 5", "05")]
    [TestCase("DS 3", "00 00 00")]
    [TestCase("DEFS 2,$E5", "E5 E5")]
    [TestCase("BLOCK 2,'-'", "2D 2D")]
    [TestCase("RMEM 1", "00")]
    [TestCase(".db 1", "01")]
    [TestCase(".BYTE 1", "01")]
    [TestCase("#db 1", "01")]
    public void Data(string line, string hex) => Assert.That(Asm.Line(line), Is.EqualTo(hex));

    [Test]
    public void OrgSetsTheAddressAndGapsAreFilled()
    {
        var r = Asm.Run(Asm.Src("ORG $8000", "DB 1", "ORG $8004", "DB 2"));
        Assert.That(r.Start, Is.EqualTo(0x8000));
        Assert.That(r.End, Is.EqualTo(0x8004));
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("01 00 00 00 02"));
        Assert.That(Asm.ToHex(r.ToBinary(0xFF)), Is.EqualTo("01 FF FF FF 02"));
    }

    [Test]
    public void OrgCanGoBackwards()
    {
        var r = Asm.Run(Asm.Src("ORG $8004", "DB 2", "ORG $8000", "DB 1"));
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("01 00 00 00 02"));
    }

    [Test]
    public void LabelOnOrgLineTakesTheNewAddress()
    {
        var r = Asm.Run(Asm.Src("|here ORG $9000", "DW here"));
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("00 90"));
    }

    [Test]
    public void AlignPadsToBoundary()
    {
        Assert.That(Asm.Hex(Asm.Src("ORG $8001", "ALIGN 4", "DB 1")), Is.EqualTo("00 00 00 01"));
        Assert.That(Asm.Hex(Asm.Src("ORG $8001", "ALIGN 4,$FF", "DB 1")), Is.EqualTo("FF FF FF 01"));
        Assert.That(Asm.Hex(Asm.Src("ORG $8000", "ALIGN 256", "DB 1")), Is.EqualTo("01"));
    }

    [Test]
    public void PhaseAssemblesForAnotherAddress()
    {
        var hex = Asm.Hex(Asm.Src(
            "ORG $8000",
            "PHASE $C000",
            "|loop: JP loop",
            "DW $",
            "DEPHASE",
            "DW $"));
        Assert.That(hex, Is.EqualTo("C3 00 C0 03 C0 05 80"));
    }

    [Test]
    public void DispAndEntAreAliasesForPhase() =>
        Assert.That(Asm.Hex(Asm.Src("DISP $100", "DW $", "ENT", "DW $")), Is.EqualTo("00 01 02 00"));

    [Test]
    public void IncbinWithOffsetAndLength()
    {
        Assert.That(Asm.Line("INCBIN \"data.bin\""), Is.EqualTo("00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F"));
        Assert.That(Asm.Line("INCBIN \"data.bin\",4,3"), Is.EqualTo("04 05 06"));
        Assert.That(Asm.Line("BINARY 'data.bin',14"), Is.EqualTo("0E 0F"));
    }

    [Test]
    public void EndStopsAssemblyAndSetsEntryPoint()
    {
        var r = Asm.Run(Asm.Src("ORG $8000", "|start: NOP", "END start", "this is not assembled"));
        Assert.That(r.Errors, Is.Empty);
        Assert.That(r.EntryPoint, Is.EqualTo(0x8000));
        Assert.That(Asm.ToHex(r.ToBinary()), Is.EqualTo("00"));
    }

    [Test]
    public void AssertPassesAndFails()
    {
        Assert.That(Asm.Errors("        ASSERT 1 == 1"), Is.Empty);
        Assert.That(Asm.Errors("        ASSERT 1 == 2"), Is.EqualTo(new[] { "Assertion failed: 1 == 2" }));
        Assert.That(Asm.Errors("        ASSERT 0, \"value was \", 5"), Is.EqualTo(new[] { "value was $0005 (5)" }));
    }

    [Test]
    public void ErrorWarningAndDisplay()
    {
        var r = Asm.Run(Asm.Src("ERROR \"bad\"", "WARNING \"careful\"", "DISPLAY \"at \", $1234"));
        Assert.That(r.Errors.Select(e => e.Message), Is.EqualTo(new[] { "bad" }));
        Assert.That(r.Warnings.Select(w => w.Message), Is.EqualTo(new[] { "careful" }));
        Assert.That(r.Messages, Is.EqualTo(new[] { "at $1234 (4660)" }));
    }

    [TestCase("TITLE \"x\"")]
    [TestCase("PAGE 60")]
    [TestCase("LIST")]
    [TestCase("NOLIST")]
    [TestCase(".Z80")]
    [TestCase("PUBLIC x")]
    public void IgnoredDirectives(string line) => Assert.That(Asm.Line(line), Is.Empty);

    [TestCase("DB", "Missing data")]
    [TestCase("DB 1,,2", "Empty data item")]
    [TestCase("DB 256", "does not fit in a byte")]
    [TestCase("DW 65536", "does not fit in a word")]
    [TestCase("DS -1", "Invalid DS size")]
    [TestCase("DS 1,2,3", "DS expects")]
    [TestCase("ALIGN 0", "Invalid ALIGN boundary")]
    [TestCase("ORG $10000", "outside $0000-$FFFF")]
    [TestCase("INCBIN \"no-such.bin\"", "File not found")]
    [TestCase("INCBIN \"data.bin\",20", "INCBIN offset 20 is outside the file")]
    [TestCase("INCBIN \"data.bin\",10,10", "runs past the end")]
    [TestCase("EXTERN foo", "External symbols are not supported")]
    [TestCase("FROB", "Unknown instruction, directive or macro 'FROB'")]
    [TestCase("DB \"Ā\"", "can't be represented in a single byte")]
    public void DirectiveErrors(string line, string message) =>
        Assert.That(Asm.Errors("        " + line), Has.Some.Contains(message));

    [Test]
    public void CodePastFFFFIsAnError() =>
        Assert.That(Asm.Errors(Asm.Src("ORG $FFFF", "DB 1,2")), Has.Some.Contains("beyond address $FFFF"));

    [Test]
    public void ListingRecordsAddressesAndBytes()
    {
        var r = Asm.Run(Asm.Src("ORG $8000", "|start: LD A,1", "|val EQU $1234", "; comment"));
        var lines = r.Listing;
        Assert.That(lines[1].Address, Is.EqualTo(0x8000));
        Assert.That(Asm.ToHex(lines[1].Bytes), Is.EqualTo("3E 01"));
        Assert.That(lines[2].Address, Is.EqualTo(0x1234));
        Assert.That(lines[3].Address, Is.Null);
    }
}
