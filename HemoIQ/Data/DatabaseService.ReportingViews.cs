using System.Collections.Generic;

namespace HemoIQ.Data
{
    /// <summary>
    /// Read-only reporting views (#34) for Power BI, Excel or any SQL client: identifications,
    /// turnaround, antibody prevalence and an audit summary. They hold no secrets: no patient name, date
    /// of birth or MRN, no password hashes or audit keys, no audit before/after JSON. Documented in
    /// docs/REPORTING_VIEWS.md. Created by migration 14 on both backends with the same names and columns.
    /// </summary>
    public partial class DatabaseService
    {
        internal const string ReportingViewsMigrationDescription =
            "Reporting views for Power BI and Excel: v_identifications, v_turnaround, v_identified_antibodies, v_antibody_prevalence, v_audit_summary";

        /// <summary>The reporting views, in creation order (v_antibody_prevalence reads v_identified_antibodies).</summary>
        public static IReadOnlyList<string> ReportingViews { get; } = new[]
        {
            "v_identifications", "v_turnaround", "v_identified_antibodies", "v_antibody_prevalence", "v_audit_summary",
        };

        /// <summary>SQLite migration 14.</summary>
        private void MigrateReportingViews()
        {
            foreach (var view in ReportingViews) ExecNonQuery($"DROP VIEW IF EXISTS {view}");
            ExecNonQuery(@"
                CREATE VIEW v_identifications AS
                SELECT accession_number, type AS specimen_type, created_date, collected_at, received_at,
                       substr(COALESCE(identified_at, ''), 1, 10) AS identified_date,
                       identified_at, identified_by, final_antibodies,
                       reviewed_at, reviewed_by,
                       CASE WHEN reviewed_at IS NOT NULL THEN 1 ELSE 0 END AS is_reviewed,
                       CASE WHEN cancelled_at IS NOT NULL THEN 1 ELSE 0 END AS is_cancelled,
                       is_active
                FROM specimens
                WHERE final_antibodies IS NOT NULL");
            ExecNonQuery(@"
                CREATE VIEW v_turnaround AS
                SELECT accession_number, type AS specimen_type,
                       COALESCE(received_at, created_date) AS started_at,
                       identified_at, reviewed_at,
                       CAST(ROUND((julianday(identified_at) - julianday(COALESCE(received_at, created_date))) * 24.0, 2) AS REAL) AS hours_to_identification,
                       CAST(ROUND((julianday(reviewed_at) - julianday(identified_at)) * 24.0, 2) AS REAL) AS hours_to_review
                FROM specimens
                WHERE identified_at IS NOT NULL");
            // final_antibodies is a '; ' or ',' separated list ("anti-E; anti-K"): one row per antibody.
            ExecNonQuery(@"
                CREATE VIEW v_identified_antibodies AS
                WITH RECURSIVE split(accession_number, identified_at, rest, antibody) AS (
                    SELECT accession_number, identified_at, replace(final_antibodies, ',', ';') || ';', NULL
                    FROM specimens
                    WHERE final_antibodies IS NOT NULL AND cancelled_at IS NULL
                    UNION ALL
                    SELECT accession_number, identified_at,
                           substr(rest, instr(rest, ';') + 1),
                           trim(substr(rest, 1, instr(rest, ';') - 1))
                    FROM split WHERE rest <> ''
                )
                SELECT accession_number, substr(identified_at, 1, 10) AS identified_date,
                       substr(identified_at, 1, 7) AS identified_month, antibody
                FROM split
                WHERE antibody IS NOT NULL AND antibody <> ''");
            ExecNonQuery(@"
                CREATE VIEW v_antibody_prevalence AS
                SELECT identified_month, antibody, COUNT(DISTINCT accession_number) AS specimens
                FROM v_identified_antibodies
                GROUP BY identified_month, antibody");
            ExecNonQuery(@"
                CREATE VIEW v_audit_summary AS
                SELECT substr(occurred_at_utc, 1, 10) AS audit_date, action, operator, entity_type, COUNT(*) AS entries
                FROM audit_events
                GROUP BY substr(occurred_at_utc, 1, 10), action, operator, entity_type");
        }

        /// <summary>SQL Server migration 14.</summary>
        private void SqlServerReportingViews()
        {
            foreach (var view in ReportingViews)
                ExecNonQuery($"IF OBJECT_ID(N'dbo.{view}', N'V') IS NOT NULL DROP VIEW dbo.{view}");
            ExecNonQuery(@"
                CREATE VIEW v_identifications AS
                SELECT accession_number, type AS specimen_type, created_date, collected_at, received_at,
                       LEFT(COALESCE(identified_at, ''), 10) AS identified_date,
                       identified_at, identified_by, final_antibodies,
                       reviewed_at, reviewed_by,
                       CASE WHEN reviewed_at IS NOT NULL THEN 1 ELSE 0 END AS is_reviewed,
                       CASE WHEN cancelled_at IS NOT NULL THEN 1 ELSE 0 END AS is_cancelled,
                       is_active
                FROM specimens
                WHERE final_antibodies IS NOT NULL");
            ExecNonQuery(@"
                CREATE VIEW v_turnaround AS
                SELECT accession_number, type AS specimen_type,
                       COALESCE(received_at, created_date) AS started_at,
                       identified_at, reviewed_at,
                       CAST(ROUND(DATEDIFF(MINUTE, TRY_CONVERT(datetime2, COALESCE(received_at, created_date)),
                                  TRY_CONVERT(datetime2, identified_at)) / 60.0, 2) AS FLOAT) AS hours_to_identification,
                       CAST(ROUND(DATEDIFF(MINUTE, TRY_CONVERT(datetime2, identified_at),
                                  TRY_CONVERT(datetime2, reviewed_at)) / 60.0, 2) AS FLOAT) AS hours_to_review
                FROM specimens
                WHERE identified_at IS NOT NULL");
            ExecNonQuery(@"
                CREATE VIEW v_identified_antibodies AS
                SELECT s.accession_number, LEFT(s.identified_at, 10) AS identified_date,
                       LEFT(s.identified_at, 7) AS identified_month, LTRIM(RTRIM(part.value)) AS antibody
                FROM specimens s
                CROSS APPLY STRING_SPLIT(REPLACE(s.final_antibodies, ',', ';'), ';') AS part
                WHERE s.final_antibodies IS NOT NULL AND s.cancelled_at IS NULL AND LTRIM(RTRIM(part.value)) <> ''");
            ExecNonQuery(@"
                CREATE VIEW v_antibody_prevalence AS
                SELECT identified_month, antibody, COUNT(DISTINCT accession_number) AS specimens
                FROM v_identified_antibodies
                GROUP BY identified_month, antibody");
            ExecNonQuery(@"
                CREATE VIEW v_audit_summary AS
                SELECT LEFT(occurred_at_utc, 10) AS audit_date, action, operator, entity_type, COUNT_BIG(*) AS entries
                FROM audit_events
                GROUP BY LEFT(occurred_at_utc, 10), action, operator, entity_type");
        }
    }
}
