# Shared database (SQL Server)

By default each workstation keeps the laboratory database in a local SQLite file. When several workstations must work on the same specimens, panels and rules, the laboratory can keep the database on Microsoft SQL Server instead. Every workstation then reads and saves the same data, and the audit log is one log for all of them.

## Database Connection

**Tools → Database Connection** shows the database in use and lets an Administrator choose between:

- **Local SQLite file (one workstation)**: the default.
- **Shared SQL Server database**: enter the **Server** (for example `LABSQL01\HEMOIQ`) and the **Database**.

Sign in with the **Windows account** (recommended: nothing is stored, and IT controls access with Windows groups) or with a **SQL Server login**. A SQL login's password is stored encrypted for this computer with Windows DPAPI, never in plain text. Leave the password empty to keep the stored one.

**Encrypt the connection** is on by default. **Trust the server certificate** is only for a server without a certificate this workstation trusts. **Imported files folder** is where imported panel source files are kept; use a share every workstation can reach, so each can open what another imported.

**Test connection** signs in without changing anything and reports the server version, whether the database exists, its HemoIQ schema version, and whether read committed snapshot is on. **Save** writes the setting for this Windows user and records the change in the audit log (never the password). The change takes effect when HemoIQ is restarted. Lab IT can also deploy the setting for every user of a workstation (see docs/SQL_SERVER.md).

If the shared database cannot be reached at start-up, HemoIQ says why and offers to work in the workstation's local SQLite database for that session only. Results saved there are not in the shared database.

## Copy SQLite Data to SQL Server

**Tools → Copy SQLite Data to SQL Server** is the one-time move to a shared database. Set the SQL Server database in Database Connection first (do not restart yet), then run the copy on the workstation whose SQLite database holds the laboratory's data. The SQL Server database must be new and empty.

The copy is one transaction: every table is copied with its ids, the row count of every table is compared with the SQLite file, and the audit log's hash chain is verified before the copy is kept. Any difference undoes the whole copy. The copy is recorded in both audit logs. The SQLite file is not changed. Then restart HemoIQ on each workstation with the shared database selected.

## Working together

- Saves from different workstations happen one after another, so the audit log never forks.
- **Confirm ID** checks that nobody changed the specimen since you opened it. If another workstation confirmed, cleared or re-analyzed it meanwhile, nothing is saved and HemoIQ shows what changed; review and confirm again.
- Saving panel typing checks that nobody changed the panel's cells since you started editing. If they did, nothing is saved; cancel, review the panel as it is now, and edit again.

## What stays local

- **Backups**: HemoIQ does not back up a SQL Server database. Backups, log backups and restore tests are the database administrator's job. Preferences, **Back Up Now** and the Worklist say so.
- **Archives**: **Purge Database** still writes the archive as a SQLite file, and **Open Archive** reads and restores it into the shared database.
- **Training mode** always uses a separate local training workspace.
