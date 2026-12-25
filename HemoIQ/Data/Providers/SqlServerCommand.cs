using System;
using System.Collections;
using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;

namespace HemoIQ.Data.Providers
{
    /// <summary>
    /// A command on a SQL Server connection that accepts the SQL <see cref="DatabaseService"/> writes:
    /// the text is translated by <see cref="SqlServerSql.Translate"/> and parameters named <c>$x</c> are
    /// sent as <c>@x</c> when the command runs. Values come back as SQLite would return them (whole
    /// numbers as <see cref="long"/>, see <see cref="SqliteCompatibleDataReader"/>), so the reading code
    /// is the same for both providers.
    /// </summary>
    public class SqlServerCommand : DbCommand
    {
        private readonly SqlCommand _inner;
        private DbConnection? _connection;

        public SqlServerCommand(SqlConnection connection)
        {
            _connection = connection;
            _inner = connection.CreateCommand();
        }

        /// <summary>The command text as written (SQLite dialect); translated when it runs.</summary>
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText { get; set; } = string.Empty;

        public override int CommandTimeout
        {
            get => _inner.CommandTimeout;
            set => _inner.CommandTimeout = value;
        }

        public override CommandType CommandType
        {
            get => _inner.CommandType;
            set => _inner.CommandType = value;
        }

        public override bool DesignTimeVisible { get; set; }

        public override UpdateRowSource UpdatedRowSource
        {
            get => _inner.UpdatedRowSource;
            set => _inner.UpdatedRowSource = value;
        }

        protected override DbConnection? DbConnection
        {
            get => _connection;
            set => _connection = value;
        }

        protected override DbParameterCollection DbParameterCollection => _inner.Parameters;

        protected override DbTransaction? DbTransaction
        {
            get => _inner.Transaction;
            set => _inner.Transaction = (SqlTransaction?)value;
        }

        public override void Cancel() => _inner.Cancel();

        public override void Prepare() { }

        protected override DbParameter CreateDbParameter() => _inner.CreateParameter();

        /// <summary>Translates the text and renames and normalizes the parameters before each run.</summary>
        private void PrepareInner()
        {
            _inner.CommandText = SqlServerSql.Translate(CommandText ?? string.Empty);
            foreach (SqlParameter p in _inner.Parameters)
            {
                if (p.ParameterName.StartsWith('$')) p.ParameterName = "@" + p.ParameterName[1..];
                var normalized = SqlServerSql.NormalizeParameterValue(p.Value);
                if (!ReferenceEquals(normalized, p.Value)) p.Value = normalized;
            }
        }

        public override int ExecuteNonQuery()
        {
            PrepareInner();
            return _inner.ExecuteNonQuery();
        }

