using System.Windows.Media;
using System.Windows.Media.Imaging;
using HemoIQ.Services;
using HemoIQ.Services.Barcodes;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.Views.Dialogs;
using ZXing;
using ZXing.Common;

namespace HemoIQ.Tests;

/// <summary>Barcode and QR/DataMatrix reading on antigram sheets and panel boxes (#45).</summary>
public class PanelBarcodeTests
{
    private const char Gs = Gs1Parser.GroupSeparator;
    private const char Fnc1 = '\u00f1'; // ZXing's encoder spelling of FNC1
    private static readonly DateTime Today = new(2026, 12, 24);

    private static void OnSta(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static ZXing.Rendering.PixelData Encode(BarcodeFormat format, string content, bool gs1, int width = 400, int height = 400) =>
        new BarcodeWriterPixelData
        {
            Format = format,
            Options = new EncodingOptions { Width = width, Height = height, Margin = 10, GS1Format = gs1, PureBarcode = true },
        }.Write(content);

    private static byte[] Png(ZXing.Rendering.PixelData pd, int pad = 0) => Png(pd.Pixels, pd.Width, pd.Height, pad);

    private static byte[] Png(byte[] pdPixels, int pdWidth, int pdHeight, int pad = 0)
    {
        var pd = (Pixels: pdPixels, Width: pdWidth, Height: pdHeight);
        var bmp = BitmapSource.Create(pd.Width, pd.Height, 96, 96, PixelFormats.Bgra32, null, pd.Pixels, pd.Width * 4);
        BitmapSource source = bmp;
        if (pad > 0)
        {
            // Place the code on a larger white "sheet".
            var w = pd.Width + 2 * pad; var h = pd.Height + 2 * pad;
            var pixels = Enumerable.Repeat((byte)255, w * h * 4).ToArray();
            for (var y = 0; y < pd.Height; y++)
                Array.Copy(pd.Pixels, y * pd.Width * 4, pixels, ((y + pad) * w + pad) * 4, pd.Width * 4);
            source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    // ── GS1 parsing ───────────────────────────────────────────────────────

    [Fact]
    public void Gs1_ElementStringWithGroupSeparators()
    {
        var p = Gs1Parser.Parse("]C1" + "0109501101530003" + "17270331" + "10ABC-123" + Gs + "21SN42");
        Assert.True(p.IsGs1);
        Assert.Equal("09501101530003", p.Gtin);
        Assert.Equal("2027-03-31", p.ExpirationDate);
        Assert.Equal("ABC-123", p.LotNumber);
        Assert.Equal("SN42", p.SerialNumber);
        Assert.Empty(p.Notes);
        Assert.Contains("lot ABC-123", p.Describe());
    }

    [Fact]
    public void Gs1_HumanReadableForm_AndDayZero()
    {
        var p = Gs1Parser.Parse("(01)09501101530003(17)270200(10)LOT77");
        Assert.True(p.IsGs1);
        Assert.Equal("2027-02-28", p.ExpirationDate);
        Assert.Equal("LOT77", p.LotNumber);
    }

    [Fact]
    public void Gs1_BadDateBadGtinAndUnknownIdentifier_AreNoted()
    {
        var p = Gs1Parser.Parse("]d2" + "0109501101530004" + "17271340" + "10L1" + Gs + "8999XYZ");
        Assert.Null(p.ExpirationDate);
        Assert.Equal("L1", p.LotNumber);
        Assert.Contains(p.Notes, n => n.Contains("check digit"));
        Assert.Contains(p.Notes, n => n.Contains("yymmdd"));
        Assert.Contains(p.Notes, n => n.Contains("Unrecognized"));
        Assert.Contains(Gs1Parser.Parse("]Q3" + "01123").Notes, n => n.Contains("shorter"));
        Assert.Contains(Gs1Parser.Parse(Gs + "10" + new string('A', 25)).Notes, n => n.Contains("maximum"));
    }

    [Fact]
    public void Gs1_Century_FollowsTheSlidingWindow()
    {
        Assert.Equal("2075-01-01", Gs1Parser.ParseYymmdd("750101", Today));
        Assert.Equal("1977-01-01", Gs1Parser.ParseYymmdd("770101", Today));
        Assert.Null(Gs1Parser.ParseYymmdd("12AB01", Today));
        Assert.Null(Gs1Parser.ParseYymmdd("270231", Today));
        Assert.True(Gs1Parser.IsValidGtin("09501101530003"));
        Assert.False(Gs1Parser.IsValidGtin("123"));
    }

    [Fact]
    public void PlainText_LotAndExpiry()
    {
        var p = Gs1Parser.Parse("Ortho Quick Antigram LOT: VR123-4 EXP 2027-05-31");
        Assert.False(p.IsGs1);
        Assert.Equal("VR123-4", p.LotNumber);
        Assert.Equal("2027-05-31", p.ExpirationDate);
        Assert.Equal("2027-05-31", Gs1Parser.Parse("Lot # A1 Use by 31.05.2027").ExpirationDate);
        var none = Gs1Parser.Parse("ACC-1001");
        Assert.False(none.HasLotOrExpiry);
        Assert.Contains("no lot", none.Describe());
        Assert.Contains(Gs1Parser.Parse("LOT Q9 EXP 2027/13/45").Notes, n => n.Contains("not a date"));
    }

    // ── Decoding generated codes ──────────────────────────────────────────

    [Fact]
    public void Gs1_128_EncodedThenDecoded_GivesLotAndExpiry() => OnSta(() =>
    {
        var content = "0109501101530003" + "17270331" + "10ABC123" + Fnc1 + "21SN9";
        var pd = Encode(BarcodeFormat.CODE_128, content, gs1: true, width: 600, height: 160);
        var read = BarcodeImageReader.ReadImage(Png(pd, pad: 40), "box.png");
        var code = Assert.Single(read.Barcodes);
        Assert.Equal("CODE_128", code.Format);
        Assert.True(code.Payload.IsGs1, code.Text);
        Assert.Equal("ABC123", code.Payload.LotNumber);
        Assert.Equal("2027-03-31", code.Payload.ExpirationDate);
        Assert.Equal("SN9", code.Payload.SerialNumber);
    });

    [Fact]
    public void Gs1DataMatrix_AndPlainQr_OnOneSheet() => OnSta(() =>
    {
        var dm = Encode(BarcodeFormat.DATA_MATRIX, "0109501101530003" + "17270331" + "10ABC123", gs1: true, width: 200, height: 200);
        var qr = Encode(BarcodeFormat.QR_CODE, "LOT: ABC123 EXP: 2027-03-31", gs1: false, width: 240, height: 240);
        // Side by side on one white sheet.
        var w = dm.Width + qr.Width + 120; var h = Math.Max(dm.Height, qr.Height) + 80;
        var pixels = Enumerable.Repeat((byte)255, w * h * 4).ToArray();
        void Blit(ZXing.Rendering.PixelData p, int x0, int y0)
        {
            for (var y = 0; y < p.Height; y++)
                Array.Copy(p.Pixels, y * p.Width * 4, pixels, ((y + y0) * w + x0) * 4, p.Width * 4);
        }
        Blit(dm, 40, 40);
        Blit(qr, dm.Width + 80, 40);
        var found = BarcodeImageReader.Decode(pixels, w, h);
        Assert.Equal(2, found.Count);
        var payloads = found.Select(f => Gs1Parser.Parse(f.Text)).ToList();
        Assert.All(payloads, p => Assert.Equal("ABC123", p.LotNumber));
        Assert.All(payloads, p => Assert.Equal("2027-03-31", p.ExpirationDate));
        Assert.Contains(payloads, p => p.IsGs1);
        Assert.Contains(payloads, p => !p.IsGs1);
    });

    [Fact]
    public void ScannedPdfPage_IsDecoded_AndATextOnlyPdfSaysSo() => OnSta(() =>
    {
        var png = Png(Encode(BarcodeFormat.QR_CODE, "(01)09501101530003(17)270331(10)PDF55", gs1: false, width: 300, height: 300), pad: 20);
        var path = Path.Combine(Path.GetTempPath(), $"hemoiq_scan_{Guid.NewGuid():N}.pdf");
        var textOnly = Path.Combine(Path.GetTempPath(), $"hemoiq_text_{Guid.NewGuid():N}.pdf");
        try
        {
            using (var doc = new PdfSharp.Pdf.PdfDocument())
            {
                var page = doc.AddPage();
                using var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
                using var ms = new MemoryStream(png);
                using var img = PdfSharp.Drawing.XImage.FromStream(ms);
                gfx.DrawImage(img, 50, 50, 300, 300);
                doc.Save(path);
            }
            var read = BarcodeImageReader.ReadFile(path);
            var code = Assert.Single(read.Barcodes);
            Assert.Equal("PDF55", code.Payload.LotNumber);
            Assert.Equal(1, code.Page);

            using (var doc = new PdfSharp.Pdf.PdfDocument())
            {
                var page = doc.AddPage();
                using var gfx = PdfSharp.Drawing.XGraphics.FromPdfPage(page);
                gfx.DrawRectangle(PdfSharp.Drawing.XBrushes.Black, 50, 50, 100, 20);
                doc.Save(textOnly);
            }
            var empty = BarcodeImageReader.ReadFile(textOnly);
            Assert.Empty(empty.Barcodes);
            Assert.Contains(empty.Notes, n => n.Contains("no embedded image"));
            Assert.Contains(BarcodeImageReader.ReadPdf(new byte[] { 1, 2, 3 }).Notes, n => n.Contains("could not be read"));
        }
        finally
        {
            File.Delete(path);
            File.Delete(textOnly);
        }
    });

    [Fact]
    public void UnreadableOrBlankImage_SaysSo() => OnSta(() =>
    {
        Assert.Contains(BarcodeImageReader.ReadImage(new byte[] { 0, 1, 2, 3 }).Notes, n => n.Contains("could not be read"));
        var none = BarcodeImageReader.ReadImage(Png(Enumerable.Repeat((byte)255, 50 * 50 * 4).ToArray(), 50, 50));
        Assert.Empty(none.Barcodes);
        Assert.Contains(none.Notes, n => n.Contains("No barcode"));
        Assert.True(BarcodeImageReader.CanRead("x.TIFF"));
        Assert.True(BarcodeImageReader.CanRead("x.pdf"));
        Assert.False(BarcodeImageReader.CanRead("x.csv"));
    });

    [Fact]
    public void LargeScan_IsScaledDown_AndStillDecodes() => OnSta(() =>
    {
        var pd = Encode(BarcodeFormat.QR_CODE, "LOT BIG1 EXP 2027-01-31", gs1: false, width: 1400, height: 1400);
        var read = BarcodeImageReader.ReadImage(Png(pd, pad: 900));
        Assert.Equal("BIG1", Assert.Single(read.Barcodes).Payload.LotNumber);
    });

    // ── Cross-check with the sheet text ────────────────────────────────────

    private static BarcodeReadResult ReadOf(params string[] texts)
    {
        var r = new BarcodeReadResult();
        foreach (var t in texts) r.Barcodes.Add(new DecodedBarcode("QR_CODE", t, 1, Gs1Parser.Parse(t)));
        return r;
    }

    [Fact]
    public void Mismatch_IsFlagged_AndNeverOverridesTheText()
    {
        var f = PanelBarcodeCheck.Compare(ReadOf("(17)270331(10)ABC123"), "ABC124", "2027-04-30");
        Assert.True(f.HasMismatch);
        Assert.Null(f.PrefillLot);
        Assert.Null(f.PrefillExpiry);
        Assert.Contains(f.Mismatches, m => m.Contains("barcode ABC123") && m.Contains("ABC124"));
        Assert.Contains(f.Mismatches, m => m.Contains("2027-03-31") && m.Contains("2027-04-30"));
        Assert.StartsWith("BARCODE MISMATCH", f.Summary());
    }

    [Fact]
    public void BlankText_IsPrefilled_AndMatchingTextAgrees()
    {
        var f = PanelBarcodeCheck.Compare(ReadOf("(17)270331(10)ABC123"), null, " ");
        Assert.Equal("ABC123", f.PrefillLot);
        Assert.Equal("2027-03-31", f.PrefillExpiry);
        Assert.False(f.HasMismatch);

        var same = PanelBarcodeCheck.Compare(ReadOf("(17)270331(10)ABC123"), "abc-123", "2027-03-31");
        Assert.False(same.HasMismatch);
        Assert.Contains(same.Notes, n => n.Contains("matches the sheet and so does the expiry"));
        Assert.True(PanelBarcodeCheck.SameLot("LOT 12-345".Replace("LOT ", ""), "12345"));
    }

    [Fact]
    public void BarcodesThatDisagree_AreAMismatch_AndEmptyReadsSaySo()
    {
        var f = PanelBarcodeCheck.Compare(ReadOf("(10)A1(17)270101", "(10)B2(17)270202"), null, null);
        Assert.True(f.HasMismatch);
        Assert.Null(f.PrefillLot);
        Assert.Equal(2, f.Mismatches.Count);

        var noLot = PanelBarcodeCheck.Compare(ReadOf("ACC-1"), "L", null);
        Assert.Contains(noLot.Notes, n => n.Contains("No barcode carried a lot"));
        var none = new BarcodeReadResult();
        none.Notes.Add("The PDF has no embedded image that could be decoded.");
        Assert.Contains("no embedded image", PanelBarcodeCheck.Compare(none, "L", null).Summary());
    }

    [Fact]
    public void PanelDialog_FillsBlankFields_AndFlagsADifferentLot() => OnSta(() =>
    {
        var dlg = new PanelDialog();
        dlg.ApplyBarcodes(ReadOf("(17)270331(10)ABC123"));
        Assert.Equal("ABC123", dlg.LotNumber);
        Assert.Equal("2027-03-31", dlg.ExpirationDate);
        Assert.False(dlg.BarcodeFindings!.HasMismatch);

        dlg.ApplyBarcodes(ReadOf("(10)ZZZ9"));
        Assert.Equal("ABC123", dlg.LotNumber); // kept, not replaced
        Assert.True(dlg.BarcodeFindings!.HasMismatch);
        dlg.Close();
    });

    // ── Handheld scanner into Go to ────────────────────────────────────────

    [Fact]
    public void Gs1ScanOfAPanelBox_FindsThePanelByLot()
    {
        using var iso = new IsolatedDatabase();
        var id = iso.Db.AddPanel("Quick Antigram", "QA-7781", "Ortho", 11, "2027-03-31", false, isActive: true);
        var scanned = "]C1" + "0109501101530003" + "17270331" + "10QA-7781";
        var target = BarcodeLookup.Resolve(iso.Db, scanned);
        Assert.Equal(BarcodeTargetKind.Panel, target.Kind);
        Assert.Equal(id, target.PanelId);
        Assert.Equal(BarcodeTargetKind.Panel, BarcodeLookup.Resolve(iso.Db, "(01)09501101530003(10)QA-7781").Kind);
    }

    [Fact]
    public void ScanBuffer_KeepsTheGroupSeparator()
    {
        var b = new BarcodeScanBuffer();
        var t = Today;
        foreach (var c in "10LOT1" + Gs + "17270331") { b.Feed(c, t); t = t.AddMilliseconds(5); }
        Assert.Equal("10LOT1" + Gs + "17270331", b.Enter(t));
    }
}
