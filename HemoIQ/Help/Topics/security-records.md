# Security, backups and de-identified export

These tools protect the record of who did what, keep a verified copy of the database, and let you share cases without patient identifiers.

## Windows password at Confirm ID and review

When **Preferences → Require Windows password to confirm and review identifications** is on, **Confirm ID** on the Analysis tab and **Supervisor review** on the Specimens tab ask for your Windows password after the other checks, just before the change is saved. The standard Windows prompt shows only the account signed in to Windows. Use your password; a PIN or smart card may not be accepted.

- **Cancel** stops the action and changes nothing.
- A wrong password, or a password for another account, changes nothing and is recorded in the audit log as **reauth_failed** (the outcome only; the password is never stored, logged or audited).
- After three failures in a row HemoIQ says so plainly. Check Caps Lock and the keyboard layout, and ask your system administrator if you have forgotten the password.

Only an Administrator can turn this setting on or off, and each change is audited.

## Verify Audit Log

Every audit entry carries a SHA-256 hash of its own content and of the entry before it, so the entries form a chain. **Tools → Verify Audit Log…** walks the chain and shows either that every entry is unchanged and in order, or the first entry that fails and why: its content was edited, an entry before it was deleted or one was inserted, or it was added outside HemoIQ. Deleting the newest entries is detected too. Each verification is itself recorded in the audit log. The scheduled data consistency check also verifies the chain and lists a broken chain as one finding.

The chain proves that the log was not changed by someone editing the database file. On its own it does not stop someone who rewrites the entire log and recomputes every hash, so HemoIQ also keeps a **keyed hash**.

### Keyed audit hash

Each entry also carries an HMAC-SHA256 of its chain hash under a secret audit key. Someone who edits the database cannot recompute it without the key. On a local (SQLite) database the key is created with the upgrade and protected by Windows for this computer (DPAPI, machine scope). On a shared SQL Server database the key is a file named in `database.json` (**AuditKeyFile**), kept on a share that HemoIQ users can read but the database administrator cannot; see *Shared database (SQL Server)*.

Keyed hashing starts at the upgrade: older entries are covered by the unkeyed chain only, and **Verify Audit Log** reports both checks: the chain for every entry, and the keyed hash from the first keyed entry on. If the key is not available on this workstation (for example a DPAPI key from another computer), the keyed entries are reported as not checkable here, not as failed.

**Tools → Start New Audit Key…** (Administrators, with a reason) starts a new key period, for example after a workstation or key file may have been exposed. The change is announced in the log with an **audit_key_started** entry signed by the previous key, so a key cannot be swapped in unnoticed.

**Tools → Export Audit Chain Head…** saves a small signed file naming the newest entry and its hash. Keep it outside the database (print it, or send it to your quality unit): a later rebuild of the log up to that entry cannot reproduce it. The export holds no patient data and is audited.

## Electronic signatures

Confirming an identification and recording the supervisor review each record an electronic signature: the signer's full name and login, the date and time in UTC and in local time, and its meaning (**Identified by** or **Reviewed by**), linked to the specimen. It is saved together with the change and recorded in the audit log as **electronic_signature**, shown on the Clinical Identification report under *Electronic signatures*, and marked when the password was re-entered for it. Clearing or re-confirming the identification withdraws its signatures (they are kept, marked withdrawn, never deleted).

## Backups

