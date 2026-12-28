# SOUP / OTS software inventory

From [HemoIQ.csproj](../../HemoIQ/HemoIQ.csproj) and the .NET 8 runtime.

| Component | Version | Purpose | Anomaly / residual note |
|---|---|---|---|
| .NET 8 Windows runtime | 8.x | Execution environment | Microsoft support lifecycle |
| Microsoft.Data.Sqlite | 10.0.7 | Persistence | Parameterized SQL; FK on |
| Microsoft.Data.SqlClient | 7.0.0 | Persistence when the laboratory chooses a shared SQL Server database (#44); also `SqlBulkCopy` for the one-time copy from SQLite | Parameterized SQL through the same `DatabaseService` code; schema equivalence, concurrency and the main repository tests run against SQL Server LocalDB (`Category=SqlServer`). Connects to a server only when the laboratory configures one. Transitive: Microsoft.Data.SqlClient.SNI.runtime 6.0.2 (native network layer), Microsoft.Data.SqlClient.Extensions.Abstractions and .Internal.Logging 1.0.0, Microsoft.SqlServer.Server 1.0.0, Microsoft.Bcl.Cryptography 8.0.0, Microsoft.Extensions.Caching.Memory 8.0.1, Microsoft.IdentityModel.* / System.IdentityModel.Tokens.Jwt 8.16.0 (Entra ID sign-in, unused), System.Configuration.ConfigurationManager 8.0.1, System.Security.Cryptography.Pkcs 8.0.1 |
| System.Security.Cryptography.ProtectedData | 8.0.0 (via SqlClient) | Windows DPAPI protection of a SQL login password in database.json (`DatabaseConnectionSettings`) | Only used when a SQL login is chosen; Windows authentication (recommended) stores no secret |
| Microsoft.Extensions.DependencyInjection | 10.0.14 | Composition root (`AppServices`): builds the database, analyzer, settings, session and main view model once at startup | No clinical logic; a wiring failure stops startup (`ValidateOnBuild`) and is covered by `AppServicesTests` |
| CsvHelper | 33.1.0 | CSV import/export | Not used for identification math |
| PDFsharp-WPF | 6.2.4 | PDF reports | Rendering only |
| PdfPig | 0.1.16 | PDF read (vendor import) | Input parsing |
| ScottPlot.WPF | 5.0.55 | Analytics charts | Display only |
| ZXing.Net | 0.16.11 | Decodes 1D barcodes and QR/DataMatrix codes on scanned antigram sheets and panel boxes (`Services/Barcodes/BarcodeImageReader`), so the lot and expiry can be prefilled or cross-checked | Reagent record entry only, never identification math. A misread can only prefill a blank field or raise a mismatch flag; the person confirms lot and expiry against the box. Covered by `PanelBarcodeTests` (encode then decode GS1-128, GS1 DataMatrix and QR) |
| Microsoft.Extensions.Logging | 10.0.14 | Structured application log (round 2, #47): `ILogger` categories and message templates; HemoIQ's own rolling file sink (`Services/Logging/RollingFileLoggerProvider`) writes one file per day under the data folder's `logs` folder | Diagnostics only, no clinical logic. No third-party sink. A write failure is swallowed and never stops the program. No patient identifiers in log calls (`LogPrivacyGuardTests`); covered by `ValidationAndOperationsTests` (rolling, retention, level). Transitive: Microsoft.Extensions.Logging.Abstractions, Microsoft.Extensions.Options, Microsoft.Extensions.Primitives 10.0.14 |
| FlaUI.UIA3 (test only) | 5.0.0 | UI automation tests (round 2, #44, `HemoIQ.UiTests`): drives HemoIQ.exe through Windows UI Automation | Not shipped: referenced only by the UI test project. Tests run HemoIQ with `--ui-test` against a throwaway database in a temp folder. Transitive: FlaUI.Core 5.0.0, Interop.UIAutomationClient |
| dotnet-stryker (tool, not shipped) | 5.2.0 | Mutation testing of `HemoIQ/Services/Analysis` (round 2, #49; weekly workflow, docs/MUTATION_TESTING.md) | Development tool in `.config/dotnet-tools.json`; never part of the build or the installer |

Cybersecurity posture for this local app:

- Relies on Windows interactive logon.
- Database file ACL checked in `HipaaSecurityTests`.
- Vendor HTTP client restricted to HTTPS and an allow-list.
- No inbound server. With a shared SQL Server database (#44) HemoIQ is a client of the laboratory's server: Windows authentication recommended, TLS encryption on by default, a SQL login password only DPAPI-protected; database permissions, backups and patching are the DBA's (docs/SQL_SERVER.md).
- Outbound only, and only when configured: HL7 result files to a local or network folder (`LisExportService`), and the opt-in update check (HTTPS GET of a signed manifest; no patient data or identifiers sent; signature verified with an embedded ECDSA P-256 public key; never downloads or installs).
- Application log omits reaction grades and comments, and no log call names a patient field (MRN, name, date of birth, accession, comments; `LogPrivacyGuardTests`). The diagnostics bundle (Help > Create diagnostics bundle) holds logs, settings with secrets removed and versions; never the database.
