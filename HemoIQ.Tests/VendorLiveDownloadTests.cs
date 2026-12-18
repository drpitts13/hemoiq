using HemoIQ.Data;
using HemoIQ.Services.Vendors;
using HemoIQ.Tests.Infrastructure;
using Xunit.Abstractions;

namespace HemoIQ.Tests;

public class VendorLiveDownloadTests
{
    private readonly ITestOutputHelper _output;

    public VendorLiveDownloadTests(ITestOutputHelper output) => _output = output;

    [LiveVendorFact]
    public async Task LiveCatalog_DownloadsAndPersistsSupportedVendors()
    {
        using var iso = new IsolatedDatabase();
        var results = await VendorLiveImport.ImportRandomLotPerVendorAsync(iso.Db);
        foreach (var row in results)
            _output.WriteLine($"{row.Vendor}: supported={row.DownloadSupported} persisted={row.Persisted} lot={row.LotNumber} {row.Message}");

        Assert.Contains(results, r => r.Vendor == VendorIds.Immucor && !r.DownloadSupported);
        Assert.Contains(results, r => r.Vendor == VendorIds.Grifols && !r.DownloadSupported);
        Assert.Contains(results, r => r.Vendor == VendorIds.Medion && !r.DownloadSupported);

        var persisted = results.Where(r => r.Persisted).ToList();
        Assert.NotEmpty(persisted);
        Assert.Contains(persisted, r => r.Vendor == VendorIds.BioRad);

        foreach (var row in persisted)
        {
            var panel = iso.Db.GetPanel(row.PanelId!.Value);
            Assert.NotNull(panel);
            var cells = iso.Db.GetPanelCells(panel!.PanelId);
            Assert.True(cells.Count >= 8, $"{row.Vendor} imported fewer than 8 cells");
            Assert.Contains(cells, c => c.GetAntigen("D") == "+" || c.GetAntigen("D") == "-");
            Assert.False(string.IsNullOrWhiteSpace(panel.ImportedAt));
            _output.WriteLine($"{row.Vendor} {panel.LotNumber} display antigens: {string.Join(",", iso.Db.GetPanelDisplayAntigens(panel.PanelId))}");
        }
        // Tests persist only to the isolated database. Real lots reach a user's database
        // through Panels › Download from vendor, which shows the import review first.
    }

    [LiveVendorFact]
    public async Task PublicPdf_ImportFile_ParsesKnownVendorAntigrams()
    {
        using var http = new VendorHttpClient();
        using var catalog = new VendorCatalogService();
        using var iso = new IsolatedDatabase();
        var importer = new VendorPanelImportService(iso.Db);
        var dir = Path.Combine(Path.GetTempPath(), "HemoIQVendorImport");
        Directory.CreateDirectory(dir);

        // Bio-Rad replaces its antigram PDFs as lots turn over (F06171.31X was removed), so a
        // fixed link goes stale. Take a current one from the same catalog page the app lists.
        var bioRadUrl = await CurrentBioRadAntigramUrlAsync(http);

        var files = new (string Vendor, string Url, string FileName)[]
        {
            (VendorIds.BioRad, bioRadUrl, Uri.UnescapeDataString(Path.GetFileName(new Uri(bioRadUrl).AbsolutePath))),
            (VendorIds.Quotient,
                "https://alivedx.com/wp-content/uploads/2023/10/V265925.pdf",
                "V265925.pdf"),
            (VendorIds.Quotient,
                "https://alivedx.com/wp-content/uploads/2023/10/V265842_V265844.pdf",
                "V265842_V265844.pdf"),
        };

        foreach (var (vendor, url, fileName) in files)
        {
            var path = Path.Combine(dir, fileName);
            var bytes = await http.GetBytesAsync(url);
            await File.WriteAllBytesAsync(path, bytes);
            Assert.True(bytes.Length > 1000, $"{fileName} download was too small ({bytes.Length} bytes)");

            var parsed = catalog.ImportFile(vendor, path);
            parsed.SourceUrl ??= url;
            parsed.SourceFormat = "pdf";
            _output.WriteLine(
                $"{vendor} {fileName}: success={parsed.Success} cells={parsed.Cells.Count} " +
                $"lot={parsed.LotNumber} errors={string.Join("; ", parsed.Errors)}");
            Assert.True(parsed.Success, $"{fileName}: " + string.Join("\n", parsed.Errors));
            Assert.False(string.IsNullOrWhiteSpace(parsed.LotNumber), $"{fileName} parsed cells but no lot number");
            Assert.True(parsed.Cells.Count >= 8, $"{fileName} parsed {parsed.Cells.Count} cells");
            Assert.Contains(parsed.Cells, c => c.GetAntigen("D") == "+" || c.GetAntigen("D") == "-");

            var id = importer.Persist(parsed, replaceExisting: true);
            Assert.NotNull(iso.Db.FindPanelByVendorLot(parsed.Vendor, parsed.LotNumber));
            _output.WriteLine($"Persisted {vendor} lot {parsed.LotNumber} as panel #{id} from {path}");
        }
    }

    /// <summary>
    /// A standard (untreated) ID-DiaPanel antigram from the Bio-Rad catalog: the F06171 sheet
    /// with the highest number, which is the newest lot listed.
    /// </summary>
    private async Task<string> CurrentBioRadAntigramUrlAsync(VendorHttpClient http)
    {
        var lots = await new BioRadIhAreaSource(http).ListLotsAsync();
        var url = lots
            .Where(l => !l.EnzymeTreated && l.DownloadUrl != null
                        && l.DownloadUrl.Contains("/system/files/F06171.", StringComparison.Ordinal))
            .Select(l => l.DownloadUrl!)
            .OrderByDescending(u => u, StringComparer.Ordinal)
            .FirstOrDefault();
        Assert.True(url != null,
            $"The Bio-Rad catalog page ({BioRadIhAreaSource.ProductPageUrl}) listed no F06171 antigram PDF. " +
            $"Found: {string.Join(", ", lots.Select(l => l.DownloadUrl))}");
        _output.WriteLine($"Bio-Rad antigram chosen from the catalog: {url}");
        return url!;
    }
}