        public override object? ExecuteScalar()
        {
            PrepareInner();
            var value = _inner.ExecuteScalar();
            return value == null ? null : SqliteCompatibleDataReader.Normalize(value);
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            PrepareInner();
            return new SqliteCompatibleDataReader(_inner.ExecuteReader(behavior));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// A SQL Server reader that returns values the way Microsoft.Data.Sqlite does: whole numbers as
    /// <see cref="long"/>, real numbers as <see cref="double"/>, and lenient typed getters (GetString of a
    /// number, GetInt32 of a BIGINT, GetBoolean of an INT). SqlClient's own getters are strict about the
    /// column type, which the SQLite-era reading code is not.
    /// </summary>
    public sealed class SqliteCompatibleDataReader : DbDataReader
    {
        private readonly SqlDataReader _inner;

        public SqliteCompatibleDataReader(SqlDataReader inner) => _inner = inner;

        /// <summary>The SQLite-style value: long, double, string, byte[] or DBNull.</summary>
        public static object Normalize(object value) => value switch
        {
            DBNull => value,
            string => value,
            long => value,
            int i => (long)i,
            short s => (long)s,
            byte b => (long)b,
            bool f => f ? 1L : 0L,
            double => value,
            float f => (double)f,
            decimal m => m == decimal.Truncate(m) && m >= long.MinValue && m <= long.MaxValue ? (long)m : (double)m,
            byte[] => value,
            DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
            Guid g => g.ToString(),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };

        private object Value(int ordinal) => Normalize(_inner.GetValue(ordinal));

        public override object this[int ordinal] => GetValue(ordinal);
        public override object this[string name] => GetValue(GetOrdinal(name));
        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;

        public override bool GetBoolean(int ordinal) => Value(ordinal) switch
        {
            long l => l != 0,
            double d => d != 0,
            string s => s == "1" || bool.TryParse(s, out var b) && b,
            var v => Convert.ToBoolean(v, CultureInfo.InvariantCulture),
        };

        public override byte GetByte(int ordinal) => Convert.ToByte(Value(ordinal), CultureInfo.InvariantCulture);

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
            _inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

        public override char GetChar(int ordinal) => GetString(ordinal)[0];

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
            _inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

        public override string GetDataTypeName(int ordinal) => _inner.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(int ordinal) => Value(ordinal) switch
        {
            string s => DateTime.Parse(s, CultureInfo.InvariantCulture),
            var v => Convert.ToDateTime(v, CultureInfo.InvariantCulture),
        };

        public override decimal GetDecimal(int ordinal) => Convert.ToDecimal(Value(ordinal), CultureInfo.InvariantCulture);
        public override double GetDouble(int ordinal) => Convert.ToDouble(Value(ordinal), CultureInfo.InvariantCulture);
        public override float GetFloat(int ordinal) => Convert.ToSingle(Value(ordinal), CultureInfo.InvariantCulture);
        public override Guid GetGuid(int ordinal) => Guid.Parse(GetString(ordinal));
        public override short GetInt16(int ordinal) => Convert.ToInt16(Value(ordinal), CultureInfo.InvariantCulture);
        public override int GetInt32(int ordinal) => Convert.ToInt32(Value(ordinal), CultureInfo.InvariantCulture);
        public override long GetInt64(int ordinal) => Convert.ToInt64(Value(ordinal), CultureInfo.InvariantCulture);

        public override Type GetFieldType(int ordinal)
        {
            var t = _inner.GetFieldType(ordinal);
            if (t == typeof(int) || t == typeof(short) || t == typeof(byte) || t == typeof(bool) || t == typeof(long)) return typeof(long);
            if (t == typeof(float) || t == typeof(double)) return typeof(double);
            if (t == typeof(decimal)) return typeof(double);
            if (t == typeof(byte[])) return t;
            return typeof(string);
        }

        public override string GetName(int ordinal) => _inner.GetName(ordinal);
        public override int GetOrdinal(string name) => _inner.GetOrdinal(name);

        public override string GetString(int ordinal) => Value(ordinal) switch
        {
            string s => s,
            DBNull => throw new InvalidCastException($"Column {GetName(ordinal)} is NULL."),
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            var v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty,
        };

        public override object GetValue(int ordinal) => Value(ordinal);

        public override int GetValues(object[] values)
        {
            var n = Math.Min(values.Length, FieldCount);
            for (var i = 0; i < n; i++) values[i] = GetValue(i);
            return n;
        }

        public override bool IsDBNull(int ordinal) => _inner.IsDBNull(ordinal);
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

    /// <summary><c>AddWithValue</c> for any ADO.NET command, as Microsoft.Data.Sqlite and SqlClient both offer it.</summary>
    public static class DbParameterCollectionExtensions
    {
        public static DbParameter AddWithValue(this DbParameterCollection parameters, string name, object? value)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            DbParameter p = parameters switch
            {
                Microsoft.Data.Sqlite.SqliteParameterCollection => new Microsoft.Data.Sqlite.SqliteParameter(),
                SqlParameterCollection => new SqlParameter(),
                _ => throw new NotSupportedException($"Unknown parameter collection {parameters.GetType().Name}."),
            };
            p.ParameterName = name;
            p.Value = value ?? DBNull.Value;
            parameters.Add(p);
            return p;
        }
    }
}
