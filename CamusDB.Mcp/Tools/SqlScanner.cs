/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

namespace CamusDB.Mcp.Tools;

/// <summary>
/// A small scanner over raw SQL text for <see cref="StatementGuard"/>. It reads white space and
/// comments, words, and balanced parentheses, and it skips a <c>WITH</c> clause to find the statement
/// after it.
///
/// <para>It follows the CamusDB lexer for each token that can hold a parenthesis or a comment marker:</para>
/// <list type="bullet">
/// <item>plain literals (<c>'…'</c> and <c>"…"</c>): a doubled quote stays inside, and a backslash is an
/// ordinary character;</item>
/// <item>escape literals (<c>E'…'</c>): a backslash and the character after it are one unit;</item>
/// <item>delimited names (<c>`name`</c>) and dollar-quoted text (<c>$$…$$</c>, <c>$tag$…$tag$</c>, with
/// tags that compare exactly);</item>
/// <item>line comments (<c>--</c> to the end of the line) and block comments (<c>/* … */</c>, not
/// nested);</item>
/// <item>the <c>#-</c> operator, so <c>#--</c> is that operator and a minus sign, not a comment.</item>
/// </list>
///
/// <para>The CamusDB lexer refuses a character that no rule matches, so a statement that it cannot read
/// never runs. The scanner fails (returns <see cref="Failed"/>) where the lexer refuses the text. It
/// also fails where a literal after an <c>e</c> has two readings that end at different places, because
/// the scanner does not track whether that <c>e</c> starts a token. The guard refuses a statement that
/// the scanner cannot read. So a difference between this scanner and the server can refuse a statement,
/// but it cannot let a write through a read-only tool.</para>
/// </summary>
internal static class SqlScanner
{
    /// <summary>The value a scan returns when it cannot read the text.</summary>
    public const int Failed = -1;

    private static readonly char[] LineEnds = ['\r', '\n'];

    /// <summary>The index of the first character at or after <paramref name="i"/> that is not white
    /// space and not in a comment. An unclosed block comment runs to the end of the text.</summary>
    public static int SkipTrivia(string sql, int i)
    {
        while (i < sql.Length)
        {
            char c = sql[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '-' && CharAt(sql, i + 1) == '-')
            {
                int end = sql.IndexOfAny(LineEnds, i + 2);
                i = end < 0 ? sql.Length : end;
            }
            else if (c == '/' && CharAt(sql, i + 1) == '*')
            {
                int end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
            }
            else
            {
                break;
            }
        }

        return i;
    }

    /// <summary>Like <see cref="SkipTrivia"/>, and also skips each opening parenthesis, so the result
    /// is the start of the first word of <c>(SELECT …) UNION …</c>.</summary>
    public static int SkipTriviaAndOpenParens(string sql, int i)
    {
        while (true)
        {
            i = SkipTrivia(sql, i);
            if (CharAt(sql, i) != '(')
                return i;
            i++;
        }
    }

    /// <summary>
    /// The uppercased word (<c>[A-Za-z_][A-Za-z0-9_]*</c>) that starts at <paramref name="i"/>, or an
    /// empty string when no word starts there. <paramref name="end"/> is the index after the word.
    /// </summary>
    public static string ReadWord(string sql, int i, out int end)
    {
        end = i;
        if (!IsNameStart(CharAt(sql, i)))
            return "";

        end = i + 1;
        while (IsNameChar(CharAt(sql, end)))
            end++;

        return sql[i..end].ToUpperInvariant();
    }

    /// <summary>
    /// The index of the statement after the <c>WITH</c> clause whose list starts at
    /// <paramref name="i"/> (just after the <c>WITH</c> keyword), or <see cref="Failed"/> when the text
    /// does not have the form
    /// <c>[RECURSIVE] name [(columns)] AS [[NOT] MATERIALIZED] (query) [, …]</c>.
    /// The server parses only a query in parentheses as the body of a common table expression, so the
    /// statement after the clause is the only part of the text that can write.
    /// </summary>
    public static int SkipWithList(string sql, int i)
    {
        i = SkipTrivia(sql, i);

        // RECURSIVE is not reserved: it is the keyword only when a name follows it, and else it is the
        // name of the first common table expression.
        if (ReadWord(sql, i, out int afterRecursive) == "RECURSIVE")
        {
            int next = SkipTrivia(sql, afterRecursive);
            string word = ReadWord(sql, next, out _);
            if ((word.Length > 0 && word != "AS") || CharAt(sql, next) == '`')
                i = next;
        }

        while (true)
        {
            i = SkipName(sql, SkipTrivia(sql, i));
            if (i == Failed)
                return Failed;

            i = SkipTrivia(sql, i);
            if (CharAt(sql, i) == '(')
            {
                i = SkipParenthesized(sql, i);
                if (i == Failed)
                    return Failed;
                i = SkipTrivia(sql, i);
            }

            if (ReadWord(sql, i, out int afterAs) != "AS")
                return Failed;

            i = SkipTrivia(sql, afterAs);
            if (ReadWord(sql, i, out int afterNot) == "NOT")
                i = SkipTrivia(sql, afterNot);
            if (ReadWord(sql, i, out int afterMaterialized) == "MATERIALIZED")
                i = SkipTrivia(sql, afterMaterialized);

            if (CharAt(sql, i) != '(')
                return Failed;

            i = SkipParenthesized(sql, i);
            if (i == Failed)
                return Failed;

            i = SkipTrivia(sql, i);
            if (CharAt(sql, i) != ',')
                return i;

            i++;
        }
    }

