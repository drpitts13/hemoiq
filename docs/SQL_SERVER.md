# HemoIQ on SQL Server: setup notes for laboratory IT

HemoIQ keeps its laboratory database in a local SQLite file by default (one workstation). To let
several workstations work on the same specimens, panels, rules and audit log, the laboratory can
keep the database on Microsoft SQL Server (#44). This page is for the database administrator (DBA)
and desktop IT. The user-facing help is the in-app topic **Shared database (SQL Server)**.

## Requirements

- SQL Server 2017 or later (any edition, including Express; Azure SQL Database and Managed
  Instance also work). HemoIQ uses only standard T-SQL: tables, indexes, foreign keys with
  `ON DELETE CASCADE`, two `AFTER UPDATE` triggers and application locks (`sp_getapplock`).
- Workstations need network access to the instance (TCP 1433 or the
  instance's port; SQL Browser UDP 1434 for named instances).
- HemoIQ uses Microsoft.Data.SqlClient 7.0 (TLS 1.2+). Encryption is on by default; the server
  needs a certificate the workstations trust, or tick *Trust the server certificate*.

## Create the database

HemoIQ does not create the database itself. Create an empty database, then turn on read
committed snapshot isolation (RCSI):

```sql
CREATE DATABASE HemoIQ;
ALTER DATABASE HemoIQ SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
ALTER DATABASE HemoIQ SET RECOVERY FULL;   -- for point-in-time restore (recommended)
```

**Why RCSI.** HemoIQ serializes all *writes* (see Concurrency below). With RCSI, a workstation that
reads (opening a specimen, the Worklist, analytics) reads the last committed version and never waits
for another workstation's save. Without it, readers wait for writers (up to 30 seconds, then an
error). HemoIQ logs a warning at start-up when RCSI is off, and **Test connection** reports it.

The collation of the database does not matter: HemoIQ declares a binary collation
(`Latin1_General_100_BIN2`) on its text columns, so comparisons are case-sensitive exactly as in
SQLite (antigen K is not antigen k), and a case-insensitive one only on user logins.

## Permissions

The first workstation that opens the empty database creates the tables (schema migrations), and
later versions of HemoIQ add numbered migrations at start-up. Two options:

1. **Simple (recommended for small labs):** one Windows group of HemoIQ users, mapped to a database
   user that is a member of `db_owner` *in the HemoIQ database only*.
2. **Least privilege:** an installer/administrator account with `db_owner` (or `db_ddladmin` plus
   data rights) opens HemoIQ once after each upgrade to apply migrations. The users' group gets:

```sql
CREATE USER [LAB\HemoIQ Users] FOR LOGIN [LAB\HemoIQ Users];
ALTER ROLE db_datareader ADD MEMBER [LAB\HemoIQ Users];
ALTER ROLE db_datawriter ADD MEMBER [LAB\HemoIQ Users];
```

   `sp_getapplock` and `sp_releaseapplock` are available to every database user by default.

   Restoring an archive (Tools > Open Archive > Restore) inserts rows with their original ids
   (`SET IDENTITY_INSERT`), which needs `ALTER` on the tables: grant `ALTER ON SCHEMA::dbo` to an
   archive-restore group, or restore archives from the administrator account.

HemoIQ never deletes from `audit_events`; with option 2 you can enforce that with
`DENY DELETE ON dbo.audit_events TO [LAB\HemoIQ Users];`. (Do not deny UPDATE: HemoIQ writes each
entry's hash in the same transaction, just after the insert.) Any change made outside HemoIQ is
detected by Tools > Verify Audit Log.

**Authentication.** Windows integrated authentication is recommended: no secret is stored and
access follows Windows groups. A SQL Server login is supported where Windows authentication is not
possible; its password is stored only DPAPI-protected (LocalMachine scope, so it can be read only on
that computer by HemoIQ), never in plain text.

## Connection settings

The connection is stored in `database.json`. HemoIQ reads, in order:

1. the file named by the `HEMOIQ_DB_CONFIG` environment variable;
2. `%ProgramData%\HemoIQ\database.json`: deploy this for every user of a workstation (for example
   by Group Policy);
3. `%AppData%\HemoIQ\database.json`: written by **Tools > Database Connection** (Administrator role).

No file means the local SQLite database. The `HEMOIQ_DB` environment variable (a SQLite file path)
overrides all of these. Example for Windows authentication:

```json
{
  "Provider": "SqlServer",
  "Server": "LABSQL01\\HEMOIQ",
  "Database": "HemoIQ",
  "Authentication": "Windows",
  "Encrypt": true,
  "TrustServerCertificate": false,
  "ConnectTimeoutSeconds": 15,
  "ArtifactFolder": "\\\\labfs01\\HemoIQ\\artifacts",
  "AuditKeyFile": "\\\\labfs01\\HemoIQ-keys\\audit.key",
  "ServerBackupFolder": "D:\\SQLBackups\\HemoIQ"
}
```

`AuditKeyFile` (optional, recommended) is the secret key of the **keyed audit hash**: every audit
entry also carries an HMAC-SHA256 of its chain hash under this key, so someone who can edit the
database but cannot read the key cannot rebuild the audit log unnoticed. Put it on a share that every
HemoIQ user can read but the **database administrator cannot** (separation of duties); give every
workstation the same path. The first workstation that starts with the setting creates the file (32
random bytes, base64). Keyed hashing starts there: earlier entries stay covered by the unkeyed chain,
and Tools > Verify Audit Log reports both checks. **Tools > Start New Audit Key** (Administrators)
renews the file and keeps the previous key beside it as `audit.key.<fingerprint>.retired`, which must
be kept so earlier entries still verify. Back up the key files with the laboratory's other secrets:
without them the keyed check reports the entries as not checkable (the unkeyed chain still verifies).
Without `AuditKeyFile` the SQL Server audit log has the unkeyed chain only. (On a SQLite database the
key is created automatically and protected by DPAPI for the computer.)

`ServerBackupFolder` (optional) is a folder **on the database server** for Back Up Now (below);
empty means the instance's default backup folder.

`ArtifactFolder` is where imported panel source files (vendor PDFs and spreadsheets) are kept; use a
share every HemoIQ user can read and write, so every workstation can open what another imported.

A change takes effect at the next start. When the server cannot be reached at start-up, HemoIQ shows
the error and offers to work in the workstation's local SQLite database for that session only.

## Moving an existing laboratory to SQL Server

1. Create the database (above) and give the Administrator who runs the move `db_owner`.
2. On the workstation that holds the laboratory's SQLite database: **Tools > Database Connection**,
   choose SQL Server, **Test connection**, **Save**. Do not restart yet.
3. **Tools > Copy SQLite Data to SQL Server**. HemoIQ opens the new database (creating the tables),
   checks it is empty, then copies every table in one transaction with the original ids, compares the
   row count of every table, and verifies the audit log's hash chain before committing. Any
   difference rolls the whole copy back. The copy is audited in both databases. The SQLite file is
   not changed; keep it as the pre-migration record.
4. Restart HemoIQ; deploy the same connection to the other workstations.

## Concurrency

- Every write transaction takes an exclusive, transaction-owned application lock
  (`sp_getapplock 'HemoIQ.write'`). Saves from different workstations therefore run one after
  another (they are short), and the tamper-evident audit hash chain can never fork. A save that
  cannot get the lock within 30 seconds fails with a message and saves nothing.
- Schema migrations take a session lock (`HemoIQ.schema`), so two workstations starting a new
  version together cannot both upgrade.
- `specimens`, `panel_cells`, `patients`, `panels`, `panel_runs`, `rules` and `users` carry a
  `row_version` (incremented by a trigger on every update; a reaction change bumps its run's).
  Every edit (specimen record, patient, panel details and typing, reaction grades, rules, users,
  role permissions, confirmation) is refused, with a message, when another workstation changed the
  record since it was opened, and the screen reloads it; nothing is silently overwritten. Preferences
  are compared with the settings file as it was when the dialog opened.
- **Live refresh**: every 15 seconds (Preferences > Live refresh, 0 = off) each workstation reads the
  audit entries other workstations wrote since its last look (`audit_events` is the change counter),
  refreshes its open lists and shows a banner when the record open on its screen was changed.
- The connection uses `SET LOCK_TIMEOUT 30000` and one connection per workstation (no pooling).

## Backups and maintenance (the DBA's job)

HemoIQ makes **no scheduled backups** of a SQL Server database: scheduled backups apply only to the
SQLite file, and on SQL Server Preferences and the Worklist say backups are the DBA's job.

**Tools > Back Up Now** makes an extra backup for laboratories without a DBA on call:
`BACKUP DATABASE <db> TO DISK = '<ServerBackupFolder>\<db>_HemoIQ_copyonly_<time>.bak' WITH COPY_ONLY,
CHECKSUM, INIT`, then `RESTORE VERIFYONLY ... WITH CHECKSUM`. `COPY_ONLY` leaves the DBA's backup
chain (differential base and log chain) untouched. The path is on the server and must be writable by
the SQL Server service account. The login needs `BACKUP DATABASE` permission (`db_backupoperator` or
`db_owner`); without it HemoIQ says so and changes nothing. The outcome is audited
(`backup_completed` / `backup_failed`). Recommended for the DBA:

- Full recovery model; nightly full backups, log backups every 15–60 minutes; keep copies off the
  server; test a restore regularly (and record it, as the laboratory's procedures require).
- `DBCC CHECKDB` weekly; index maintenance as usual (the database is small: about the size of the
  SQLite file it replaced).
- Restoring a backup restores the audit log with it; after any restore run **Tools > Verify Audit
  Log**.

Archives made with **Tools > Purge Database** are still SQLite files written on the workstation;
store them on a backed-up share. Training mode always uses a local training workspace.

## What HemoIQ creates

Tables: the same as the SQLite schema (specimens, panels, panel_cells, panel_runs, reactions,
analysis_snapshots, audit_events, users, role_permissions, patients, patient_genotype,
specimen_titers, prenatal_records, selected_cells, competency_records, the clinical workup tables
rhig_doses, patient_medications, special_product_requirements, adsorption_aliquots,
critical_result_calls and grid_reviews, and their link tables), plus
`schema_version` (the schema version) and `audit_chain_head` (the highest audit id issued), and
`audit_keys` (key periods of the keyed audit hash; fingerprints only, never a key file's key),
`security_settings` (the sign-in mode) and `signatures` (electronic signature manifestations).
Triggers: `trg_specimens_row_version`, `trg_panel_cells_row_version`, `trg_patients_row_version`,
`trg_panels_row_version`, `trg_panel_runs_row_version`, `trg_rules_row_version`,
`trg_users_row_version`, `trg_reactions_run_version`. Views (read-only, for reporting; see
[REPORTING_VIEWS.md](REPORTING_VIEWS.md)): `v_identifications`, `v_turnaround`,
`v_identified_antibodies`, `v_antibody_prevalence`, `v_audit_summary`. No stored procedures, jobs,
logins or server-level objects.
