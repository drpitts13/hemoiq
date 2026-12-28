using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;

namespace HemoIQ.Data
{
    /// <summary>
    /// A reader that remembers each column's ordinal (#48). The row readers (<c>ReadSpecimen</c> and others) look
    /// every column up by name on every row, and the SQLite reader's <c>GetOrdinal</c> scans the column names each
    /// time; on a 50,000-specimen list that scan was most of the Worklist's and the Search's time. Wrapping the
    /// reader makes the lookup a dictionary hit without changing the row readers. Behaviour is otherwise the
    /// inner reader's (an unknown column still throws <see cref="IndexOutOfRangeException"/>).
    /// </summary>
    internal sealed class OrdinalCachingReader : DbDataReader
    {
        private readonly DbDataReader _inner;
        private readonly Dictionary<string, int> _ordinals = new(StringComparer.OrdinalIgnoreCase);

        public OrdinalCachingReader(DbDataReader inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            Remember();
        }

        private void Remember()
        {
            _ordinals.Clear();
            for (var i = 0; i < _inner.FieldCount; i++)
                _ordinals.TryAdd(_inner.GetName(i), i);
        }

        /// <summary>The column's ordinal, or -1 when the result has no such column (no exception).</summary>
        public int TryGetOrdinal(string name) => _ordinals.TryGetValue(name, out var i) ? i : -1;

        public override int GetOrdinal(string name) =>
            _ordinals.TryGetValue(name, out var i) ? i : _inner.GetOrdinal(name);

        public override object this[int ordinal] => _inner[ordinal];
        public override object this[string name] => _inner[GetOrdinal(name)];
        public override int Depth => _inner.Depth;
        public override int FieldCount => _inner.FieldCount;
        public override bool HasRows => _inner.HasRows;
        public override bool IsClosed => _inner.IsClosed;
        public override int RecordsAffected => _inner.RecordsAffected;
        public override bool GetBoolean(int ordinal) => _inner.GetBoolean(ordinal);
        public override byte GetByte(int ordinal) => _inner.GetByte(ordinal);
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
            _inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
        public override char GetChar(int ordinal) => _inner.GetChar(ordinal);
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
            _inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
        public override string GetDataTypeName(int ordinal) => _inner.GetDataTypeName(ordinal);
        public override DateTime GetDateTime(int ordinal) => _inner.GetDateTime(ordinal);
        public override decimal GetDecimal(int ordinal) => _inner.GetDecimal(ordinal);
        public override double GetDouble(int ordinal) => _inner.GetDouble(ordinal);
        public override IEnumerator GetEnumerator() => _inner.GetEnumerator();
        public override Type GetFieldType(int ordinal) => _inner.GetFieldType(ordinal);
        public override float GetFloat(int ordinal) => _inner.GetFloat(ordinal);
        public override Guid GetGuid(int ordinal) => _inner.GetGuid(ordinal);
        public override short GetInt16(int ordinal) => _inner.GetInt16(ordinal);
        public override int GetInt32(int ordinal) => _inner.GetInt32(ordinal);
        public override long GetInt64(int ordinal) => _inner.GetInt64(ordinal);
        public override string GetName(int ordinal) => _inner.GetName(ordinal);
        public override string GetString(int ordinal) => _inner.GetString(ordinal);
        public override object GetValue(int ordinal) => _inner.GetValue(ordinal);
        public override int GetValues(object[] values) => _inner.GetValues(values);
        public override bool IsDBNull(int ordinal) => _inner.IsDBNull(ordinal);
        public override bool NextResult()
        {
            var more = _inner.NextResult();
            Remember();
            return more;
        }
        public override bool Read() => _inner.Read();
        public override void Close() => _inner.Close();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
