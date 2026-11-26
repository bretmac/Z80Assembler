namespace Z80Assembler.Tests;

/// <summary>Helpers for assembling source text in tests.</summary>
internal static class Asm
{
    public static string TestDataDir => Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData");

    /// <summary>Assembles <paramref name="source"/>; relative includes resolve from TestData.</summary>
    public static AssemblyResult Run(string source, AssemblerOptions? options = null, string fileName = "inline.asm") =>
        new Assembler(options).AssembleSource(source, Path.Combine(TestDataDir, fileName));

    /// <summary>Assembles source that must have no errors and returns the binary.</summary>
    public static byte[] Bytes(string source, AssemblerOptions? options = null)
    {
        var result = Run(source, options);
        Assert.That(result.Errors.Select(e => e.ToString()), Is.Empty, "unexpected errors");
        return result.ToBinary();
    }

    /// <summary>Assembles source that must have no errors and returns the binary as "AA BB CC".</summary>
    public static string Hex(string source, AssemblerOptions? options = null) => ToHex(Bytes(source, options));

    /// <summary>Assembles one instruction or directive, indented, and returns its bytes as "AA BB CC".</summary>
    public static string Line(string line, AssemblerOptions? options = null) => Hex("        " + line, options);

    /// <summary>Error messages produced by assembling <paramref name="source"/>.</summary>
    public static List<string> Errors(string source, AssemblerOptions? options = null) =>
        Run(source, options).Errors.Select(e => e.Message).ToList();

    public static string ToHex(IEnumerable<byte> bytes) => string.Join(" ", bytes.Select(b => b.ToString("X2")));

    /// <summary>Joins lines with newlines, indenting any line that doesn't start with a label marker '|'.</summary>
    public static string Src(params string[] lines) =>
        string.Join("\n", lines.Select(l => l.StartsWith('|') ? l[1..] : "        " + l));
}
