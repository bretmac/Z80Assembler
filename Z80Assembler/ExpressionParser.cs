using System.Globalization;

namespace Z80Assembler;

/// <summary>
/// Recursive-descent evaluator for assembler expressions.
/// <para>Numbers: 123, 123d, $FF, #FF, 0xFF, 0FFh, %1010, 0b1010, 1010b, 17o, 17q, 'A', "AB".</para>
/// <para>Operators (low to high): || &amp;&amp; | ^ &amp; (== = != &lt;&gt;) (&lt; &lt;= &gt; &gt;=) (&lt;&lt; &gt;&gt;) (+ -) (* / %) and unary - + ~ !.
/// Word forms OR XOR AND SHL SHR MOD NOT HIGH LOW are also accepted. <c>$</c> (or <c>*</c> as an operand) is the current address.
/// Comparisons yield -1 for true and 0 for false.</para>
/// </summary>
internal sealed class ExpressionParser
{
    private readonly string _s;
    private readonly Func<string, long?> _lookup;
    private readonly long _pc;
    private readonly bool _leftToRight;
    private int _i;

    private ExpressionParser(string s, Func<string, long?> lookup, long pc, bool leftToRight)
    {
        _s = s;
        _lookup = lookup;
        _pc = pc;
        _leftToRight = leftToRight;
    }

    /// <param name="lookup">Resolves a symbol; returns null if undefined (the value then counts as 0).</param>
    /// <param name="leftToRight">TASM rules: binary operators have no precedence and apply strictly left to right.</param>
    public static long Evaluate(string text, Func<string, long?> lookup, long pc, bool leftToRight = false)
    {
        var p = new ExpressionParser(text, lookup, pc, leftToRight);
        p.SkipWs();
        if (p.AtEnd) throw new AsmException("Missing expression");
        var v = p.ParseExpression();
        p.SkipWs();
        if (!p.AtEnd) throw new AsmException($"Unexpected '{p._s[p._i..]}' in expression");
        return v;
    }

    private bool AtEnd => _i >= _s.Length;
    private char Cur => _i < _s.Length ? _s[_i] : '\0';
    private char At(int k) => _i + k < _s.Length ? _s[_i + k] : '\0';

    private void SkipWs()
    {
        while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
    }

    /// <summary>Matches a symbolic operator, provided it is not the prefix of a longer one listed in <paramref name="notFollowedBy"/>.</summary>
    private bool Match(string op, string notFollowedBy = "")
    {
        SkipWs();
        if (string.CompareOrdinal(_s, _i, op, 0, op.Length) != 0) return false;
        var next = _i + op.Length < _s.Length ? _s[_i + op.Length] : '\0';
        if (next != '\0' && notFollowedBy.Contains(next)) return false;
        _i += op.Length;
        return true;
    }

