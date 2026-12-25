# Download from vendor

Open this dialog with **Download…** on the Panels tab. It can refresh a public vendor lot catalog or import a PDF or CSV you already downloaded.

## Catalog download

1. Choose a **Vendor**.
2. Click **Refresh lots**. The application contacts that vendor’s published catalog. It does not accept an address you type in.
3. Select a row. Columns are product, lot, expiration, catalog number, and whether the lot is enzyme-treated.
4. Click **Import selected**.

The status line under the vendor list tells you whether the catalog loaded. If a vendor has no live catalog, use **Import vendor file…** instead.

## File you already have

**Import vendor file…** asks for a vendor PDF or CSV. The same review step follows either path: the new lot stays inactive until you activate it, and the source file is kept so you can open it from **Artifact**.

**Close** leaves the dialog. **Help** opens this chapter.

A downloaded antigram is still source material. Compare it with the lot sheet before you activate the panel and use it for a workup.

## Barcode check

When you import a vendor PDF with **Import file…**, HemoIQ also reads any barcodes or QR/DataMatrix codes in the PDF's images. It compares their lot and expiry with the ones read from the sheet's text. If the text has no lot or expiry, the barcode's value is used. If they disagree, a **Barcode mismatch** warning lists both values and asks whether to import anyway, and the import review repeats the warning. HemoIQ never replaces the text's value with the barcode's. A PDF with no embedded image says that no barcode could be read.

Scanning a panel box's GS1 barcode into **Go to** (or anywhere outside a text box) finds the panel by the lot in the barcode.
