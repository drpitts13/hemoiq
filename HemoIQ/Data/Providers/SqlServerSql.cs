using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace HemoIQ.Data.Providers
{
    /// <summary>
    /// Rewrites the SQL that <see cref="DatabaseService"/> writes (SQLite dialect) into T-SQL for SQL
    /// Server (#44). Only lexical differences are rewritten here; statements whose structure differs
    /// (upserts, INSERT OR IGNORE, schema introspection, PRAGMAs) are written twice at their call site
    /// with <c>Sql(sqlite, sqlServer)</c>. Rewrites, outside string literals, quoted identifiers and comments:
    /// <list type="bullet">
    /// <item><c>$name</c> parameters become <c>@name</c>;</item>
    /// <item><c>last_insert_rowid()</c> becomes <c>CAST(@@IDENTITY AS BIGINT)</c> (the session's last identity, as SQLite's is the connection's);</item>
    /// <item><c>length(</c> becomes <c>LEN(</c>; <c>CAST(x AS INTEGER)</c> becomes <c>TRY_CAST(x AS INT)</c> (SQLite never fails a cast);</item>
    /// <item><c>COLLATE NOCASE</c> becomes a case-insensitive collation;</item>
    /// <item>a trailing <c>LIMIT n</c> becomes <c>OFFSET 0 ROWS FETCH NEXT n ROWS ONLY</c> (with <c>ORDER BY (SELECT NULL)</c> when the statement has no ORDER BY).</item>
    /// </list>
    /// SQLite-only SQL that would silently do the wrong thing (INSERT OR …, ON CONFLICT, PRAGMA,
    /// sqlite_master, sqlite_sequence, ATTACH, AUTOINCREMENT) throws <see cref="NotSupportedException"/>,
    /// so a statement that was missed fails loudly in the SQL Server tests instead.
    /// </summary>
    public static class SqlServerSql
    {
        /// <summary>The case-insensitive collation used for COLLATE NOCASE and for logins.</summary>
        public const string CaseInsensitiveCollation = "Latin1_General_100_CI_AS";

        /// <summary>
        /// The collation of every other text column: binary code-point order and case-sensitive
        /// comparison, like SQLite's BINARY (antigen names K and k must never be equal).
        /// </summary>
        public const string BinaryCollation = "Latin1_General_100_BIN2";

        private const int CacheLimit = 4096;
        private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);

        private static readonly string[] Unsupported =
        {
            "PRAGMA", "SQLITE_MASTER", "SQLITE_SEQUENCE", "ATTACH", "DETACH", "AUTOINCREMENT", "VACUUM", "GLOB",
        };

        /// <summary>Translates <paramref name="sql"/> (cached; translation is deterministic).</summary>
        public static string Translate(string sql)
        {
            ArgumentNullException.ThrowIfNull(sql);
            if (Cache.TryGetValue(sql, out var hit)) return hit;
            var result = TranslateCore(sql);
            if (Cache.Count < CacheLimit) Cache.TryAdd(sql, result);
            return result;
        }

        private static string TranslateCore(string sql)
        {
            var sb = new StringBuilder(sql.Length + 32);
            var orderByInStatement = false;
            var depth = 0;
            var previousWord = "";
            var i = 0;
            while (i < sql.Length)
            {
                var c = sql[i];
                // String literals, quoted identifiers and comments are copied as they are.
                if (c == '\'' || c == '"' || c == '[' || c == '`')
                {
                    var end = SkipQuoted(sql, i);
                    var quoted = sql.Substring(i, end - i);
                    // MySQL/SQLite backtick identifiers become [brackets].
                    sb.Append(c == '`' ? "[" + quoted[1..^1] + "]" : quoted);
                    i = end;
                    continue;
                }
                if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
                {
                    var end = sql.IndexOf('\n', i);
                    end = end < 0 ? sql.Length : end;
                    sb.Append(sql, i, end - i);
                    i = end;
                    continue;
                }
                if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
                {
                    var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? sql.Length : end + 2;
                    sb.Append(sql, i, end - i);
                    i = end;
                    continue;
                }
                if (c == '$' && i + 1 < sql.Length && IsIdentStart(sql[i + 1]))
                {
                    sb.Append('@');
                    i++;
                    continue;
                }
                if (c == '(') { depth++; sb.Append(c); i++; continue; }
                if (c == ')') { depth--; sb.Append(c); i++; continue; }
                if (c == ';' && depth == 0) { orderByInStatement = false; sb.Append(c); i++; previousWord = ""; continue; }
                if (IsIdentStart(c) && (i == 0 || !IsIdentPart(sql[i - 1]) && sql[i - 1] != '@' && sql[i - 1] != '$'))
                {
                    var end = i;
                    while (end < sql.Length && IsIdentPart(sql[end])) end++;
                    var word = sql.Substring(i, end - i);
                    var upper = word.ToUpperInvariant();
                    var next = SkipSpace(sql, end);

                    if (Array.IndexOf(Unsupported, upper) >= 0)
                        throw new NotSupportedException($"SQLite-only SQL reached the SQL Server provider ({word}): {Shorten(sql)}");
                    if (upper == "INSERT" && NextWord(sql, end) is "OR")
                        throw new NotSupportedException($"SQLite-only SQL reached the SQL Server provider (INSERT OR …): {Shorten(sql)}");
                    if (upper == "ON" && NextWord(sql, end) is "CONFLICT")
                        throw new NotSupportedException($"SQLite-only SQL reached the SQL Server provider (ON CONFLICT): {Shorten(sql)}");

                    if (upper == "LAST_INSERT_ROWID" && next < sql.Length && sql[next] == '(')
                    {
                        var close = SkipSpace(sql, next + 1);
                        if (close < sql.Length && sql[close] == ')')
                        {
                            sb.Append("CAST(@@IDENTITY AS BIGINT)");
                            i = close + 1;
                            previousWord = "";
                            continue;
                        }
                    }
                    if (upper == "LENGTH" && next < sql.Length && sql[next] == '(')
                    {
                        sb.Append("LEN");
                        i = end;
                        previousWord = upper;
                        continue;
                    }
                    if (upper == "CAST" && next < sql.Length && sql[next] == '(')
                    {
                        var close = MatchingParen(sql, next);
                        var inner = sql.Substring(next + 1, close - next - 1);
                        var asAt = LastTopLevelAs(inner);
                        if (asAt >= 0 && inner[(asAt + 2)..].Trim().Equals("INTEGER", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append("TRY_CAST(").Append(TranslateCore(inner[..asAt].TrimEnd())).Append(" AS INT)");
                            i = close + 1;
                            previousWord = "";
                            continue;
                        }
                    }
                    if (upper == "NOCASE" && previousWord == "COLLATE")
                    {
                        sb.Append(CaseInsensitiveCollation);
                        i = end;
                        previousWord = upper;
                        continue;
                    }
                    if (upper == "BY" && previousWord == "ORDER" && depth == 0)
                        orderByInStatement = true;
                    if (upper == "LIMIT" && depth == 0)
                    {
                        var countEnd = next;
                        if (countEnd < sql.Length && (sql[countEnd] == '$' || sql[countEnd] == '@')) countEnd++;
                        while (countEnd < sql.Length && IsIdentPart(sql[countEnd])) countEnd++;
                        var count = sql.Substring(next, countEnd - next);
                        if (count.Length == 0)
                            throw new NotSupportedException($"LIMIT without a row count: {Shorten(sql)}");
                        if (count[0] == '$') count = "@" + count[1..];
                        // Trim the whitespace already written before LIMIT, then append the T-SQL form.
                        while (sb.Length > 0 && char.IsWhiteSpace(sb[^1])) sb.Length--;
                        sb.Append(orderByInStatement ? " " : " ORDER BY (SELECT NULL) ");
                        sb.Append("OFFSET 0 ROWS FETCH NEXT ").Append(count).Append(" ROWS ONLY");
                        i = countEnd;
                        previousWord = "";
                        continue;
                    }

                    sb.Append(word);
                    previousWord = upper;
                    i = end;
                    continue;
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_';
        private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_';

        private static int SkipSpace(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static string NextWord(string s, int i)
        {
            i = SkipSpace(s, i);
            var end = i;
            while (end < s.Length && IsIdentPart(s[end])) end++;
            return s.Substring(i, end - i).ToUpperInvariant();
        }

        private static int SkipQuoted(string s, int i)
        {
            var open = s[i];
            var close = open == '[' ? ']' : open;
            var j = i + 1;
            while (j < s.Length)
            {
                if (s[j] == close)
                {
                    if (j + 1 < s.Length && s[j + 1] == close && open != '[') { j += 2; continue; }
                    return j + 1;
                }
                j++;
            }
            return s.Length;
        }

        private static int MatchingParen(string s, int open)
        {
            var depth = 0;
            for (var j = open; j < s.Length; j++)
            {
                var c = s[j];
                if (c == '\'' || c == '"' || c == '[') { j = SkipQuoted(s, j) - 1; continue; }
                if (c == '(') depth++;
                else if (c == ')' && --depth == 0) return j;
            }
            throw new NotSupportedException($"Unbalanced parentheses: {Shorten(s)}");
        }

        /// <summary>The index of the last top-level " AS " in a CAST body, or -1.</summary>
        private static int LastTopLevelAs(string inner)
        {
            var depth = 0;
            var found = -1;
            for (var j = 0; j < inner.Length; j++)
            {
                var c = inner[j];
                if (c == '\'' || c == '"' || c == '[') { j = SkipQuoted(inner, j) - 1; continue; }
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0 && j + 2 <= inner.Length && j > 0 && char.IsWhiteSpace(inner[j - 1]) &&
                         string.Compare(inner, j, "AS", 0, 2, StringComparison.OrdinalIgnoreCase) == 0 &&
                         (j + 2 == inner.Length || char.IsWhiteSpace(inner[j + 2])))
                    found = j;
            }
            return found;
        }

        private static string Shorten(string sql)
        {
            var oneLine = string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return oneLine.Length <= 160 ? oneLine : oneLine[..160] + "…";
        }

        /// <summary>An identifier quoted for T-SQL.</summary>
        public static string QuoteIdentifier(string name) =>
            "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

        /// <summary>The SQLite text form of a value SQL Server would otherwise convert differently (dates).</summary>
        internal static object NormalizeParameterValue(object? value) => value switch
        {
            null => DBNull.Value,
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
            Guid g => g.ToString(),
            _ => value,
        };
    }
}
