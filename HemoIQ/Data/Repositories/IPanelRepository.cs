using System;
using System.Collections.Generic;
using HemoIQ.Models;
using HemoIQ.Services;

namespace HemoIQ.Data.Repositories
{
    /// <summary>
    /// Reagent panels, their cells and typing, antigen display order, extra antigens, specimen-panel links, and cell search.
    /// Implemented by <see cref="DatabaseService"/>; depend on this narrower interface when a class
    /// needs only this area.
    /// </summary>
    public interface IPanelRepository
    {
        int AddPanel(string name, string? lotNumber, string? vendor,
            int numCells, string? expirationDate, bool includeAc, int startCell = 1, bool? isActive = null,
            string? catalogNumber = null, string? productLine = null, bool enzymeTreated = false,
            string? sourceUrl = null, string? sourceFormat = null, string? importedAt = null,
            string? specialNotes = null, string? sourceSha256 = null, string? sourceArtifactPath = null,
            bool startTypedNegative = false);

        Panel? GetPanel(int panelId);

        List<Panel> GetAllPanels();

        List<Panel> GetActivePanels();

        void UpdatePanel(int panelId, string name, string? lotNumber, string? vendor,
            int numCells, string? expirationDate, bool includeAc, int startCell = 1, bool isActive = true,
            string? catalogNumber = null, string? productLine = null, bool enzymeTreated = false,
            string? specialNotes = null, long? expectedRowVersion = null);

        Panel? FindPanelByVendorLot(string? vendor, string? lotNumber);

        void SetPanelVendorMetadata(int panelId, string? catalogNumber, string? productLine,
            bool enzymeTreated, string? sourceUrl, string? sourceFormat, string? importedAt,
            string? specialNotes, string? sourceSha256 = null, string? sourceArtifactPath = null);

        Panel? FindPriorVendorPanel(string? vendor, string? productLine, string? excludeLot);

        /// <summary>
        /// Activates or deactivates a panel. <paramref name="acknowledgedCoverage"/> records, on activation,
        /// the antigen-coverage gaps against the previous lot that the user reviewed and accepted.
        /// </summary>
        void SetPanelActive(int panelId, bool active, Services.ActivationCoverage? acknowledgedCoverage = null);

        /// <summary>How a panel has been used: linked specimens, recorded reaction rows, and
        /// linked specimens with a confirmed identification.</summary>
        PanelUsage GetPanelUsage(int panelId);

        /// <summary>
        /// Deletes a panel and, by cascade, its cells, runs and specimen links. Refused
        /// when the panel has recorded reactions or is linked to a confirmed
        /// identification, because that would erase test history; deactivate it
        /// instead. Linked specimens are recorded in the audit entry.
        /// </summary>
        void DeletePanel(int panelId);

        void AddPanelCell(int panelId, string cellNumber, bool typedNegative = false);

        List<PanelCell> GetPanelCells(int panelId);

        void UpdatePanelCellAntigen(int cellId, string antigen, string value);

        /// <summary>
        /// Differences between the stored cells of a panel and edited copies, one line per
        /// change, e.g. "Cell 3 Jka: + → 0" or "Cell 3 donor: A1 → A2".
        /// </summary>
        List<string> DescribePanelCellChanges(int panelId, IEnumerable<PanelCell> edited);

        /// <summary>
        /// Saves edited cell typing for a panel in one transaction and audits each change
        /// (<c>edit_panel_typing</c>). When the panel holds test history (recorded reactions
        /// or a confirmed identification), a reason is required, because the edit changes
        /// the evidence behind past results; the audit entry names the linked specimens.
        /// Returns the changes saved (empty when nothing changed). Cells that carry a row version are
        /// refused with <see cref="ConcurrencyConflictException"/> when they changed since they were read.
        /// </summary>
        List<string> SavePanelCellEdits(int panelId, IReadOnlyList<PanelCell> edited, string? reason = null);

        /// <summary>
        /// Writes one cell's typing directly, without an audit entry. Refused when the panel was used
        /// for a confirmed identification: such edits must go through <see cref="SavePanelCellEdits"/>,
        /// which requires a reason and audits the change.
        /// </summary>
        void UpdatePanelCell(PanelCell cell);

        void UpdatePanelCellMetadata(int cellId, string? donorId, string? rhPhenotype, string? specialTypes);

        void DeletePanelCells(int panelId);

