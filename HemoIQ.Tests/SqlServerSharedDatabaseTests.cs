using HemoIQ.Data;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Behaviour that exists only on a shared SQL Server database. Skipped unless HEMOIQ_TEST_SQLSERVER
/// is set; the rest of the suite also runs against SQL Server then.
/// </summary>
[Collection("PersistentDatabase")]
public class SqlServerSharedDatabaseTests
{
    [SqlServerFact]
    public void TextComparison_IsCaseSensitive_LikeSqlite()
    {
        // SQL Server's usual default collation would treat these as one record.
        using var iso = new IsolatedDatabase();
        Assert.True(iso.Db.IsSqlServer);
        iso.Db.AddSpecimen("ab-100", "serum", null);
        iso.Db.AddSpecimen("AB-100", "plasma", null);
        Assert.Equal("serum", iso.Db.GetSpecimen("ab-100")!.Type);
        Assert.Equal("plasma", iso.Db.GetSpecimen("AB-100")!.Type);
    }

    [SqlServerFact]
    public void AntitheticalAntigens_StayDistinct_OnRulesAndFinalCall()
    {
        using var iso = new IsolatedDatabase();
        var rulesBefore = iso.Db.GetAllRules().Count;
        iso.Db.AddRule("K rule", null, "anti-K", null, false, 2);
        iso.Db.AddRule("k rule", null, "anti-k", null, false, 3);
        var rules = iso.Db.GetAllRules();
        Assert.Equal(rulesBefore + 2, rules.Count);
        Assert.Equal(2, rules.Single(r => r.Antibody == "anti-K").MinRuleoutCount);
        Assert.Equal(3, rules.Single(r => r.Antibody == "anti-k").MinRuleoutCount);
    }

    [SqlServerFact]
    public void LabPreferences_AreShared_AndAConcurrentSaveIsRefused()
    {
        using var iso = new IsolatedDatabase();
        using var bench2 = iso.OpenAnotherWorkstation();
        var original = AppSettings.Current;
        try
        {
            // Workstation 1 connects first and stores its lab-wide values.
            AppSettings.Current = LabSettings.CreateDefault();
            AppSettings.Current.DefaultMinRuleoutCount = 2;
            AppSettings.Current.WorklistShowStale = false;
            SettingsService.UseSharedDatabase(iso.Db);
            Assert.Equal(1, iso.Db.GetSharedSettings()!.Version);

            // Workstation 2 adopts the lab-wide values but keeps its own display choice.
            AppSettings.Current = LabSettings.CreateDefault();
            AppSettings.Current.DefaultMinRuleoutCount = 1;
            AppSettings.Current.WorklistShowStale = true;
            SettingsService.UseSharedDatabase(bench2);
            Assert.Equal(2, AppSettings.Current.DefaultMinRuleoutCount);
            Assert.True(AppSettings.Current.WorklistShowStale);

            // Changing only a display choice does not touch the lab-wide record.
            AppSettings.Current.WorklistShowStale = false;
            SettingsService.Save(Path.Combine(TestDataRoot.Path, "bench2.json"));
            Assert.Equal(1, bench2.GetSharedSettings()!.Version);

            // Someone else changes a lab-wide value; this workstation's own change is then refused, not merged.
            Assert.True(iso.Db.TrySaveSharedSettings(1,
                SettingsService.LabWideJson(new LabSettings { DefaultMinRuleoutCount = 3 })));
            AppSettings.Current.DefaultMinRuleoutCount = 1;
            var ex = Assert.Throws<InvalidOperationException>(() =>
                SettingsService.Save(Path.Combine(TestDataRoot.Path, "bench2.json")));
            Assert.Contains("were changed by", ex.Message);
            Assert.Equal(3, AppSettings.Current.DefaultMinRuleoutCount);
        }
        finally
        {
            SettingsService.UseSharedDatabase(null);
            AppSettings.Current = original;
        }
    }

