using HemoIQ.Data;

namespace HemoIQ.Tests.Infrastructure;

/// <summary>
/// Reads an import's stored source file wherever this provider keeps it: a file on the workstation
/// (SQLite) or a row in the shared database (SQL Server, a <c>hemoiq-db:</c> reference).
/// </summary>
public static class StoredArtifact
{
    public static byte[]? Read(DatabaseService db, string? reference)
    {
        if (ImportArtifactReference.TryParse(reference, out var sha, out _))
            return db.GetImportArtifact(sha);
        return reference != null && File.Exists(reference) ? File.ReadAllBytes(reference) : null;
    }
}
