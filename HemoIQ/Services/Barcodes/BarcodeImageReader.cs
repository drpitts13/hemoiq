using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UglyToad.PdfPig;
using ZXing;
using ZXing.Common;

namespace HemoIQ.Services.Barcodes
{
    /// <summary>One barcode found on a sheet.</summary>
    public sealed record DecodedBarcode(string Format, string Text, int Page, BarcodePayload Payload);

    /// <summary>What reading a file for barcodes found.</summary>
    public sealed class BarcodeReadResult
    {
        public string? FileName { get; init; }
        public List<DecodedBarcode> Barcodes { get; } = new();
        /// <summary>Plain-language notes for the import preview (no image, unreadable page, …).</summary>
        public List<string> Notes { get; } = new();
        public int ImagesExamined { get; set; }
    }

    /// <summary>
    /// Finds 1D barcodes, QR codes and DataMatrix codes on an antigram sheet: a PNG, JPEG, BMP or TIFF
    /// image, or the images embedded in a PDF (a scanned page). Uses ZXing.Net. A PDF page whose
    /// content is vector text or drawing only has nothing to decode, and the result says so.
    /// Thread-agnostic: it creates and uses its WPF bitmaps on the calling thread.
    /// </summary>
    public static class BarcodeImageReader
    {
        public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif" };

        /// <summary>Largest image side decoded; bigger scans are scaled down first (decoding time grows with area).</summary>
        public const int MaxSide = 3000;

        public static bool CanRead(string path)
        {
            var ext = Path.GetExtension(path);
            return ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
                   ImageExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
        }

        public static BarcodeReadResult ReadFile(string path)
        {
            var bytes = File.ReadAllBytes(path);
            return Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
                ? ReadPdf(bytes, Path.GetFileName(path))
                : ReadImage(bytes, Path.GetFileName(path));
        }

        public static BarcodeReadResult ReadImage(byte[] bytes, string? fileName = null)
        {
            var result = new BarcodeReadResult { FileName = fileName };
            try
            {
                var frames = Frames(bytes);
                for (var i = 0; i < frames.Count; i++)
                {
                    result.ImagesExamined++;
                    AddFrom(result, frames[i], i + 1);
                }
            }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or IOException or InvalidOperationException)
            {
                result.Notes.Add($"The image could not be read ({ex.Message}).");
            }
            if (result.ImagesExamined > 0 && result.Barcodes.Count == 0)
                result.Notes.Add("No barcode or QR/DataMatrix code was found in the image.");
            return result;
        }

        public static BarcodeReadResult ReadPdf(byte[] bytes, string? fileName = null)
        {
            var result = new BarcodeReadResult { FileName = fileName };
            try
            {
                using var doc = PdfDocument.Open(bytes);
                foreach (var page in doc.GetPages())
                {
                    var images = page.GetImages().ToList();
                    if (images.Count == 0) continue;
                    foreach (var image in images)
                    {
                        byte[]? encoded = image.TryGetPng(out var png) ? png : null;
                        // A JPEG (DCTDecode) scan's raw bytes are the JPEG file itself.
                        encoded ??= LooksLikeJpeg(image.RawBytes) ? image.RawBytes.ToArray() : null;
                        if (encoded == null)
                        {
                            result.Notes.Add($"Page {page.Number}: an embedded image uses an encoding this version cannot decode for barcodes.");
                            continue;
                        }
                        foreach (var frame in SafeFrames(encoded, result, page.Number))
                        {
                            result.ImagesExamined++;
                            AddFrom(result, frame, page.Number);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result.Notes.Add($"The PDF could not be read for barcodes ({ex.Message}).");
                return result;
            }
            if (result.ImagesExamined == 0)
                result.Notes.Add("The PDF has no embedded image that could be decoded, so no barcode was read. " +
                                 "Barcodes drawn as vector graphics are not read; scan the sheet to an image instead.");
            else if (result.Barcodes.Count == 0)
                result.Notes.Add("No barcode or QR/DataMatrix code was found in the PDF's images.");
            return result;
        }

        private static bool LooksLikeJpeg(ReadOnlySpan<byte> raw) =>
            raw.Length > 3 && raw[0] == 0xFF && raw[1] == 0xD8;

        private static IEnumerable<BitmapSource> SafeFrames(byte[] encoded, BarcodeReadResult result, int page)
        {
            try { return Frames(encoded); }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or IOException or InvalidOperationException)
            {
                result.Notes.Add($"Page {page}: an embedded image could not be read ({ex.Message}).");
                return Array.Empty<BitmapSource>();
            }
        }

        private static List<BitmapSource> Frames(byte[] encoded)
        {
            using var stream = new MemoryStream(encoded, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return decoder.Frames.Cast<BitmapSource>().ToList();
        }

        private static void AddFrom(BarcodeReadResult result, BitmapSource frame, int page)
        {
            foreach (var (format, text) in Decode(frame))
                if (!result.Barcodes.Any(b => b.Text == text))
                    result.Barcodes.Add(new DecodedBarcode(format, text, page, Gs1Parser.Parse(text)));
        }

        /// <summary>Decodes every barcode in a bitmap. Returns (format, text) with an AIM prefix added for GS1 symbols.</summary>
        public static List<(string Format, string Text)> Decode(BitmapSource source)
        {
            BitmapSource bitmap = source;
            var longest = Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);
            if (longest > MaxSide)
            {
                var scale = (double)MaxSide / longest;
                bitmap = new TransformedBitmap(bitmap, new ScaleTransform(scale, scale));
            }
            if (bitmap.Format != PixelFormats.Bgra32)
                bitmap = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var stride = bitmap.PixelWidth * 4;
            var pixels = new byte[stride * bitmap.PixelHeight];
            bitmap.CopyPixels(pixels, stride, 0);
            return Decode(pixels, bitmap.PixelWidth, bitmap.PixelHeight);
        }

        /// <summary>Decodes every barcode in 32-bit BGRA pixels.</summary>
        public static List<(string Format, string Text)> Decode(byte[] bgra, int width, int height)
        {
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = true,
                Options = new DecodingOptions
                {
                    TryHarder = true,
                    TryInverted = true,
                    // FNC1 then comes through as "]C1" and group separators instead of being dropped.
                    AssumeGS1 = true,
                    PossibleFormats = new List<BarcodeFormat>
                    {
                        BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.CODE_93, BarcodeFormat.CODABAR,
                        BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
                        BarcodeFormat.ITF, BarcodeFormat.RSS_14, BarcodeFormat.RSS_EXPANDED,
                        BarcodeFormat.QR_CODE, BarcodeFormat.DATA_MATRIX, BarcodeFormat.PDF_417, BarcodeFormat.AZTEC,
                    },
                },
            };
            var source = new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
            var found = reader.DecodeMultiple(source) ?? Array.Empty<Result>();
            return found
                .Where(r => !string.IsNullOrEmpty(r.Text))
                .Select(r => (r.BarcodeFormat.ToString(), WithSymbology(r)))
                .ToList();
        }

        private static string WithSymbology(Result r)
        {
            var text = r.Text;
            if (text.StartsWith(']')) return text;
            if (r.ResultMetadata != null &&
                r.ResultMetadata.TryGetValue(ResultMetadataType.SYMBOLOGY_IDENTIFIER, out var id) &&
                id is string aim && aim is "]C1" or "]d2" or "]Q3" or "]e0")
                return aim + text;
            return text;
        }
    }
}