    /// <summary>
    /// The index after the <c>)</c> that closes the <c>(</c> at <paramref name="open"/>, or
    /// <see cref="Failed"/> when the text ends first or holds a token the lexer refuses. Parentheses in
    /// literals, delimited names, dollar-quoted text and comments do not count.
    /// </summary>
    public static int SkipParenthesized(string sql, int open)
    {
        int depth = 0;
        int i = open;
        while (i < sql.Length)
        {
            char c = sql[i];
            switch (c)
            {
                case '(':
                    depth++;
                    i++;
                    break;

                case ')':
                    depth--;
                    i++;
                    if (depth == 0)
                        return i;
                    break;

                case '\'' or '"':
                    i = SkipLiteral(sql, i);
                    break;

                case '`':
                    i = SkipDelimitedName(sql, i);
                    break;

                case '$':
                    i = SkipDollarQuoted(sql, i);
                    break;

                case '-' when CharAt(sql, i + 1) == '-':
                case '/' when CharAt(sql, i + 1) == '*':
                    i = SkipTrivia(sql, i);
                    break;

                // "#-" is one token, so a "-" after it cannot start a line comment.
                case '#' when CharAt(sql, i + 1) == '-':
                    i += 2;
                    break;

                default:
                    i++;
                    break;
            }

            if (i == Failed)
                return Failed;
        }

        return Failed;
    }

    /// <summary>
    /// The index after the literal whose opening quote is at <paramref name="quote"/>.
    ///
    /// <para>After an <c>e</c> or <c>E</c>, the lexer reads an escape literal when that letter starts a
    /// token, and a plain literal when it does not (as in <c>name'…'</c>) or when the escape form does not
    /// match. The scanner does not track token starts, so it reads both forms. When only one form
    /// matches, it takes that one: if the server reads the other form, the server refuses the
    /// statement. When both forms match and end at different places, the scan fails.</para>
    /// </summary>
    private static int SkipLiteral(string sql, int quote)
    {
        char q = sql[quote];
        int plain = SkipQuoted(sql, quote, q, escapes: false);
        if (CharAt(sql, quote - 1) is not ('e' or 'E'))
            return plain;

        int escaped = SkipQuoted(sql, quote, q, escapes: true);
        if (escaped == Failed)
            return plain;
        if (plain == Failed)
            return escaped;

        return plain == escaped ? plain : Failed;
    }

    /// <summary>
    /// The index after the closing quote of the literal at <paramref name="open"/>, or
    /// <see cref="Failed"/> when the text ends first or the literal holds a control character, which
    /// the lexer refuses in any literal. A doubled quote stays inside. With
    /// <paramref name="escapes"/>, a backslash and the next character (not a line end) are one unit.
    /// </summary>
    private static int SkipQuoted(string sql, int open, char quote, bool escapes)
    {
        int j = open + 1;
        while (j < sql.Length)
        {
            char ch = sql[j];
            if (ch is '\a' or '\b' or '\f' or '\n' or '\r' or '\t' or '\v' or '\0')
                return Failed;

            if (escapes && ch == '\\')
            {
                if (CharAt(sql, j + 1) is '\0' or '\r' or '\n')
                    return Failed;
                j += 2;
                continue;
            }

            if (ch == quote)
            {
                if (CharAt(sql, j + 1) == quote)
                {
                    j += 2;
                    continue;
                }

                return j + 1;
            }

            j++;
        }

        return Failed;
    }

    /// <summary>Moves past a plain name or a delimited name, or returns <see cref="Failed"/> when no
    /// name starts at <paramref name="i"/>.</summary>
    private static int SkipName(string sql, int i)
    {
        if (CharAt(sql, i) == '`')
            return SkipDelimitedName(sql, i);

        ReadWord(sql, i, out int end);
        return end > i ? end : Failed;
    }

    /// <summary>The index after <c>`name`</c> at <paramref name="open"/>. The lexer accepts only a plain
    /// name between the backticks.</summary>
    private static int SkipDelimitedName(string sql, int open)
    {
        int j = open + 1;
        if (!IsNameStart(CharAt(sql, j)))
            return Failed;

        while (IsNameChar(CharAt(sql, j)))
            j++;

        return CharAt(sql, j) == '`' ? j + 1 : Failed;
    }

    /// <summary>The index after the dollar-quoted text that opens at <paramref name="open"/> with
    /// <c>$$</c> or <c>$tag$</c>. A <c>$</c> that opens no quote is refused by the lexer.</summary>
    private static int SkipDollarQuoted(string sql, int open)
    {
        int j = open + 1;
        if (IsNameStart(CharAt(sql, j)))
        {
            while (IsNameChar(CharAt(sql, j)))
                j++;
        }

        if (CharAt(sql, j) != '$')
            return Failed;

        string tag = sql[open..(j + 1)];
        int close = sql.IndexOf(tag, j + 1, StringComparison.Ordinal);
        return close < 0 ? Failed : close + tag.Length;
    }

    /// <summary>The character at <paramref name="i"/>, or <c>'\0'</c> outside the text.</summary>
    private static char CharAt(string sql, int i) => i >= 0 && i < sql.Length ? sql[i] : '\0';

    private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private static bool IsNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
}
