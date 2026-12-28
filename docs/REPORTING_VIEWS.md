# Reporting views (Power BI, Excel)

HemoIQ creates five read-only SQL views (schema migration 15) for laboratory managers who build their
own dashboards. They exist with the same names and columns on a shared SQL Server database and in a
local SQLite file. They are **read-only summaries**: no patient name, date of birth or MRN, no
password hashes or audit keys, and no before/after contents of audit entries. Results in them are
laboratory evidence, not a diagnosis.

| View | One row per | Columns |
|---|---|---|
| `v_identifications` | confirmed identification (specimen with `final_antibodies`) | `accession_number`, `specimen_type`, `created_date`, `collected_at`, `received_at`, `identified_date` (yyyy-MM-dd), `identified_at`, `identified_by` (initials), `final_antibodies`, `reviewed_at`, `reviewed_by`, `is_reviewed`, `is_cancelled`, `is_active` |
| `v_turnaround` | specimen with an identification time | `accession_number`, `specimen_type`, `started_at` (received, else created), `identified_at`, `reviewed_at`, `hours_to_identification`, `hours_to_review` |
| `v_identified_antibodies` | antibody named in a confirmed identification (cancelled investigations left out) | `accession_number`, `identified_date`, `identified_month` (yyyy-MM), `antibody` |
| `v_antibody_prevalence` | month and antibody | `identified_month`, `antibody`, `specimens` (distinct specimens) |
| `v_audit_summary` | day, action, operator and entity type in the audit log | `audit_date` (UTC, yyyy-MM-dd), `action`, `operator`, `entity_type`, `entries` |

Notes:

- Times are stored as text in the laboratory's local time (`yyyy-MM-dd HH:mm`), except the audit
  log's (UTC). `hours_to_identification` is empty when a time is missing.
- `final_antibodies` is split on `;` and `,` for `v_identified_antibodies`; antibody names keep
  their case (`anti-K` and `anti-k` are different antibodies).
- The views are recreated by HemoIQ's migrations; do not edit them, and do not build on the
  underlying tables, whose layout can change between versions. Add your own views in a separate
  schema if you need more.
- On SQL Server, `v_identified_antibodies` uses `STRING_SPLIT`, which needs database compatibility
  level 130 (SQL Server 2016) or later.

## Access

**SQL Server.** Give the reporting account read access to the views only, not the tables:

```sql
CREATE USER [LAB\HemoIQ Reporting] FOR LOGIN [LAB\HemoIQ Reporting];
GRANT SELECT ON dbo.v_identifications TO [LAB\HemoIQ Reporting];
GRANT SELECT ON dbo.v_turnaround TO [LAB\HemoIQ Reporting];
GRANT SELECT ON dbo.v_identified_antibodies TO [LAB\HemoIQ Reporting];
GRANT SELECT ON dbo.v_antibody_prevalence TO [LAB\HemoIQ Reporting];
GRANT SELECT ON dbo.v_audit_summary TO [LAB\HemoIQ Reporting];
```

Ownership chaining lets the views read their tables without granting the tables themselves.

**SQLite.** Read a *copy* of the database (for example the newest verified backup from the backup
folder), never the live file while HemoIQ is running.

## Power BI

1. **Get data > SQL Server database**. Server: the HemoIQ server (for example `LABSQL01\HEMOIQ`);
   database: `HemoIQ`; Data connectivity mode: **Import** (scheduled refresh) or **DirectQuery**.
2. Windows authentication with the reporting account.
3. In the navigator tick the `v_` views only. A useful starting model: `v_antibody_prevalence` as a
   matrix by month, `v_turnaround` averaged by `identified_date`, and `v_audit_summary` filtered to
   `confirm_final_call`, `clear_final_call` and `supervisor_review`.

For a SQLite copy, use **Get data > ODBC** with a SQLite ODBC driver installed by IT.

## Excel

**Data > Get Data > From Database > From SQL Server Database**, enter the server and database, open
**Advanced options** only if you want a query such as
`SELECT * FROM v_turnaround WHERE identified_date >= '2026-01-01'`, then pick a view in the
navigator and **Load**. **Data > Refresh All** reads the current figures.
