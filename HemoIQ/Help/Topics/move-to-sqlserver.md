# Move to SQL Server

**Tools → Move Database to SQL Server** copies the data on this workstation (specimens, investigations, panels, reactions, analyses, rules, users, patients and the whole audit log) into an empty SQL Server database, so that several workstations can share it. Every record keeps its number, so reports, links and audit entries stay valid. Only an Administrator can run it, once users are registered.

## Before you start

1. The database administrator creates an **empty** SQL Server database, for example `HemoIQ`, turns on read-committed snapshot isolation (`ALTER DATABASE HemoIQ SET READ_COMMITTED_SNAPSHOT ON`), and gives your Windows account permission to create tables and write data in it.
2. Choose a time when no one is using HemoIQ. Results entered on any workstation after the move starts are not copied.
3. On the workstation that has the data, open HemoIQ and sign in to Windows as an Administrator of HemoIQ.

## Test the move

1. Choose **Tools → Move Database to SQL Server**.
2. **From** shows this workstation's database file. Use **Browse…** only to move a different HemoIQ file.
3. Under **To**, enter the **Server** (for example `bloodbank-sql` or `bloodbank-sql\INSTANCE`) and the **Database** name. HemoIQ connects with your Windows sign-in over an encrypted connection. Tick **Trust the server's certificate** only when IT tells you the server has no certificate from your organization.
4. Click **Test the move**. HemoIQ copies everything, reads every row back and compares it with the original, then rolls the copy back. Nothing is saved in SQL Server, apart from the empty HemoIQ tables if the database had none.
5. Read the result. It lists every table with the number of rows copied and checked, how many import source files were stored, and any that could not be found.

## Move

1. Leave **After the move, use the SQL Server database on this workstation** ticked to switch this workstation over when the move succeeds. HemoIQ writes `C:\ProgramData\HemoIQ\database.json` for you.
2. Click **Move** and confirm. HemoIQ first saves a backup copy of the SQLite file beside it, named `…before-sqlserver-<date>-<time>.db`. It then copies and checks everything in one step: if anything fails, nothing is saved in SQL Server and the message names the table and row.
3. When the move succeeds, **close and restart HemoIQ**. Until you restart, changes still go to the old file and are not in SQL Server.
4. Point the other workstations at the database (see **Shared database**) and restart HemoIQ on each.

The move also stores the Preferences of this workstation as the lab-wide Preferences, stores each panel's import source file in the database, and records a **migrate_database** event in the audit log.

## What the move refuses

- **A database that already holds HemoIQ data.** The move only fills an empty database, so it can never mix or overwrite records. Create a new empty database and move into that.
- **A damaged SQLite file**, or one with records that point to records that no longer exist. Restore an earlier backup and try again.
- **A value SQL Server cannot store**, such as text that is longer than the field allows. The message names the table, the row and the field.

An import source file that is missing, or whose content changed since it was imported, is listed in the result. The panel is still moved, and **Import artifact** shows its source as missing.

## Afterwards

Keep the backup copy and the original SQLite file until the laboratory has checked the shared database, then store them as securely as the live database: they contain patient records. HemoIQ does not change or delete them.

## From the command line

IT can run the same move without the window. The result is written to the screen and to a report file beside the SQLite file.

```
HemoIQ.exe --move-to-sqlserver "Server=bloodbank-sql;Database=HemoIQ;Integrated Security=True;Encrypt=True" --test
HemoIQ.exe --move-to-sqlserver "Server=bloodbank-sql;Database=HemoIQ;Integrated Security=True;Encrypt=True" --use-on-this-workstation
```

- `--test` checks everything and saves nothing.
- `--from <file>` moves a file other than this workstation's database.
- `--use-on-this-workstation` writes `database.json` after a successful move.
- `--report <file>` names the report file.

The exit code is 0 when the move (or test) succeeded, 1 when it failed and nothing was saved, and 2 when the command line is wrong.
