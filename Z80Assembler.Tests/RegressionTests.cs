using System.Text.RegularExpressions;
using Z80Disassembler;

namespace Z80Assembler.Tests;

/// <summary>
/// Whole-program regression tests using the files in TestData:
/// <list type="bullet">
/// <item>test.asm / tasm.asm: every "; => xx" comment is checked against the bytes produced, then the
/// output is compared with the saved test.bin / tasm.bin.</item>
/// <item>errors.asm: exactly the errors named by its "; error: text" comments are reported.</item>
/// </list>
/// To accept an intended change to test.asm or tasm.asm, run the tests with the environment variable
/// Z80_UPDATE_REFERENCE=1: the reference .bin files in the source folder are rewritten, but only when
/// every "; =>" check passes.
/// </summary>
[TestFixture]
public partial class RegressionTests
{
    [GeneratedRegex(@";\s*=>\s*((?:[0-9A-Fa-f]{2}\s*)*)$")]
    private static partial Regex ExpectedBytes();

    [GeneratedRegex(@";\s*error:\s*(.+?)\s*$")]
    private static partial Regex ExpectedError();

    [GeneratedRegex(@"^\s*\S*\s*[.#]?include\b", RegexOptions.IgnoreCase)]
    private static partial Regex IncludeLine();

    private static string DataFile(string name) => Path.Combine(Asm.TestDataDir, name);

    private static AssemblyResult AssembleFile(string name, AssemblerOptions? options = null)
    {
        var result = new Assembler(options).Assemble(DataFile(name));
        Assert.That(result.Errors.Select(e => e.ToString()), Is.Empty, $"{name} has errors");
        return result;
    }

    [TestCase("test.asm", "test.bin", false, 1306)]
    [TestCase("tasm.asm", "tasm.bin", true, 14)]
    public void ProgramProducesTheAnnotatedBytes(string source, string reference, bool tasm, int expectedChecks)
    {
        var result = AssembleFile(source, new AssemblerOptions { LeftToRightExpressions = tasm });
        var (checks, failures) = CheckAnnotations(result.Listing);

        Assert.That(failures, Is.Empty, string.Join("\n", failures));
        Assert.That(checks, Is.EqualTo(expectedChecks), "number of '; =>' annotations checked");

        if (Environment.GetEnvironmentVariable("Z80_UPDATE_REFERENCE") == "1")
            File.WriteAllBytes(Path.Combine(SourceTestDataDir(), reference), result.ToBinary());
    }

    [TestCase("test.asm", "test.bin", false)]
    [TestCase("tasm.asm", "tasm.bin", true)]
    public void ProgramMatchesReferenceBinary(string source, string reference, bool tasm)
    {
        var actual = AssembleFile(source, new AssemblerOptions { LeftToRightExpressions = tasm }).ToBinary();
        var expected = File.ReadAllBytes(DataFile(reference));

        Assert.That(actual.Length, Is.EqualTo(expected.Length), "length");
        var firstDiff = Enumerable.Range(0, expected.Length).FirstOrDefault(i => actual[i] != expected[i], -1);
        Assert.That(firstDiff, Is.EqualTo(-1),
            firstDiff < 0 ? "" : $"first difference at offset ${firstDiff:X4}: expected {expected[firstDiff]:X2}, got {actual[firstDiff]:X2}");
    }

    [Test]
    public void TestProgramReportsItsDisplayMessage()
    {
        var result = AssembleFile("test.asm");
        Assert.That(result.Messages, Has.Some.StartsWith("test.asm: "));
        Assert.That(result.EntryPoint, Is.EqualTo(0x8000));
    }

    [Test]
    public void ErrorsProgramReportsExactlyTheExpectedErrors()
    {
        var path = DataFile("errors.asm");
        var expected = File.ReadAllLines(path)
            .Select((text, i) => (Line: i + 1, Match: ExpectedError().Match(text)))
            .Where(x => x.Match.Success)
            .ToDictionary(x => x.Line, x => x.Match.Groups[1].Value);

        var errors = new Assembler().Assemble(path).Errors.ToList();
        var problems = new List<string>();

        foreach (var (line, text) in expected)
        {
            var onLine = errors.Where(e => e.Line == line).Select(e => e.Message).ToList();
            if (!onLine.Any(m => m.Contains(text, StringComparison.OrdinalIgnoreCase)))
                problems.Add($"line {line}: expected an error containing '{text}', got: {(onLine.Count > 0 ? string.Join(" | ", onLine) : "none")}");
        }
        foreach (var e in errors.Where(e => !expected.ContainsKey(e.Line)))
            problems.Add($"unexpected error on line {e.Line}: {e.Message}");

        Assert.That(problems, Is.Empty, string.Join("\n", problems));
        Assert.That(expected, Has.Count.EqualTo(34));
    }

