using System.Text;

namespace Z80Assembler;

/// <summary>Low-level helpers for scanning assembly source text (quotes, comments, operand lists).</summary>
internal static class SourceText
{
    public static bool IsIdentStart(char c) => char.IsLetter(c) || c is '_' or '.' or '?' or '@';
    public static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '.' or '?' or '@';

    /// <summary>
    /// A quote character opens a string unless it directly follows a letter or digit,
    /// so that <c>AF'</c> is not mistaken for the start of a character literal.
    /// </summary>
    public static bool OpensQuote(string s, int i) =>
        s[i] == '"' || (s[i] == '\'' && (i == 0 || !char.IsLetterOrDigit(s[i - 1])));

    /// <summary>
    /// Returns the index just past the string literal starting at <paramref name="i"/>.
    /// A doubled quote inside the string is an escaped quote; inside double quotes a backslash
    /// escapes the next character.
    /// </summary>
    public static int SkipString(string s, int i)
    {
        var q = s[i++];
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\' && q == '"' && i + 1 < s.Length) { i += 2; continue; }
            if (c == q)
            {
                if (i + 1 < s.Length && s[i + 1] == q) { i += 2; continue; }
                return i + 1;
            }
            i++;
        }
        return i; // unterminated: runs to end of line
    }

    /// <summary>Removes a trailing <c>;</c> comment, ignoring semicolons inside strings.</summary>
    public static string StripComment(string line)
    {
        for (var i = 0; i < line.Length;)
        {
            if (line[i] == ';') return line[..i].TrimEnd();
            if (OpensQuote(line, i)) { i = SkipString(line, i); continue; }
            i++;
        }
        return line.TrimEnd();
    }

    /// <summary>
    /// Splits an operand field on top-level commas, respecting quotes and brackets.
    /// With <paramref name="angleBrackets"/>, &lt;...&gt; also groups (macro arguments).
    /// </summary>
    public static List<string> SplitOperands(string s, bool angleBrackets = false)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(s)) return result;

        var depth = 0;
        var startIdx = 0;
        for (var i = 0; i < s.Length;)
        {
            var c = s[i];
            if (OpensQuote(s, i)) { i = SkipString(s, i); continue; }
            if (c is '(' or '[' || (angleBrackets && c == '<' && depth == 0 && LooksLikeAngleGroup(s, i))) depth++;
            else if ((c is ')' or ']' || (angleBrackets && c == '>')) && depth > 0) depth--;
            else if (c == ',' && depth == 0)
            {
                result.Add(s[startIdx..i].Trim());
                startIdx = i + 1;
            }
            i++;
        }
        result.Add(s[startIdx..].Trim());
        return result;
    }

    // Only treat '<' as a grouping bracket when it starts an argument (e.g. "<a,b>"), not "x<y".
    private static bool LooksLikeAngleGroup(string s, int i)
    {
        var j = i - 1;
        while (j >= 0 && char.IsWhiteSpace(s[j])) j--;
        return j < 0 || s[j] == ',';
    }

    /// <summary>If <paramref name="s"/> is wrapped in one matching pair of ( ) or [ ], returns the inside.</summary>
    public static bool TryUnwrapBrackets(string s, out string inner)
    {
        inner = "";
        if (s.Length < 2 || s[0] is not ('(' or '[')) return false;
        var open = s[0];
        var close = open == '(' ? ')' : ']';
        var depth = 0;
        for (var i = 0; i < s.Length;)
        {
            if (OpensQuote(s, i)) { i = SkipString(s, i); continue; }
            if (s[i] == open) depth++;
            else if (s[i] == close && --depth == 0)
            {
                if (i != s.Length - 1) return false;
                inner = s[1..^1].Trim();
                return true;
            }
            i++;
        }
        return false;
    }

    /// <summary>
    /// If the whole of <paramref name="s"/> is a single quoted string, decodes it.
    /// Double-quoted strings support \n \r \t \0 \\ \" \' escapes; both kinds allow doubled quotes.
    /// </summary>
    public static bool TryParseString(string s, out string value)
    {
        value = "";
        s = s.Trim();
        if (s.Length < 2 || s[0] is not ('"' or '\'')) return false;
        if (SkipString(s, 0) != s.Length || s[^1] != s[0]) return false;

        var q = s[0];
        var sb = new StringBuilder();
        for (var i = 1; i < s.Length - 1; i++)
        {
            var c = s[i];
            if (c == q) { sb.Append(q); i++; continue; } // doubled quote
            if (c == '\\' && q == '"' && i + 1 < s.Length - 1)
            {
                var e = s[++i];
                sb.Append(e switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '0' => '\0',
                    'a' => '\a',
                    'b' => '\b',
                    'e' => '\x1B',
                    _ => e,
                });
                continue;
            }
            sb.Append(c);
        }
        value = sb.ToString();
        return true;
    }

    /// <summary>Reads a file name operand: "name", 'name', &lt;name&gt; or a bare word. No escapes are processed.</summary>
    public static string ParseFileName(string s)
    {
        s = s.Trim();
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'') || (s[0] == '<' && s[^1] == '>')))
            return s[1..^1];
        return s;
    }
}
