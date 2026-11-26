namespace Z80Assembler.Tests;

[TestFixture]
public class ExpressionParserTests
{
    private static readonly Dictionary<string, long> Symbols = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ten"] = 10,
        ["addr"] = 0x1234,
        ["low"] = 7, // a symbol that shares its name with an operator keyword
    };

    private static long Eval(string expr, long pc = 0x8000, bool leftToRight = false) =>
        ExpressionParser.Evaluate(expr, name => Symbols.TryGetValue(name, out var v) ? v : null, pc, leftToRight);

    [TestCase("123", 123)]
    [TestCase("123d", 123)]
    [TestCase("$FF", 255)]
    [TestCase("$ff", 255)]
    [TestCase("#FF", 255)]
    [TestCase("0xFF", 255)]
    [TestCase("0XFF", 255)]
    [TestCase("0FFh", 255)]
    [TestCase("0ffH", 255)]
    [TestCase("%1010", 10)]
    [TestCase("0b1010", 10)]
    [TestCase("1010b", 10)]
    [TestCase("0Bh", 11)]
    [TestCase("17o", 15)]
    [TestCase("17q", 15)]
    [TestCase("1_000", 1000)]
    [TestCase("$1234_5678", 0x12345678)]
    public void Numbers(string expr, long expected) => Assert.That(Eval(expr), Is.EqualTo(expected));

    [TestCase("'A'", 0x41)]
    [TestCase("\"A\"", 0x41)]
    [TestCase("'AB'", 0x4142)]
    [TestCase("''''", 0x27)]
    [TestCase("\"\\n\"", 0x0A)]
    [TestCase("\"\\\"\"", 0x22)]
    [TestCase("'A'+1", 0x42)]
    public void CharacterConstants(string expr, long expected) => Assert.That(Eval(expr), Is.EqualTo(expected));

    [TestCase("2+3*4", 14)]
    [TestCase("(2+3)*4", 20)]
    [TestCase("[2+3]*4", 20)]
    [TestCase("10-2-3", 5)]
    [TestCase("100/7", 14)]
    [TestCase("100%7", 2)]
    [TestCase("100 MOD 7", 2)]
    [TestCase("-7/2", -3)]
    [TestCase("1<<4", 16)]
    [TestCase("$80>>3", 16)]
    [TestCase("1 SHL 2 SHL 1", 8)]
    [TestCase("$F0&$3C", 0x30)]
    [TestCase("$F0|$0F", 0xFF)]
    [TestCase("$FF^$0F", 0xF0)]
    [TestCase("$F0 AND $3C", 0x30)]
    [TestCase("$F0 OR 1", 0xF1)]
    [TestCase("3 XOR 1", 2)]
    [TestCase("1+2 == 3", -1)]
    [TestCase("1 | 2 == 2", -1)]
    [TestCase("2+3<<1", 10)]
    [TestCase("1 || 0 && 0", -1)]
    public void OperatorsAndPrecedence(string expr, long expected) => Assert.That(Eval(expr), Is.EqualTo(expected));

    [TestCase("-5", -5)]
    [TestCase("- -5", 5)]
    [TestCase("+5", 5)]
    [TestCase("~0", -1)]
    [TestCase("!0", -1)]
    [TestCase("!7", 0)]
    [TestCase("NOT 0", -1)]
    [TestCase("HIGH $1234", 0x12)]
    [TestCase("LOW $1234", 0x34)]
    [TestCase("HIGH($ABCD)", 0xAB)]
    [TestCase("HIGH $1234+1", 0x13)]
    public void UnaryOperators(string expr, long expected) => Assert.That(Eval(expr), Is.EqualTo(expected));

    [TestCase("5>3", -1)]
    [TestCase("5<3", 0)]
    [TestCase("5>=5", -1)]
    [TestCase("5<=4", 0)]
    [TestCase("5==5", -1)]
    [TestCase("5=5", -1)]
    [TestCase("5!=5", 0)]
    [TestCase("5<>4", -1)]
    [TestCase("5 GT 3", -1)]
    [TestCase("5 LT 3", 0)]
    [TestCase("5 GE 6", 0)]
    [TestCase("5 LE 5", -1)]
    [TestCase("5 EQ 5", -1)]
    [TestCase("5 NE 5", 0)]
    public void ComparisonsReturnMinusOneForTrue(string expr, long expected) => Assert.That(Eval(expr), Is.EqualTo(expected));

    [Test]
    public void DollarAndStarAreTheCurrentAddress()
    {
        Assert.That(Eval("$", 0x8000), Is.EqualTo(0x8000));
        Assert.That(Eval("$+3", 0x8000), Is.EqualTo(0x8003));
        Assert.That(Eval("* + 1", 0x8000), Is.EqualTo(0x8001));
        Assert.That(Eval("2 * 3", 0x8000), Is.EqualTo(6));
    }

    [Test]
    public void SymbolsAreLookedUp()
    {
        Assert.That(Eval("ten*2"), Is.EqualTo(20));
        Assert.That(Eval("HIGH addr"), Is.EqualTo(0x12));
        Assert.That(Eval("TEN"), Is.EqualTo(10));
    }

    [Test]
    public void KeywordWithoutOperandIsASymbol()
    {
        Assert.That(Eval("low"), Is.EqualTo(7));
        Assert.That(Eval("low*2"), Is.EqualTo(14));
        Assert.That(Eval("(low)"), Is.EqualTo(7));
    }

    [Test]
    public void UndefinedSymbolEvaluatesAsZero() => Assert.That(Eval("nosuch+5"), Is.EqualTo(5));

    [TestCase("2+3*4", 20)]
    [TestCase("2+(3*4)", 14)]
    [TestCase("10-2-3", 5)]
    [TestCase("$1AE0 + 1 % 256", 0xE1)]
    [TestCase("1 + 2 == 3", -1)]
    [TestCase("-2 + 5", 3)]
    [TestCase("1 << 2 + 1", 5)]
    public void LeftToRightMode(string expr, long expected) =>
        Assert.That(Eval(expr, leftToRight: true), Is.EqualTo(expected));

    [TestCase("", "Missing expression")]
    [TestCase("1/0", "Division by zero")]
    [TestCase("5 % 0", "Division by zero")]
    [TestCase("(1+2", "Missing ')'")]
    [TestCase("1+", "Unexpected end of expression")]
    [TestCase("12AB", "Invalid number")]
    [TestCase("2b", "Invalid number")]
    [TestCase("'ABCDE'", "too long")]
    [TestCase("''", "Empty character constant")]
    [TestCase("1 2", "Unexpected")]
    [TestCase("1 @", "Unexpected")]
    public void Errors(string expr, string message)
    {
        var ex = Assert.Throws<AsmException>(() => Eval(expr));
        Assert.That(ex!.Message, Does.Contain(message));
    }
}