    /// <summary>opcodes.inc must contain every standard encoding the disassembler knows of.</summary>
    [Test]
    public void OpcodeTableCoversEveryStandardEncoding()
    {
        byte[] pad = [0x05, 0x34, 0x12];
        var sequences = new List<byte[]>();
        for (var op = 0; op < 256; op++)
        {
            if (op is not (0xCB or 0xDD or 0xED or 0xFD)) sequences.Add([(byte)op, .. pad]);
            sequences.Add([0xCB, (byte)op]);
            sequences.Add([0xED, (byte)op, .. pad]);
            foreach (byte prefix in new byte[] { 0xDD, 0xFD })
            {
                if (op is not (0xCB or 0xDD or 0xED or 0xFD)) sequences.Add([prefix, (byte)op, .. pad]);
                sequences.Add([prefix, 0xCB, 0x05, (byte)op]);
            }
        }

        var standard = new HashSet<string>();
        foreach (var seq in sequences)
        {
            var ins = Z80Decoder.Decode(seq, 0, seq.Length, 0);
            if (ins.IsStandardEncoding && !ins.Text.StartsWith("DB ")) standard.Add(Asm.ToHex(ins.Bytes));
        }

        var result = AssembleFile("test.asm");
        var inTable = result.Listing
            .Where(l => Path.GetFileName(l.Source.File) == "opcodes.inc" && l.Bytes.Length > 0)
            .Select(l => Asm.ToHex(l.Bytes))
            .ToHashSet();

        Assert.That(standard.Except(inTable), Is.Empty, "standard encodings missing from opcodes.inc");
        Assert.That(standard, Has.Count.GreaterThan(1100));
    }

    [Test]
    public void ReferenceBinaryRoundTripsThroughTheDisassembler() =>
        AssertRoundTrip(File.ReadAllBytes(DataFile("test.bin")), 0x8000);

    [TestCase(1, 0)]
    [TestCase(2, 0x8000)]
    [TestCase(3, 0xC000)]
    public void RandomBytesRoundTripThroughTheDisassembler(int seed, int org)
    {
        var data = new byte[0x10000 - org];
        new Random(seed).NextBytes(data);
        AssertRoundTrip(data, org);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// Each "; => xx" line must produce exactly those bytes, including the lines it expands into:
    /// every following listing entry up to the next ordinary line of the same file with a higher line
    /// number. Lines from another file only count for the INCLUDE line that pulled them in.
    /// </summary>
    private static (int Checks, List<string> Failures) CheckAnnotations(List<ListingLine> listing)
    {
        var failures = new List<string>();
        var checks = 0;
        for (var i = 0; i < listing.Count; i++)
        {
            var e = listing[i];
            if (e.Source.Context is not null) continue;
            var m = ExpectedBytes().Match(e.Source.Text);
            if (!m.Success) continue;

            var expected = string.Join(" ", m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
            var actual = new List<byte>(e.Bytes);
            var isInclude = IncludeLine().IsMatch(e.Source.Text);
            for (var j = i + 1; j < listing.Count; j++)
            {
                var n = listing[j];
                var expansion = n.Source.Context is not null;
                if (!expansion && n.Source.File == e.Source.File && n.Source.LineNumber > e.Source.LineNumber) break;
                if (!expansion && n.Source.File != e.Source.File && !isInclude) break;
                actual.AddRange(n.Bytes);
            }

            checks++;
            if (Asm.ToHex(actual) != expected)
                failures.Add($"{Path.GetFileName(e.Source.File)}({e.Source.LineNumber}): {e.Source.Text.Trim()}\n  expected {expected}\n  actual   {Asm.ToHex(actual)}");
        }
        return (checks, failures);
    }

    /// <summary>Disassembles with the disassembler's --labels --asm output, reassembles and compares.</summary>
    private static void AssertRoundTrip(byte[] data, int org)
    {
        var source = Disassembler.Render(data, new DisassemblyOptions { Org = org, Labels = true, AssemblerSource = true }, "roundtrip.bin");

        var result = Asm.Run(source, fileName: "roundtrip.asm");
        Assert.That(result.Errors.Take(10).Select(e => e.ToString()), Is.Empty);
        var rebuilt = result.ToBinary();
        Assert.That(result.Start, Is.EqualTo(org));
        Assert.That(rebuilt, Is.EqualTo(data));
    }

    /// <summary>The TestData folder in the source tree (not the copy in the build output).</summary>
    private static string SourceTestDataDir([System.Runtime.CompilerServices.CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "TestData");
}
