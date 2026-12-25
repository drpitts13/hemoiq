# SOUP / OTS software inventory

From [HemoIQ.csproj](../../HemoIQ/HemoIQ.csproj) and the .NET 8 runtime.

| Component | Version | Purpose | Anomaly / residual note |
|---|---|---|---|
| .NET 8 Windows runtime | 8.x | Execution environment | Microsoft support lifecycle |
| Microsoft.Data.Sqlite | 10.0.7 | Persistence | Parameterized SQL; FK on |
| Microsoft.Extensions.DependencyInjection | 10.0.14 | Composition root (`AppServices`): builds the database, analyzer, settings, session and main view model once at startup | No clinical logic; a wiring failure stops startup (`ValidateOnBuild`) and is covered by `AppServicesTests` |
| CsvHelper | 33.1.0 | CSV import/export | Not used for identification math |
| PDFsharp-WPF | 6.2.4 | PDF reports | Rendering only |
| PdfPig | 0.1.16 | PDF read (vendor import) | Input parsing |
| ScottPlot.WPF | 5.0.55 | Analytics charts | Display only |
| ZXing.Net | 0.16.11 | Decodes 1D barcodes and QR/DataMatrix codes on scanned antigram sheets and panel boxes (`Services/Barcodes/BarcodeImageReader`), so the lot and expiry can be prefilled or cross-checked | Reagent record entry only, never identification math. A misread can only prefill a blank field or raise a mismatch flag; the person confirms lot and expiry against the box. Covered by `PanelBarcodeTests` (encode then decode GS1-128, GS1 DataMatrix and QR) |

Cybersecurity posture for this local app:

- Relies on Windows interactive logon.
- Database file ACL checked in `HipaaSecurityTests`.
- Vendor HTTP client restricted to HTTPS and an allow-list.
- No inbound server.
- Outbound only, and only when configured: HL7 result files to a local or network folder (`LisExportService`), and the opt-in update check (HTTPS GET of a signed manifest; no patient data or identifiers sent; signature verified with an embedded ECDSA P-256 public key; never downloads or installs).
- Application log omits reaction grades and comments.