    [SqlServerFact]
    public void RefreshShared_AdoptsAnotherWorkstationsChange_BeforeAnalysis()
    {
        using var iso = new IsolatedDatabase();
        var original = AppSettings.Current;
        try
        {
            AppSettings.Current = LabSettings.CreateDefault();
            SettingsService.UseSharedDatabase(iso.Db);
            var version = iso.Db.GetSharedSettings()!.Version;
            var changed = LabSettings.CreateDefault();
            changed.AcsRuleoutCount = AppSettings.Current.AcsRuleoutCount == 2 ? 3 : 2;
            Assert.True(iso.Db.TrySaveSharedSettings(version, SettingsService.LabWideJson(changed)));

            iso.Db.AddSpecimen("PREF-1", "serum", null);
            iso.Analyzer.AnalyzeSpecimen("PREF-1", updateDb: false);
            Assert.Equal(changed.AcsRuleoutCount, AppSettings.Current.AcsRuleoutCount);
        }
        finally
        {
            SettingsService.UseSharedDatabase(null);
            AppSettings.Current = original;
        }
    }

    [SqlServerFact]
    public void ImportSourceFile_IsKeptInTheDatabase_AndVerifiedOnAnotherWorkstation()
    {
        using var iso = new IsolatedDatabase();
        var bytes = System.Text.Encoding.UTF8.GetBytes("Cell,D,C\n1,+,+\n");
        var sha = PanelImportReviewer.Hash(bytes);
        var reference = ImportArtifactStore.For(iso.Db).Save(bytes, "Lab", "LOT-9", "csv", sha);
        Assert.StartsWith(ImportArtifactReference.Prefix, reference);
        var panelId = iso.Db.AddPanel("Imported", "LOT-9", "Lab", 1, null, false,
            sourceSha256: sha, sourceArtifactPath: reference);

        using var bench2 = iso.OpenAnotherWorkstation();
        var inspection = ImportArtifactInspector.Inspect(bench2.GetPanel(panelId)!, bench2);
        Assert.Equal(ArtifactIntegrity.Present, inspection.Status);
        Assert.True(inspection.CanOpen);
        Assert.Equal(sha, inspection.ActualSha256);
    }

    [SqlServerFact]
    public void FileMaintenance_IsRefused_OnTheSharedDatabase()
    {
        using var iso = new IsolatedDatabase();
        var ex = Assert.Throws<NotSupportedException>(() => iso.Db.PurgeSpecimensCreatedBefore("2000-01-01"));
        Assert.Equal(DatabaseService.SharedDatabaseMaintenanceMessage, ex.Message);
        Assert.Throws<NotSupportedException>(() => iso.Db.InspectArchive(@"C:\nowhere.db"));
        Assert.Equal(0, iso.Db.GetFileSizeBytes());
    }

    [SqlServerFact]
    public void Database_RefusesInvalidValues_EvenOutsideHemoIQ()
    {
        // The SQL Server counterparts of the SQLite CHECK tests (PatientSexTests, SpecimenOriginTests):
        // a value written by another tool is refused by the database itself.
        using var iso = new IsolatedDatabase();
        using var conn = new Microsoft.Data.SqlClient.SqlConnection(iso.Target.ConnectionString);
        conn.Open();
        void Exec(string sql)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        Assert.Contains("CHECK", Assert.Throws<Microsoft.Data.SqlClient.SqlException>(() =>
            Exec("INSERT INTO patients (mrn, sex) VALUES ('MRN-X', 'x')")).Message);
        Assert.Contains("CHECK", Assert.Throws<Microsoft.Data.SqlClient.SqlException>(() =>
            Exec("INSERT INTO specimens (accession_number, created_date, transfusion_status) VALUES ('S-X', '2026-01-01', 'maybe')")).Message);
        Assert.Throws<Microsoft.Data.SqlClient.SqlException>(() =>
            Exec($"INSERT INTO specimens (accession_number, created_date, ordering_location) VALUES ('S-Y', '2026-01-01', '{new string('w', 129)}')"));
    }

    [SqlServerFact]
    public void NewerSchema_IsRefused_ByAnOlderWorkstation()
    {
        using var iso = new IsolatedDatabase();
        using (var conn = new Microsoft.Data.SqlClient.SqlConnection(iso.Target.ConnectionString))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"UPDATE schema_info SET version = {SqlServerSchema.CurrentVersion + 1}";
            cmd.ExecuteNonQuery();
        }
        var ex = Assert.Throws<InvalidOperationException>(() => iso.OpenAnotherWorkstation());
        Assert.Contains("newer than this workstation", ex.Message);
    }
}
