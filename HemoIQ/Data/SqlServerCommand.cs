using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data
{
    /// <summary>
    /// Translates the SQL that <see cref="DatabaseService"/> writes for SQLite into T-SQL.
    /// Only mechanical, meaning-preserving rewrites belong here. Statements whose meaning differs
    /// (upserts, INSERT OR IGNORE / REPLACE) are written for each provider where they occur, and a
    /// SQLite-only statement that reaches SQL Server is refused instead of being guessed at.
    /// </summary>
    public static class SqlServerDialect
    {
        /// <summary>
        /// Exact, code-point comparison and ordering, like SQLite's default BINARY collation.
        /// Antigen names depend on it: K and k, C and c, E and e, S and s are different antigens.
        /// </summary>
        public const string CaseSensitiveCollation = "Latin1_General_100_BIN2";

        /// <summary>Stands in for SQLite's COLLATE NOCASE (logins, encounter numbers, rule names).</summary>
        public const string CaseInsensitiveCollation = "Latin1_General_100_CI_AS";

        private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);

        private static readonly Regex Parameter = new(@"\$(\w+)", RegexOptions.Compiled);
        private static readonly Regex NoCase = new(@"\bCOLLATE\s+NOCASE\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LastRowId = new(@"\blast_insert_rowid\(\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Cast = new(@"(?<!TRY_)\bCAST\(", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Length = new(@"\blength\(", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex TrailingLimit = new(@"\s+LIMIT\s+(\d+|@\w+)\s*;?\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LeadingSelect = new(@"^\s*SELECT(\s+DISTINCT)?\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex SqliteOnly = new(
            @"\bINSERT\s+OR\s+\w+|\bON\s+CONFLICT\b|\bPRAGMA\b|\bsqlite_master\b|\bVACUUM\b|\bATTACH\b|\bSAVEPOINT\b|\bdate\('now'\)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Translate(string sql) => Cache.GetOrAdd(sql, TranslateCore);

        private static string TranslateCore(string sql)
        {
            if (SqliteOnly.Match(sql) is { Success: true } bad)
                throw new NotSupportedException(
                    $"SQLite-only SQL (\"{bad.Value}\") reached SQL Server. Write this statement for each provider: {sql.Trim()}");

            var t = Parameter.Replace(sql, "@$1");
            t = NoCase.Replace(t, "COLLATE " + CaseInsensitiveCollation);
            // SQLite's CAST('AC' AS INTEGER) is 0; SQL Server's raises an error. TRY_CAST gives NULL,
            // which sorts first just as 0 does.
            t = Cast.Replace(t, "TRY_CAST(");
            // @@IDENTITY, not SCOPE_IDENTITY(): some callers read the new id in a separate command.
            // HemoIQ's schema has no triggers, so the two agree.
            t = LastRowId.Replace(t, "CAST(@@IDENTITY AS BIGINT)");
            t = Length.Replace(t, "LEN(");

            var limit = TrailingLimit.Match(t);
            if (limit.Success)
            {
                var count = limit.Groups[1].Value;
                var head = t[..limit.Index];
                if (!LeadingSelect.IsMatch(head))
                    throw new NotSupportedException($"LIMIT is translated only on a single SELECT: {sql.Trim()}");
                var top = count.StartsWith('@') ? $" TOP ({count})" : $" TOP {count}";
                t = LeadingSelect.Replace(head, m => m.Value + top, 1);
            }
            return t;
        }

        /// <summary>
        /// Gives SQL Server values the CLR types SQLite returns: whole numbers as Int64 and real
        /// numbers as Double, so code written against SQLite reads both providers the same way.
        /// </summary>
        public static object? Normalize(object? value) => value switch
        {
            int i => (long)i,
            short s => (long)s,
            byte b => (long)b,
            bool flag => flag ? 1L : 0L,
            decimal d => (double)d,
            float f => (double)f,
            _ => value,
        };
    }

    /// <summary>
    /// A SQL Server command that accepts HemoIQ's SQLite-style SQL: it translates the text when it is
    /// set and returns values with SQLite's types (see <see cref="SqlServerDialect.Normalize"/>).
    /// </summary>
    internal sealed class SqlServerCommand : DbCommand
    {
        private readonly SqlCommand _inner;

        public SqlServerCommand(SqlCommand inner) => _inner = inner;

        public override string CommandText
        {
            get => _inner.CommandText;
            set => _inner.CommandText = SqlServerDialect.Translate(value ?? string.Empty);
        }

        public override int CommandTimeout { get => _inner.CommandTimeout; set => _inner.CommandTimeout = value; }
        public override CommandType CommandType { get => _inner.CommandType; set => _inner.CommandType = value; }
        public override bool DesignTimeVisible { get => _inner.DesignTimeVisible; set => _inner.DesignTimeVisible = value; }
        public override UpdateRowSource UpdatedRowSource { get => _inner.UpdatedRowSource; set => _inner.UpdatedRowSource = value; }

        protected override DbConnection? DbConnection
        {
            get => _inner.Connection;
            set => _inner.Connection = (SqlConnection?)value;
        }

        protected override DbParameterCollection DbParameterCollection => _inner.Parameters;

        protected override DbTransaction? DbTransaction
        {
            get => _inner.Transaction;
            set => _inner.Transaction = (SqlTransaction?)value;
        }

        public override void Cancel() => _inner.Cancel();
        public override void Prepare() => _inner.Prepare();
        protected override DbParameter CreateDbParameter() => _inner.CreateParameter();

        public override int ExecuteNonQuery() => _inner.ExecuteNonQuery();

        public override object? ExecuteScalar() => SqlServerDialect.Normalize(_inner.ExecuteScalar());

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
            new SqlServerReader(_inner.ExecuteReader(behavior));

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Reads SQL Server results with SQLite's leniency: GetInt32 on a BIGINT column, GetString on a
    /// number, and so on, convert instead of throwing. SQLite stores every whole number as Int64
    /// and lets callers read it as any width, and HemoIQ's reading code relies on that.
    /// </summary>
    internal sealed class SqlServerReader : DbDataReader
    {
        private readonly SqlDataReader _inner;

        public SqlServerReader(SqlDataReader inner) => _inner = inner;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public override object GetValue(int ordinal) => SqlServerDialect.Normalize(_inner.GetValue(ordinal))!;

        public override int GetValues(object[] values)
        {
            var n = _inner.GetValues(values);
            for (var i = 0; i < n; i++) values[i] = SqlServerDialect.Normalize(values[i])!;
            return n;
        }

        public override object this[int ordinal] => GetValue(ordinal);
        public override object this[string name] => GetValue(_inner.GetOrdinal(name));

        public override string GetString(int ordinal)
        {
            var v = _inner.GetValue(ordinal);
            return v as string ?? Convert.ToString(SqlServerDialect.Normalize(v), Inv) ?? string.Empty;
        }

        public override long GetInt64(int ordinal) => Convert.ToInt64(_inner.GetValue(ordinal), Inv);
        public override int GetInt32(int ordinal) => Convert.ToInt32(_inner.GetValue(ordinal), Inv);
        public override short GetInt16(int ordinal) => Convert.ToInt16(_inner.GetValue(ordinal), Inv);
        public override byte GetByte(int ordinal) => Convert.ToByte(_inner.GetValue(ordinal), Inv);
        public override double GetDouble(int ordinal) => Convert.ToDouble(_inner.GetValue(ordinal), Inv);
        public override float GetFloat(int ordinal) => Convert.ToSingle(_inner.GetValue(ordinal), Inv);
        public override decimal GetDecimal(int ordinal) => Convert.ToDecimal(_inner.GetValue(ordinal), Inv);

        public override bool GetBoolean(int ordinal) => _inner.GetValue(ordinal) switch
        {
            bool b => b,
            string s => s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase),
            var v => Convert.ToInt64(v, Inv) != 0,
        };

        public override DateTime GetDateTime(int ordinal) => _inner.GetValue(ordinal) switch
        {
            DateTime d => d,
            var v => DateTime.Parse(Convert.ToString(v, Inv)!, Inv),
        };

        public override char GetChar(int ordinal) => GetString(ordinal)[0];
        public override Guid GetGuid(int ordinal) => _inner.GetGuid(ordinal);

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
            _inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
            _inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

        public override Type GetFieldType(int ordinal)
        {
            var t = _inner.GetFieldType(ordinal);
            if (t == typeof(int) || t == typeof(short) || t == typeof(byte) || t == typeof(bool)) return typeof(long);
            if (t == typeof(decimal) || t == typeof(float)) return typeof(double);
            return t;
        }

        public override string GetDataTypeName(int ordinal) => _inner.GetDataTypeName(ordinal);
        public override string GetName(int ordinal) => _inner.GetName(ordinal);
        public override int GetOrdinal(string name) => _inner.GetOrdinal(name);
        public override bool IsDBNull(int ordinal) => _inner.IsDBNull(ordinal);
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;
        public override int Depth => _inner.Depth;
        public override bool NextResult() => _inner.NextResult();
        public override bool Read() => _inner.Read();
        public override IEnumerator GetEnumerator() => new DbEnumerator(this, closeReader: false);
        public override void Close() => _inner.Close();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    public static class DbCommandExtensions
    {
        /// <summary>
        /// Adds a parameter under the SQLite-style name used throughout <see cref="DatabaseService"/>
        /// (<c>$name</c>); on SQL Server it is sent as <c>@name</c>. A null value is sent as SQL NULL.
        /// </summary>
        public static DbParameter AddParam(this DbCommand cmd, string name, object? value)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = cmd is SqlServerCommand && name.StartsWith('$') ? "@" + name[1..] : name;
            p.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(p);
            return p;
        }
    }
}
