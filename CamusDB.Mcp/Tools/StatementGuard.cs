
/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.RegularExpressions;
using CamusDB.Client;

namespace CamusDB.Mcp.Tools;

/// <summary>
/// Classifies a SQL statement by its leading keyword and enforces the statement-kind allow-list
/// before any execution. This is the security boundary of the MCP server: a caller must not be
/// able to smuggle a mutating statement through a read-only tool.
///
/// The classifier is self-contained (no SQL parser dependency). It skips white space, comments —
/// both line comments (<c>-- … end-of-line</c>) and block comments (<c>/* … */</c>) — and opening
/// parentheses, because a leading comment must not hide the real first keyword. It then reads the
/// first identifier token and matches it case-insensitively against the allow-list. The token is the
/// maximal leading identifier, so <c>SELECTED</c> or <c>SHOWROOM</c> never false-match
/// <c>SELECT</c>/<c>SHOW</c>.
///
/// A statement that starts with a <c>WITH</c> clause runs the statement after the clause, and the server
/// accepts a write there (<c>WITH s AS (…) UPDATE …</c>). The body of each common table expression is a
/// query in parentheses, which cannot write. So the classifier skips the clause with
/// <see cref="SqlScanner"/>, which reads literals, comments and dollar-quoted text as the lexer does, and
/// classifies the statement after it. A <c>WITH</c> clause that the scanner cannot read is refused.
///
/// A leading keyword alone does not make a statement read-only: a <c>SELECT</c> with no
/// <c>FROM</c> may call <c>nextval</c> or <c>setval</c>, and both move a sequence counter (the
/// server authorizes them as writes). The read-only checks therefore also refuse any call to
/// either function.
///
/// A <c>SELECT … FOR UPDATE</c> is also refused where it would run: it takes exclusive row locks
/// in its own read-write transaction and needs the UPDATE privilege. Plain <c>EXPLAIN</c> of a
/// locking read takes no lock, so only <c>EXPLAIN (ANALYZE)</c> refuses it.
/// </summary>
public static partial class StatementGuard
{
    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex BlockCommentRegex();

    [GeneratedRegex(@"--[^\r\n]*")]
    private static partial Regex LineCommentRegex();

