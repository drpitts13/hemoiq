# Unresolved anomalies

| ID | Description | Risk | Disposition |
|---|---|---|---|
| UA-01 | `MathNet.Numerics` was referenced but the Fisher exact test is a custom implementation | — | Closed 2026-12-24: package reference removed |
| UA-02 | Finder-style duplicate files (`* 2.cs`) existed in the tree and were excluded from test compile | — | Closed 2026-12-24: none remain; `RepositoryHygieneTests` fails the build if one is added |
| UA-03 | Confirmation uses initials, not a Part 11 electronic signature | Accepted for 510(k)-only scope | Residual; lock + reason + Windows identity |
| UA-04 | No in-app user accounts or roles | Accepted for local single-workstation use | Residual; Windows logon + NTFS |
