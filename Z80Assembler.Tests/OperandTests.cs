namespace Z80Assembler.Tests;

[TestFixture]
public class OperandTests
{
    [TestCase("a", "A")]
    [TestCase("B", "B")]
    [TestCase("I", "I")]
    [TestCase("ixh", "IXH")]
    [TestCase("XH", "IXH")]
    [TestCase("HX", "IXH")]
    [TestCase("LX", "IXL")]
    [TestCase("yl", "IYL")]
    [TestCase("HY", "IYH")]
    public void Reg8(string text, string reg)
    {
        var o = Operand.Parse(text);
        Assert.That(o.Kind, Is.EqualTo(OperandKind.Reg8));
        Assert.That(o.Reg, Is.EqualTo(reg));
    }

    [TestCase("hl", "HL")]
    [TestCase("AF'", "AF'")]
    [TestCase("af'", "AF'")]
    [TestCase("IY", "IY")]
    public void Reg16(string text, string reg)
    {
        var o = Operand.Parse(text);
        Assert.That(o.Kind, Is.EqualTo(OperandKind.Reg16));
        Assert.That(o.Reg, Is.EqualTo(reg));
    }

    [TestCase("(HL)", "HL")]
    [TestCase("(c)", "C")]
    [TestCase("[SP]", "SP")]
    public void IndirectRegister(string text, string reg)
    {
        var o = Operand.Parse(text);
        Assert.That(o.Kind, Is.EqualTo(OperandKind.IndirectReg));
        Assert.That(o.Reg, Is.EqualTo(reg));
    }

    [TestCase("(IX+5)", "IX", "+5")]
    [TestCase("(iy-3)", "IY", "-3")]
    [TestCase("( IX + 2*3 )", "IX", "+ 2*3")]
    [TestCase("(IX)", "IX", "0")]
    [TestCase("[IY+1]", "IY", "+1")]
    public void Indexed(string text, string reg, string expr)
    {
        var o = Operand.Parse(text);
        Assert.That(o.Kind, Is.EqualTo(OperandKind.Indexed));
        Assert.That(o.Reg, Is.EqualTo(reg));
        Assert.That(o.Expr, Is.EqualTo(expr));
    }

    [TestCase("($1234)", "$1234")]
    [TestCase("[label+1]", "label+1")]
    [TestCase("(IXSTART)", "IXSTART")]
    [TestCase("((1+2)*3)", "(1+2)*3")]
    public void Memory(string text, string expr)
    {
        var o = Operand.Parse(text);
        Assert.That(o.Kind, Is.EqualTo(OperandKind.Memory));
        Assert.That(o.Expr, Is.EqualTo(expr));
    }

    [TestCase("5")]
    [TestCase("label")]
    [TestCase("(1)+(2)")]
    [TestCase("'A'")]
    public void Immediate(string text) => Assert.That(Operand.Parse(text).Kind, Is.EqualTo(OperandKind.Immediate));

    [TestCase("NZ", 0)]
    [TestCase("z", 1)]
    [TestCase("NC", 2)]
    [TestCase("C", 3)]
    [TestCase("PO", 4)]
    [TestCase("PE", 5)]
    [TestCase("P", 6)]
    [TestCase("m", 7)]
    [TestCase("label", -1)]
    public void ConditionIndex(string text, int index) =>
        Assert.That(Operand.Parse(text).ConditionIndex, Is.EqualTo(index));

    [TestCase("A", true)]
    [TestCase("hl", true)]
    [TestCase("NZ", true)]
    [TestCase("lx", true)]
    [TestCase("start", false)]
    [TestCase("F", false)]
    public void IsReservedWord(string name, bool reserved) =>
        Assert.That(Operand.IsReservedWord(name), Is.EqualTo(reserved));
}