When the laboratory database is on SQL Server (see **Shared database (SQL Server)**), HemoIQ makes no scheduled backups: scheduled backups and restore tests are the database administrator's job. **Tools → Back Up Now** makes an extra *copy-only* backup on the database server (`BACKUP DATABASE … WITH COPY_ONLY, CHECKSUM`) and checks it with `RESTORE VERIFYONLY`; a copy-only backup does not disturb the administrator's backup chain. The file is written to a folder on the server (the instance's default backup folder, or **ServerBackupFolder** in `database.json`). If your SQL Server login may not back up the database, HemoIQ says so and changes nothing.

HemoIQ backs up the SQLite database automatically (by default daily) during its hourly housekeeping, and on request with **Tools → Back Up Now**. Each backup is a consistent copy named after the database and the time, for example `hemoiq_2026-12-24_093000.db`, followed by a test restore: the copy is opened read-only, SQLite's integrity check must pass, and the row counts of the main tables must equal the live database's. The outcome is audited as **backup_completed** (with sizes and counts) or **backup_failed** (with the reason).

Set the interval (0 = off, 24 = daily), the number of backups to keep (default 14) and the folder (blank = the HemoIQ data folder's **backups** subfolder) in Preferences. After a verified backup, older backups of the same database in that folder are deleted beyond the number to keep; no other file is touched. A folder on another disk or a network share protects against disk failure.

The last backup's time and outcome show in Preferences and as the tooltip of **Back Up Now**. A failed backup, or no verified backup within the interval plus two hours, is listed on the Worklist and in the status-bar alert until a verified backup is made.

## Roles and Permissions

**Tools → Roles and Permissions…** shows which role may do what. Roles are Technologist, Supervisor, Medical Director, Administrator and Read-only. By default the Medical Director has the Supervisor's permissions (supervisor review, clearing and reinstating identifications, rules, recording results and de-identified export); user administration, Preferences and purging stay with the Administrator.

With HemoIQ accounts (see *Sign in*) the same roles apply; only how people sign in changes.

Only Administrators can change the matrix. Two cells are fixed: the Administrator always keeps **Manage users and roles**, so the laboratory cannot lock itself out, and the Read-only role can never be given a permission that changes data. **Restore defaults** ticks the boxes as HemoIQ ships them. Saving needs a reason and is audited with the matrix before and after; the change takes effect at once.

## Export De-identified Cases

**Tools → Export De-identified Cases…** (Supervisor or above by default) writes one specimen, or the confirmed investigations identified between two dates, to a ZIP with `cases.json`, `cases.csv`, `reactions.csv`, `panel_cells.csv` and a README. It holds the panels (lot, cells, antigen typing), runs and reactions, the analysis results and the final identification, and the comments.

- Patient name, MRN, date of birth, encounter, accession numbers, collector, locations, ordering provider, operator names, logins and initials, and panel donor ids are removed.
- Cases, patients, panels and operators get random codes that are consistent within one export. The key is kept only while the export runs and is never saved.
- Dates either move back by one random number of days for the whole export, so intervals are kept, or are reduced to the year.
- Free-text comments are scrubbed of the identifiers HemoIQ knows (names and their parts, MRN, accession numbers, encounter, initials, logins) and of MRN-like and long number patterns. Dates written in free text (2026-03-01) are shifted like the other dates.

### Review free text before export

When the cases hold any free text, **Export…** first opens **Review free text before export**. Each distinct value is listed once, with the places it comes from (for example *Specimen notes* or *Final identification comment*). **Exported text** shows the text exactly as it will be exported, and the table below it lists each removal with why it was made:

- **Yellow**: removed automatically. **Red**: removed by you. **Green, underlined**: restored by you.
- **Restore** puts an automatic redaction back after you type a reason, for example "Kell is the antigen system, not the patient's name". Only name parts, short tokens and long numbers can be restored. Known identifiers (the full name, MRN, accession, encounter) and dates cannot. **Undo** reverses your choice.
- **Remove** redacts text HemoIQ could not recognize, such as a relative's name or a phone number written in words. Tick **in every value** to remove it everywhere it appears.
- **Export reviewed text…** continues to the save dialog. The file holds exactly the reviewed text. If the cases change before you save, the export stops and asks you to review again.

**Preferences → De-identification allow-list** holds the lab's safe terms (antigen system names such as Kell, Duffy, Kidd, Lewis; method names), separated by commas, semicolons or new lines. A term on the list is never removed when it matches a name part or a short token; it does not protect a full name, an MRN or a date.

The export is recorded in the audit log with who exported, the scope and the number of cases, never the content. After a review the entry also records how many values were reviewed, the automatic and manual redaction counts, and each restore with its place and reason (not the restored text). Exported results are evidence for trained staff, not a diagnosis.
