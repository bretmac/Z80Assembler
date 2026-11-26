namespace Z80Assembler.Tests;

[TestFixture]
public class SourceTextTests
{
    [TestCase("  LD A,B ; comment", "  LD A,B")]
    [TestCase("DB \";\" ; real comment", "DB \";\"")]
    [TestCase("DB ';' ; real comment", "DB ';'")]
    [TestCase("EX AF,AF' ; swap", "EX AF,AF'")]
    [TestCase("DB 'it''s;' ;x", "DB 'it''s;'")]
    [TestCase("DB \"a\\\";\" ;x", "DB \"a\\\";\"")]
    [TestCase("; whole line", "")]
    [TestCase("NOP", "NOP")]
    public void StripComment(string line, string expected) =>
        Assert.That(SourceText.StripComment(line), Is.EqualTo(expected));

    [TestCase("A,B", new[] { "A", "B" })]
    [TestCase(" A , B ", new[] { "A", "B" })]
    [TestCase("(IX+1),5", new[] { "(IX+1)", "5" })]
    [TestCase("\"a,b\",'c,d',1", new[] { "\"a,b\"", "'c,d'", "1" })]
    [TestCase("[1,2],3", new[] { "[1,2]", "3" })]
    [TestCase("A,", new[] { "A", "" })]
    [TestCase("AF,AF'", new[] { "AF", "AF'" })]
    public void SplitOperands(string text, string[] expected) =>
        Assert.That(SourceText.SplitOperands(text), Is.EqualTo(expected));

    [Test]
    public void SplitOperandsOfBlankTextIsEmpty() => Assert.That(SourceText.SplitOperands("   "), Is.Empty);

    [Test]
    public void AngleBracketsGroupMacroArguments()
    {
        Assert.That(SourceText.SplitOperands("<1,2>,3", angleBrackets: true), Is.EqualTo(new[] { "<1,2>", "3" }));
        // '<' as an operator inside an argument is not a group.
        Assert.That(SourceText.SplitOperands("a<b,c", angleBrackets: true), Is.EqualTo(new[] { "a<b", "c" }));
        Assert.That(SourceText.SplitOperands("<1,2>,3"), Is.EqualTo(new[] { "<1", "2>", "3" }));
    }

    [TestCase("\"abc\"", "abc")]
    [TestCase("'abc'", "abc")]
    [TestCase("'it''s'", "it's")]
    [TestCase("\"say \"\"hi\"\"\"", "say \"hi\"")]
    [TestCase("\"\\t\\n\\r\\0\\\\\\\"\"", "\t\n\r\0\\\"")]
    [TestCase("'\\n'", "\\n")]
    [TestCase("\"\"", "")]
    public void TryParseString(string literal, string expected)
    {
        Assert.That(SourceText.TryParseString(literal, out var value), Is.True);
        Assert.That(value, Is.EqualTo(expected));
    }

    [TestCase("\"abc\"+1")]
    [TestCase("\"abc")]
    [TestCase("abc")]
    [TestCase("'a' 'b'")]
    public void TryParseStringRejectsNonStrings(string text) =>
        Assert.That(SourceText.TryParseString(text, out _), Is.False);

    [TestCase("(HL)", "HL")]
    [TestCase("[nn+1]", "nn+1")]
    [TestCase("( IX + 2 )", "IX + 2")]
    [TestCase("((1+2)*3)", "(1+2)*3")]
    [TestCase("(')')", "')'")]
    public void TryUnwrapBrackets(string text, string inner)
    {
        Assert.That(SourceText.TryUnwrapBrackets(text, out var actual), Is.True);
        Assert.That(actual, Is.EqualTo(inner));
    }

    [TestCase("(1)+(2)")]
    [TestCase("5")]
    [TestCase("(1")]
    [TestCase("(1]")]
    public void TryUnwrapBracketsRejects(string text) =>
        Assert.That(SourceText.TryUnwrapBrackets(text, out _), Is.False);

    [TestCase("\"file.asm\"", "file.asm")]
    [TestCase("'file.asm'", "file.asm")]
    [TestCase("<file.asm>", "file.asm")]
    [TestCase("  dir\\file.asm  ", "dir\\file.asm")]
    public void ParseFileName(string text, string expected) =>
        Assert.That(SourceText.ParseFileName(text), Is.EqualTo(expected));
}