        /// <summary>Replaces every cell on a panel in one transaction; a failure keeps the old cells.</summary>
        void ReplacePanelCells(int panelId, IReadOnlyList<PanelCell> cells);

        void CopyPanelCells(int sourcePanelId, int targetPanelId);

        List<string> GetPanelAntigenOrder(int panelId);

        List<string> GetPanelDisplayAntigens(int panelId);

        /// <summary>
        /// Antigens this panel actually types. A saved import order is the sheet
        /// set. Otherwise any antigen with a +/− on at least one cell is typed.
        /// Missing / NT values are not invented as negatives.
        /// </summary>
        List<string> GetPanelTypedAntigens(int panelId);

        /// <summary>
        /// Saves a panel's antigen display order, audited (<c>set_antigen_order</c>) when a
        /// previously saved order changes. Order affects display only, not analysis.
        /// </summary>
        void SetPanelAntigenOrder(int panelId, IReadOnlyList<string> antigens);

        void CopyPanelAntigenOrder(int sourcePanelId, int targetPanelId);

        List<string> GetPanelExtraAntigens(int panelId);

        List<string> GetExtraAntigensForPanels(IEnumerable<int> panelIds);

        bool PanelHasExtraAntigen(int panelId, string antigen);

        /// <summary>
        /// Adds an extra (warehouse) antigen column to a panel. Cells start as NT (not
        /// tested), so the antigen stays out of analysis until it is typed; it is never
        /// assumed negative. Audited when the column is new.
        /// </summary>
        void AddPanelExtraAntigen(int panelId, string antigen);

        /// <summary>
        /// Removes an extra antigen column and its typing. Refused when the panel holds
        /// test history and any cell is typed for the antigen, because that typing is
        /// evidence behind past results. Audited with the removed values.
        /// </summary>
        void RemovePanelExtraAntigen(int panelId, string antigen);

        void LinkSpecimenPanel(string specimenId, int panelId);

        void UnlinkSpecimenPanel(string specimenId, int panelId);

        /// <summary>
        /// Every panel each specimen was tested on (linked panels and panel runs), keyed by
        /// accession, in one query for Search. Each entry is (name, vendor, lot), ordered by name.
        /// </summary>
        Dictionary<string, List<(string Name, string? Vendor, string? Lot)>> GetPanelsBySpecimen();

        List<Panel> GetSpecimenPanels(string specimenId);

        /// <summary>
        /// Extra-antigen columns typed "-" on every cell (two or more) whose typing has no
        /// record of being entered or verified: no <c>add_extra_antigen</c> entry (columns
        /// added since that entry exists start as NT), no audited typing edit for the
        /// antigen, and no <c>verify_extra_antigen</c> entry. These are likely the old
        /// automatic negative default rather than real typing.
        /// </summary>
        List<(Panel Panel, string Antigen, int Cells)> FindUnverifiedAllNegativeExtraAntigens();

        /// <summary>
        /// Records that a person checked an all-negative extra-antigen column against the
        /// antigram and it is correct. Needs the supervisor-review permission. Changes no
        /// typing; only the audit log and the Worklist.
        /// </summary>
        void VerifyExtraAntigenTyping(int panelId, string antigen);

        List<(Panel panel, PanelCell cell)> SearchCellsByProfile(
            Dictionary<string, string> antigenCriteria,
            string? positiveZygosity = null);

        // ── Selected-cell inventory (DatabaseService.SelectedCells.cs) ──

        /// <summary>Every selected cell in the inventory, or only active ones.</summary>
        List<SelectedCellVial> GetSelectedCells(bool activeOnly = false);

        SelectedCellVial? GetSelectedCell(int id);

        /// <summary>Adds a selected cell. Validated, needs RecordResults, audited (<c>add_selected_cell</c>).</summary>
        int AddSelectedCell(SelectedCellVial vial);

        /// <summary>Saves edits to a selected cell. Validated, needs RecordResults, audited with before and after.</summary>
        void UpdateSelectedCell(SelectedCellVial vial, string? reason = null);

        /// <summary>Records vials used; refuses inactive, expired or short stock. Audited (<c>use_selected_cell</c>). Returns vials left.</summary>
        int UseSelectedCellVials(int id, int vials, string? specimenId = null, string? reason = null);

        /// <summary>Sets active, used_up or expired. Audited (<c>set_selected_cell_status</c>).</summary>
        void SetSelectedCellStatus(int id, string status, string? reason = null);
    }
}
