using System.Text.RegularExpressions;
using HemoIQ.Data;
using HemoIQ.Data.Repositories;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// DatabaseService is split by area into partial-class files, and each area has a narrow
/// interface. These tests keep each interface in step with the public methods of its files.
/// </summary>
public class RepositoryInterfaceTests
{
    private static readonly (Type Interface, string[] Files)[] Areas =
    {
        (typeof(ISpecimenRepository), new[] { "DatabaseService.Specimens.cs" }),
        (typeof(IPatientRepository), new[] { "DatabaseService.Patients.cs" }),
        (typeof(IPanelRepository), new[] { "DatabaseService.Panels.cs", "DatabaseService.Search.cs", "DatabaseService.SelectedCells.cs" }),
        (typeof(IReactionRepository), new[] { "DatabaseService.Reactions.cs" }),
        (typeof(IAnalysisRepository), new[] { "DatabaseService.Analysis.cs" }),
        (typeof(IRuleRepository), new[] { "DatabaseService.Rules.cs" }),
        (typeof(IAuditLog), new[] { "DatabaseService.Audit.cs" }),
        (typeof(IUserRepository), new[] { "DatabaseService.Users.cs" }),
        (typeof(IDatabaseMaintenance), new[] { "DatabaseService.Maintenance.cs" }),
        (typeof(ITiterRepository), new[] { "DatabaseService.Titers.cs" }),
        (typeof(IPrenatalRepository), new[] { "DatabaseService.Prenatal.cs" }),
        (typeof(ICompetencyRepository), new[] { "DatabaseService.Competency.cs" }),
        (typeof(IClinicalWorkupRepository), new[] { "DatabaseService.ClinicalWorkup.cs" }),
        (typeof(IAuditKeyRepository), new[] { "DatabaseService.AuditKeys.cs" }),
        (typeof(IChangeFeed), new[] { "DatabaseService.Changes.cs" }),
        (typeof(IAccountRepository), new[] { "DatabaseService.Accounts.cs" }),
        (typeof(ISignatureRepository), new[] { "DatabaseService.Signatures.cs" }),
        (typeof(IProficiencyRepository), new[] { "DatabaseService.Proficiency.cs" }),
        (typeof(IIdentificationRuleOverrideRepository), new[] { "DatabaseService.RuleOverrides.cs" }),
    };

    [Fact]
    public void DatabaseService_ImplementsEveryAreaInterface()
    {
        foreach (var (iface, _) in Areas)
            Assert.True(iface.IsAssignableFrom(typeof(DatabaseService)), $"DatabaseService does not implement {iface.Name}");
    }

    [Fact]
    public void EachAreaInterface_ListsEveryPublicInstanceMethodOfItsFiles()
    {
        var dir = DatabaseServiceSource.DataDirectory();
        var declaration = new Regex(@"^        public (?!static |const |sealed |partial |class )[^\n=;{]*?(\w+)\s*(?:<[^>]*>)?\s*\(", RegexOptions.Multiline);
        var missing = new List<string>();
        foreach (var (iface, files) in Areas)
        {
            var names = iface.GetMethods().Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var file in files)
            {
                var src = File.ReadAllText(Path.Combine(dir, file)).Replace("\r\n", "\n");
                foreach (Match m in declaration.Matches(src))
                    if (!names.Contains(m.Groups[1].Value))
                        missing.Add($"{file}: {m.Groups[1].Value} is not on {iface.Name}");
            }
        }
        Assert.True(missing.Count == 0, "Add the method to the area's interface in HemoIQ/Data/Repositories: " + string.Join("; ", missing));
    }

    /// <summary>A class that needs only one area can be given a stand-in for it.</summary>
    [Fact]
    public void AmendmentHistory_NeedsOnlyTheAuditLog()
    {
        var log = new FakeAuditLog();
        log.Events.Add(new AuditEvent { Id = 7, Action = "clear_final_call", EntityType = "specimen", EntityId = "S-1", OccurredAtUtc = "2026-01-01T00:00:00Z", Operator = "tech", Reason = "wrong panel" });
        var entry = Assert.Single(AmendmentHistory.For(log, "S-1"));
        Assert.Equal("wrong panel", entry.Reason);
    }

    private sealed class FakeAuditLog : IAuditLog
    {
        public List<AuditEvent> Events { get; } = new();
        public int CountAuditEvents(string action, string entityId) => Events.Count(e => e.Action == action && e.EntityId == entityId);
        public void AppendAudit(string action, string? entityType, string? entityId, string? reason, string? beforeJson = null, string? afterJson = null) =>
            Events.Add(new AuditEvent { Id = Events.Count + 1, Action = action, EntityType = entityType, EntityId = entityId, Reason = reason, BeforeJson = beforeJson, AfterJson = afterJson });
        public List<AuditEvent> GetAnalysisConfigurationEvents() => new();
        public List<AuditEvent> GetAuditEventsForEntity(string entityType, string entityId) =>
            Events.Where(e => e.EntityType == entityType && e.EntityId == entityId).ToList();
        public List<AuditEvent> GetAuditEventsByAction(params string[] actions) => Events.Where(e => actions.Contains(e.Action)).ToList();
        public List<AuditEvent> GetAuditEvents(int limit = 500) => Events.Take(limit).ToList();
        public List<AuditChainEntry> GetAuditChain() => new();
        public long GetAuditSequence() => Events.Count;
        public List<string> GetRecentSpecimensForOperator(string login, int limit = 10) =>
            Events.Where(e => e.Operator == login && e.EntityType == "specimen" && e.EntityId != null).Reverse().Select(e => e.EntityId!).Distinct().Take(limit).ToList();
    }
}
