# Shared database

HemoIQ normally keeps its data in one file on one workstation. A laboratory with several benches can instead put the data in one **SQL Server** database that every workstation uses at the same time.

## Set it up

This is done once by the database administrator and IT.

1. Create an empty database on SQL Server 2017 or later, for example `HemoIQ`. Turn on read-committed snapshot isolation (`ALTER DATABASE HemoIQ SET READ_COMMITTED_SNAPSHOT ON`), so reading never waits for someone else's save.
2. Give the Windows accounts of the HemoIQ users access to that database. The first workstation that connects creates the tables, so that account needs permission to create tables once; afterwards, read and write is enough.
3. On each workstation, create `C:\ProgramData\HemoIQ\database.json`:

```json
{
  "provider": "SqlServer",
  "connectionString": "Server=bloodbank-sql;Database=HemoIQ;Integrated Security=True;Encrypt=True"
}
```

Use Windows authentication (`Integrated Security=True`), not a SQL password. The database login is then the same Windows identity that HemoIQ records in the audit log and checks against its users and roles. The `HEMOIQ_SQLSERVER` environment variable, holding a connection string, takes precedence over the file.

Without the file, HemoIQ uses its local file as before. To bring the data you already have into SQL Server, use **Tools → Move Database to SQL Server** (see **Move to SQL Server**) before the other workstations start using the database. It can also write `database.json` on the workstation it runs on.

## Working at the same time

- **One bench per investigation.** When you save anything to an investigation, your workstation holds it. Anyone else who tries to save to it is told who has it, on which workstation, and since when, and their change is not saved. The Reactions tab shows this as soon as the investigation is opened. The hold ends when you save to another investigation, when you close HemoIQ, or after 15 minutes without a change.
- **No saving over newer results.** If someone else saves to an investigation after you opened it, your next save to it is refused and you are asked to open it again. Grades you typed stay on the screen so you can compare and re-enter them.
- **One set of Preferences.** Thresholds, rule-out counts, phases and other lab-wide Preferences are stored in the shared database, so every bench analyzes the same way. A change made on one bench reaches the others when they switch tabs or run an analysis. If two people change Preferences at the same time, the second save is refused and shows the values that were saved first. Display choices (worklist filters, hidden columns, show inactive, default initials) stay on each workstation.
- **Import source files** are stored in the shared database, so any bench can open and verify them in **Import artifact**.

## Not available on a shared database

Purge Database, Open Archive and the database size limit apply to the local file only.
