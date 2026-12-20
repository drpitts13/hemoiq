# Unresolved anomalies

| ID | Description | Risk | Disposition |
|---|---|---|---|
| UA-01 | `MathNet.Numerics` is referenced but the Fisher exact test is a custom implementation | Low — unused library | Track for removal or adoption |
| UA-02 | Finder-style duplicate files (`* 2.cs`) exist in the tree and are excluded from test compile | Low — confusion during maintenance | Do not ship; keep excluded |
| UA-03 | Confirmation uses initials, not a Part 11 electronic signature | Accepted for 510(k)-only scope | Residual; lock + reason + Windows identity |
| UA-04 | ~~No in-app user accounts or roles~~ | Closed | Local users and roles (Read-only, Technologist, Supervisor, Administrator) enforce data changes, review, clear and reinstate |
| UA-05 | ~~Shared database: holds cover investigations only; panels, patients and rules edited on two workstations at once are last-save-wins~~ | Closed | Editing holds (`TryHoldForEditing`, `GuardRecordWrite`): while one workstation has a panel, patient or rule open for editing, others see it read-only and every write from them is refused; a lapsed hold cannot overwrite a newer change (`RecordChangedException`); `EditHoldTests` |
| UA-06 | Shared database: dates and times are taken from each workstation's clock | Low — domain-joined workstations are time-synchronised | Residual; document NTP requirement for deployment |
| UA-07 | ~~Shared database: an existing SQLite file is not migrated into SQL Server~~ | Closed | `SqlServerMigration` (Tools → Move Database to SQL Server, `--move-to-sqlserver`): one transaction, ids kept, every row compared with the original before commit, refused into a non-empty database; `SqlServerMigrationTests` |