    // An optional quote or backtick around the name covers a quoted function name.
    [GeneratedRegex(@"(?<![a-zA-Z0-9_])[`""]?(nextval|setval)[`""]?\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex SequenceWriteCallRegex();

    // FOR SHARE and FOR KEY SHARE are refused by the server today; they are listed so a future
    // server that accepts them cannot take a lock through a read tool.
    [GeneratedRegex(@"(?<![a-zA-Z0-9_])FOR\s+(NO\s+KEY\s+UPDATE|UPDATE|KEY\s+SHARE|SHARE)(?![a-zA-Z0-9_])", RegexOptions.IgnoreCase)]
    private static partial Regex LockingClauseRegex();

    [GeneratedRegex(@"(?<![a-zA-Z0-9_])EXPLAIN\s*\(\s*ANALYZE\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex ExplainAnalyzeRegex();

    /// <summary>
    /// Returns true when the statement has a row-locking clause (<c>FOR UPDATE</c>,
    /// <c>FOR NO KEY UPDATE</c>, <c>FOR SHARE</c>, <c>FOR KEY SHARE</c>). Like
    /// <see cref="SequenceWriteCall"/>, the search runs over the raw and the comment-stripped text, and
    /// a string literal that contains the words is a false positive, which is the safe direction.
    /// </summary>
    public static bool HasLockingClause(string sql)
    {
        if (string.IsNullOrEmpty(sql))
            return false;

        return LockingClauseRegex().IsMatch(sql) || LockingClauseRegex().IsMatch(StripComments(sql));
    }

    private static void AssertNoLockingClause(string sql, string tool, string reason)
    {
        if (HasLockingClause(sql))
            throw new CamusException("CADB0400", $"{tool} does not accept row-locking reads (FOR UPDATE): {reason}");
    }

    private static string StripComments(string sql) =>
        LineCommentRegex().Replace(BlockCommentRegex().Replace(sql, " "), " ");

    /// <summary>
    /// Returns the name of a sequence-mutating function (<c>nextval</c> or <c>setval</c>) the
    /// statement calls, or null when it calls neither. The search runs over the raw text and over
    /// the comment-stripped text, and a match in either counts: the raw text catches a call that a
    /// comment-like string literal (<c>'/*'</c>) would make the stripper remove, and the stripped
    /// text catches a call split by a comment (<c>setval/**/(</c>). A literal that merely contains
    /// the text <c>nextval(</c> is a false positive, which is the safe direction.
    /// </summary>
    public static string? SequenceWriteCall(string sql)
    {
        if (string.IsNullOrEmpty(sql))
            return null;

        Match match = SequenceWriteCallRegex().Match(sql);
        if (!match.Success)
            match = SequenceWriteCallRegex().Match(StripComments(sql));

        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static void AssertNoSequenceWrite(string sql, string tool)
    {
        if (SequenceWriteCall(sql) is { } function)
            throw new CamusException(
                "CADB0400",
                $"{tool} does not accept statements that call {function}(): it moves a sequence counter, so it is a write.");
    }

    /// <summary>
    /// Returns the uppercased leading keyword of the statement (empty string when the statement has no
    /// leading identifier). White space, comments and opening parentheses before it are skipped, so a set
    /// operation whose first operand is parenthesized (<c>(SELECT …) UNION SELECT …</c>) classifies as
    /// SELECT, and a statement that starts with a <c>WITH</c> clause classifies as WITH.
    /// </summary>
    public static string FirstKeyword(string sql)
    {
        if (sql is null)
            return "";

        return SqlScanner.ReadWord(sql, SqlScanner.SkipTriviaAndOpenParens(sql, 0), out _);
    }

    /// <summary>
    /// Returns the uppercased keyword of the statement that runs. For a statement with no <c>WITH</c>
    /// clause, it is the <see cref="FirstKeyword"/>. For a statement that starts with a <c>WITH</c>
    /// clause, it is the first keyword after the clause: <c>SELECT</c> in <c>WITH s AS (…) SELECT …</c>
    /// and <c>UPDATE</c> in <c>WITH s AS (…) UPDATE …</c>. A query in parentheses after the clause can
    /// have a <c>WITH</c> clause of its own, so the scan repeats. Returns <c>WITH</c> when a clause cannot
    /// be read or no keyword follows it, and the guard refuses that value.
    /// </summary>
    public static string StatementKeyword(string sql)
    {
        if (sql is null)
            return "";

        string keyword = SqlScanner.ReadWord(sql, SqlScanner.SkipTriviaAndOpenParens(sql, 0), out int end);
        while (keyword == "WITH")
        {
            int next = SqlScanner.SkipWithList(sql, end);
            if (next == SqlScanner.Failed)
                return "WITH";

            keyword = SqlScanner.ReadWord(sql, SqlScanner.SkipTriviaAndOpenParens(sql, next), out end);
            if (keyword.Length == 0)
                return "WITH";
        }

        return keyword;
    }

    /// <summary>
    /// The refusal for a statement that starts with a <c>WITH</c> clause and is not a <c>SELECT</c>:
    /// either the clause cannot be read, or a write follows it.
    /// </summary>
    private static CamusException NotAWithSelect(string tool, string keyword) => new(
        "CADB0400",
        keyword == "WITH"
            ? $"{tool} could not read the WITH clause. Write it as WITH [RECURSIVE] name [(columns)] AS (query) [, ...] followed by a SELECT."
            : $"{tool} accepts a WITH clause only in front of a SELECT; got '{keyword}' after it.");

    /// <summary>
    /// Asserts the statement is read-only: its first keyword must be <c>SELECT</c>, <c>SHOW</c>, or
    /// <c>DESCRIBE</c>/<c>DESC</c> (the CamusDB aliases of <c>SHOW COLUMNS FROM</c>), or it must be a
    /// <c>WITH</c> clause followed by a <c>SELECT</c>. Throws <see cref="CamusException"/> with code
    /// <c>CADB0400</c> for anything else (INSERT, UPDATE, DELETE, DROP, CREATE, ALTER, RENAME, EXPLAIN,
    /// WITH … UPDATE, …). Call before executing via <c>select_query</c> so no mutating SQL ever reaches
    /// the engine.
    /// </summary>
    public static void AssertReadOnly(string sql)
    {
        string first = FirstKeyword(sql);
        string keyword = StatementKeyword(sql);
        if (keyword == "SELECT" || (first != "WITH" && keyword is "SHOW" or "DESCRIBE" or "DESC"))
        {
            AssertNoSequenceWrite(sql, "select_query");
            AssertNoLockingClause(sql, "select_query",
                "it takes exclusive row locks in a read-write transaction, and the locks end with the statement.");
            return;
        }

        if (first == "WITH")
            throw NotAWithSelect("select_query", keyword);

        throw new CamusException(
            "CADB0400",
            $"select_query only accepts SELECT, SHOW and DESCRIBE statements; got '{(keyword.Length == 0 ? "<empty>" : keyword)}'. " +
            "Use the appropriate mutating tool instead.");
    }

    /// <summary>
    /// Asserts the statement is explainable: its first keyword must be <c>EXPLAIN</c>, or it must be a
    /// <c>SELECT</c> (bare or after a <c>WITH</c> clause), which the tool prefixes with EXPLAIN. Throws
    /// <see cref="CamusException"/> with code <c>CADB0400</c> for mutating statements. Returns
    /// <c>EXPLAIN</c> or <c>SELECT</c>, so the caller can tell an already-EXPLAIN statement from a query
    /// to prefix. A row-locking read is refused only when it runs: a query with <paramref name="mode"/>
    /// <c>analyze</c>, or an <c>EXPLAIN (ANALYZE)</c> statement.
    /// </summary>
    public static string AssertExplain(string sql, string? mode = null)
    {
        string first = FirstKeyword(sql);
        string keyword = first == "EXPLAIN" ? first : StatementKeyword(sql);
        if (keyword is "EXPLAIN" or "SELECT")
        {
            AssertNoSequenceWrite(sql, "explain_query");

            bool analyze = keyword == "SELECT"
                ? string.Equals(mode, "analyze", StringComparison.OrdinalIgnoreCase)
                : ExplainAnalyzeRegex().IsMatch(StripComments(sql));
            if (analyze)
                AssertNoLockingClause(sql, "explain_query in analyze mode",
                    "EXPLAIN (ANALYZE) runs the statement and takes the row locks. Use plan mode to see the plan.");
            return keyword;
        }

        if (first == "WITH")
            throw NotAWithSelect("explain_query", keyword);

        throw new CamusException(
            "CADB0400",
            $"explain_query only accepts EXPLAIN statements or SELECT statements; got '{(first.Length == 0 ? "<empty>" : first)}'.");
    }
}