    private bool MatchWord(string word)
    {
        SkipWs();
        if (_i + word.Length > _s.Length) return false;
        if (string.Compare(_s, _i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
        if (_i + word.Length < _s.Length && SourceText.IsIdentChar(_s[_i + word.Length])) return false;
        _i += word.Length;
        return true;
    }

    private static long Bool(bool b) => b ? -1 : 0;

    private long ParseExpression() => _leftToRight ? ParseLeftToRight() : ParseLogicalOr();

    // Longest symbols first so that "<<" is not read as "<".
    private static readonly string[] FlatOperators =
        ["||", "&&", "==", "!=", "<>", "<=", ">=", "<<", ">>", "<", ">", "=", "+", "-", "*", "/", "%", "&", "|", "^"];
    private static readonly string[] FlatWordOperators =
        ["OR", "XOR", "AND", "SHL", "SHR", "MOD", "EQ", "NE", "LT", "LE", "GT", "GE"];

    private long ParseLeftToRight()
    {
        var v = ParseUnary();
        while (true)
        {
            var op = FlatOperators.FirstOrDefault(o => Match(o)) ?? FlatWordOperators.FirstOrDefault(MatchWord);
            if (op is null) return v;
            var r = ParseUnary();
            v = op switch
            {
                "||" => Bool(v != 0 || r != 0),
                "&&" => Bool(v != 0 && r != 0),
                "==" or "=" or "EQ" => Bool(v == r),
                "!=" or "<>" or "NE" => Bool(v != r),
                "<=" or "LE" => Bool(v <= r),
                ">=" or "GE" => Bool(v >= r),
                "<" or "LT" => Bool(v < r),
                ">" or "GT" => Bool(v > r),
                "<<" or "SHL" => v << (int)r,
                ">>" or "SHR" => v >> (int)r,
                "+" => v + r,
                "-" => v - r,
                "*" => v * r,
                "/" => Divide(v, r, false),
                "%" or "MOD" => Divide(v, r, true),
                "&" or "AND" => v & r,
                "|" or "OR" => v | r,
                _ => v ^ r,
            };
        }
    }

    private long ParseLogicalOr()
    {
        var v = ParseLogicalAnd();
        while (Match("||"))
        {
            var r = ParseLogicalAnd();
            v = Bool(v != 0 || r != 0);
        }
        return v;
    }

    private long ParseLogicalAnd()
    {
        var v = ParseBitOr();
        while (Match("&&"))
        {
            var r = ParseBitOr();
            v = Bool(v != 0 && r != 0);
        }
        return v;
    }

    private long ParseBitOr()
    {
        var v = ParseBitXor();
        while (Match("|", "|") || MatchWord("OR")) v |= ParseBitXor();
        return v;
    }

    private long ParseBitXor()
    {
        var v = ParseBitAnd();
        while (Match("^") || MatchWord("XOR")) v ^= ParseBitAnd();
        return v;
    }

    private long ParseBitAnd()
    {
        var v = ParseEquality();
        while (Match("&", "&") || MatchWord("AND")) v &= ParseEquality();
        return v;
    }

    private long ParseEquality()
    {
        var v = ParseRelational();
        while (true)
        {
            if (Match("==") || Match("=") || MatchWord("EQ")) v = Bool(v == ParseRelational());
            else if (Match("!=") || Match("<>") || MatchWord("NE")) v = Bool(v != ParseRelational());
            else return v;
        }
    }

    private long ParseRelational()
    {
        var v = ParseShift();
        while (true)
        {
            if (Match("<=") || MatchWord("LE")) v = Bool(v <= ParseShift());
            else if (Match(">=") || MatchWord("GE")) v = Bool(v >= ParseShift());
            else if (Match("<", "<>=") || MatchWord("LT")) v = Bool(v < ParseShift());
            else if (Match(">", ">=") || MatchWord("GT")) v = Bool(v > ParseShift());
            else return v;
        }
    }

    private long ParseShift()
    {
        var v = ParseAdditive();
        while (true)
        {
            if (Match("<<") || MatchWord("SHL")) v <<= (int)ParseAdditive();
            else if (Match(">>") || MatchWord("SHR")) v >>= (int)ParseAdditive();
            else return v;
        }
    }

    private long ParseAdditive()
    {
        var v = ParseMultiplicative();
        while (true)
        {
            if (Match("+")) v += ParseMultiplicative();
            else if (Match("-")) v -= ParseMultiplicative();
            else return v;
        }
    }

    private long ParseMultiplicative()
    {
        var v = ParseUnary();
        while (true)
        {
            if (Match("*")) v *= ParseUnary();
            else if (Match("/")) v = Divide(v, ParseUnary(), false);
            else if (Match("%") || MatchWord("MOD")) v = Divide(v, ParseUnary(), true);
            else return v;
        }
    }

    private static long Divide(long a, long b, bool mod)
    {
        if (b == 0) throw new AsmException("Division by zero");
        return mod ? a % b : a / b;
    }

    private long ParseUnary()
    {
        SkipWs();
        if (Match("-")) return -ParseUnary();
        if (Match("+")) return ParseUnary();
        if (Match("~")) return ~ParseUnary();
        if (Match("!", "=")) return Bool(ParseUnary() == 0);
        if (UnaryWordAhead("NOT")) return ~ParseUnary();
        if (UnaryWordAhead("HIGH")) return (ParseUnary() >> 8) & 0xFF;
        if (UnaryWordAhead("LOW")) return ParseUnary() & 0xFF;
        return ParsePrimary();
    }

    // A unary keyword only counts if an operand follows it; otherwise it is an ordinary symbol name.
    private bool UnaryWordAhead(string word)
    {
        var save = _i;
        if (!MatchWord(word)) return false;
        SkipWs();
        if (AtEnd || Cur is ')' or ']' or ',' || IsBinaryOperatorStart())
        {
            _i = save;
            return false;
        }
        return true;
    }

    private bool IsBinaryOperatorStart() => Cur is '*' or '/' or '%' or '|' or '^' or '&' or '=' or '<' or '>';

    private long ParsePrimary()
    {
        SkipWs();
        var c = Cur;

        if (c is '(' or '[')
        {
            var close = c == '(' ? ')' : ']';
            _i++;
            var v = ParseExpression();
            SkipWs();
            if (Cur != close) throw new AsmException($"Missing '{close}' in expression");
            _i++;
            return v;
        }

        if (char.IsDigit(c))
        {
            var start = _i;
            while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
            return ParseNumber(_s[start.._i].Replace("_", ""));
        }

        if (c is '$' or '#' && Uri.IsHexDigit(At(1)))
        {
            _i++;
            return ReadDigits(16, c.ToString());
        }

        if (c == '$')
        {
            _i++;
            return _pc;
        }

        if (c == '*')
        {
            _i++;
            return _pc;
        }

        if (c == '%' && At(1) is '0' or '1')
        {
            _i++;
            return ReadDigits(2, "%");
        }

        if (c is '\'' or '"')
        {
            var end = SourceText.SkipString(_s, _i);
            var lit = _s[_i..end];
            _i = end;
            if (!SourceText.TryParseString(lit, out var str)) throw new AsmException($"Unterminated string {lit}");
            if (str.Length == 0) throw new AsmException("Empty character constant");
            if (str.Length > 4) throw new AsmException($"Character constant {lit} is too long");
            long v = 0;
            foreach (var ch in str) v = (v << 8) | (byte)ch;
            return v;
        }

        if (SourceText.IsIdentStart(c))
        {
            var start = _i;
            while (_i < _s.Length && SourceText.IsIdentChar(_s[_i])) _i++;
            var name = _s[start.._i];
            return _lookup(name) ?? 0;
        }

        throw new AsmException(AtEnd ? "Unexpected end of expression" : $"Unexpected '{c}' in expression");
    }

    private long ReadDigits(int radix, string prefix)
    {
        var start = _i;
        while (_i < _s.Length && (char.IsLetterOrDigit(_s[_i]) || _s[_i] == '_')) _i++;
        return ParseRadix(_s[start.._i].Replace("_", ""), radix, prefix + _s[start.._i]);
    }

    private static long ParseNumber(string tok)
    {
        var lower = tok.ToLowerInvariant();
        if (lower.Length > 2 && lower.StartsWith("0x")) return ParseRadix(tok[2..], 16, tok);
        if (lower.EndsWith('h')) return ParseRadix(tok[..^1], 16, tok);
        if (lower.Length > 2 && lower.StartsWith("0b") && lower[2..].All(ch => ch is '0' or '1')) return ParseRadix(tok[2..], 2, tok);
        if (lower.EndsWith('b') && lower[..^1].All(ch => ch is '0' or '1')) return ParseRadix(tok[..^1], 2, tok);
        if (lower.EndsWith('o') || lower.EndsWith('q')) return ParseRadix(tok[..^1], 8, tok);
        if (lower.EndsWith('d')) return ParseRadix(tok[..^1], 10, tok);
        return ParseRadix(tok, 10, tok);
    }

    private static long ParseRadix(string digits, int radix, string original)
    {
        if (digits.Length == 0) throw new AsmException($"Invalid number '{original}'");
        try
        {
            return radix switch
            {
                16 => long.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
                10 => long.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture),
                _ => Convert.ToInt64(digits, radix),
            };
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            throw new AsmException($"Invalid number '{original}'");
        }
    }
}
