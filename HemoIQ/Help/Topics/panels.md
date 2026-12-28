# Panels

The Panels tab stores panel lots and the antigen profile of each cell. Analysis uses this grid together with the grades you enter.

## List

- **Typing** shows how completely each lot is typed, counting the cells but not the autocontrol. For example, *24 antigens · Fya partial · cell 3 untyped*:
  - the number is how many antigens are typed on every cell;
  - **partial** antigens are typed on some cells but NT on others;
  - **untyped** cells have nothing typed positive.

  Partial and untyped usually mean the antigram entry is unfinished, and the column turns amber. Antigens that are NT on every cell are simply not on the antigram. A new lot shows **Not typed**. The column updates when you save typing.
- **Find** filters by name, lot, vendor, or expiration date. Find is unavailable while you are editing antigens. The name and lot stay on screen in full. If the list is narrowed, a long name is shortened and the full name shows when you point at it.
- Selecting a lot updates the status line to name that panel and its lot. Opening a cell from Search brings that lot fully into view in the list, including when it is the last lot, names that cell, highlights it on the antigen grid, and brings the antigen from the search into view. When several antigens are set, those columns are shown first and stay on screen with the cell when that panel is scrolled, so the earlier one stays beside the later one. Choosing another lot restores the panel's own column order.
- **Add** creates a lot. **Details** edits the name, lot, vendor, cell count, and expiration. **Copy** duplicates a lot so you can start a new lot from an existing antigram.
- **Edit** turns on antigen editing for the selected panel. **Save** writes only the cells you changed and records each change (for example *Cell 3 Jka: + → -*) in the audit log. If the lot holds test history (recorded reactions or a confirmed identification), Save lists the changes and asks for a reason, such as the vendor's corrected antigram; without one nothing is saved. The edit then appears on the timeline of every specimen tested with the lot. **Delete** removes the lot after you confirm. A lot that holds test history cannot be deleted: if any reactions were recorded on it, or it is linked to a specimen with a confirmed identification, HemoIQ refuses and says why. Deactivate it instead so it is no longer offered for new testing. Deleting a lot that is only linked (no reactions, no confirmed identification) removes the links too, and the audit entry lists the specimens. Importing a lot that is already stored never replaces one that holds test history, and an import or copy that fails part-way leaves the stored panels exactly as they were.
- **Show Inactive** includes lots that are not active. Imported lots stay inactive until you review them.
- Yellow rows are nearing expiration. Red rows are expired.

## Bring a lot in

- **Import** creates a panel from a lot sheet: CSV, JSON, XML, Excel (.xlsx) or a PDF antigram with a text table. The sheet uses a header row such as Cell, D, C, c, and the rest of the antigens.
- **Excel workbooks with several sheets:** cover, instruction and legend sheets are skipped; HemoIQ reads the first sheet that has a Cell column and antigen columns. When more than one sheet reads as an antigram (one lot per sheet), you choose which sheet to import; import the file again for each other lot. A vendor workbook imported from **Download…** uses the first antigram sheet, and the panel notes name the sheet and how many antigram sheets the workbook had.
- **PDF antigrams:** HemoIQ reads the table from the PDF's text, page by page. A page without its own header row continues the columns of the page before. Rows that start with a number but hold too little typing, such as footnotes, are skipped. A blank under an antigen is stored as NT, never negative. The panel details are pre-filled with the lot and expiry found in the PDF, and the import review lists what could not be read. A scanned (image-only) PDF cannot be read this way.
- **Download…** opens the vendor catalog, or lets you import a vendor PDF or CSV you already have.
- After an import, the review dialog lets you **Activate now** or **Keep inactive**. You can also select an inactive lot later and click **Activate**.
- **Antigen coverage at activation:** activating a lot compares it with the previous lot from the same vendor and product line. The prompt lists antigens the previous lot typed on every cell but this lot types on fewer cells, or none, for example "Fya (2 of 3 cells)". Antigens on the ACS list are named, because fewer cells will be available to rule them out. Untyped cells stay NT and are never used as antigen-negative. If you activate anyway, from the Panels tab or **Activate now** after an import, the audit log records the gaps and the previous lot.
- **Artifact** opens the retained import file and its SHA-256 hash.
- **Export** saves the selected antigen grid as CSV. **Antigram** saves a bench-copy PDF that leaves out an antigen column that is NT on every cell. A cell that is NT in a shown column prints NT. A typed minus stays a minus.

## Antigen grid

The grid on the right is the antigram. Press **Edit** before changing it.

Each antigen value is one of **+**, **-**, **++** (homozygous) or **NT** (not tested). HemoIQ stores nothing else: a value such as 0 or w is refused with the cell and antigen named, and an import lists such values in its review instead of storing them.

- Click a cell, or press Space or Enter, to cycle **NT → + → ++ → −**. Antigens without an antithetical pair skip ++.
- Press **+**, **−** or **N** to set the current cell to +, − or NT directly.
- **Fill NT with −** types every NT cell in the selected antigen column as negative, skipping the autocontrol. For a new lot, enter the positives from the vendor antigram, then fill each column the antigram lists. Leave antigens the antigram does not list as NT. Nothing is stored until **Save**, which audits each change.
- A new cell starts as NT. Green is + or ++. Light gray is a typed −. NT means the antigen was not typed, which is not the same as negative.
- An antigen column that is NT on every cell is hidden. Press **Edit** to show those columns and type them. Save or Cancel hides them again if they are still NT.
- Drag column headers to reorder while editing.
- **Save** writes the grid (Ctrl+S does the same on this tab). **Cancel** leaves edit mode without saving.

**Add antigen…** adds a non-standard antigen from the warehouse catalog to this panel only. Every cell starts as NT (not tested), so analysis treats the antigen as unknown until you type each cell with **Edit**; a new column is never assumed negative. **Remove antigen…** drops one of those extra columns. If any cell is typed for that antigen and the lot holds test history, removal is refused because the typing is evidence behind past results; mark wrong values NT with **Edit** instead. Adding, removing, and reordering antigen columns are recorded in the audit log. **Compare…** diffs this antigram against another stored lot.

Antigen typing on the grid is the profile analysis uses. A blank or NT antigen is not treated as negative.

## Selected cell inventory

**Selected cell inventory**, below the panel list, keeps single cells and rare-cell vials that are not part of a full panel, for example a Jk(a-b-), Lu(b-), K+k- or Vel- cell from a reference lab. Expand it to see each cell's label, antigen profile, vials on hand, status, expiry and storage location. The header counts the cells in stock and any that are expired or expiring.

- **Add cell…** and **Edit…** open a form: cell label, antigen profile typed as text (`Jk(a-b-) K+ k- Fy(a+b-)`; names are case-sensitive, so K and k differ), special types, source, lot, expiry (yyyy-MM-dd), vials, location and notes. The form shows how the profile was read.
- **Use 1 vial** records one vial taken for testing. At zero the cell is marked **Used up**. An expired, used-up or inactive cell cannot be used.
- **Mark used up**, **Mark expired** and **Reactivate** set the status.
- **Find** takes a profile (`Jk(a-b-)`, `K+ k-`) or words in the label, source, lot, location or notes. **In stock only** hides cells that are used up, expired or out of vials.

Every add, edit, vial use and status change needs a role that can record results and is written to the audit log with the values before and after.

Active cells that are expired or expire within the expiration warning are listed on the Worklist as **Expired selected cell** or **Expiring selected cell**.

On the Analysis tab, **Selected Cells** also lists the in-stock inventory cells that would help separate the remaining candidates, scored the same way as panel cells. They are testing suggestions, not identifications.
