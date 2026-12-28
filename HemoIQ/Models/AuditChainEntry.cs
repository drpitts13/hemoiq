namespace HemoIQ.Models
{
    /// <summary>One audit row with its hash-chain columns, as stored (see <see cref="Services.AuditChain"/>).</summary>
    public sealed class AuditChainEntry
    {
        public long Id { get; init; }
        public string OccurredAtUtc { get; init; } = "";
        public string Operator { get; init; } = "";
        public string Action { get; init; } = "";
        public string? EntityType { get; init; }
        public string? EntityId { get; init; }
        public string? Reason { get; init; }
        public string? BeforeJson { get; init; }
        public string? AfterJson { get; init; }
        /// <summary>The previous row's <see cref="RowHash"/> when this row was written; "" for the first row.</summary>
        public string? PrevHash { get; init; }
        /// <summary>SHA-256 (hex) over this row's canonical form and <see cref="PrevHash"/>.</summary>
        public string? RowHash { get; init; }
        /// <summary>HMAC-SHA256 (hex) of <see cref="RowHash"/> under the audit key of its period (#23); null before keyed hashing or when the key was not available.</summary>
        public string? RowHmac { get; init; }
    }
}
