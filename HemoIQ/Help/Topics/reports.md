# Reports

The Reports tab previews a text report and can copy, print, or export it. Every report begins with the product name, version, and intended-use statement. That statement stays on the preview.

## Choose a report

The **Report** list has eight types:

1. **Specimen Summary** — one accession, its clinical context, linked panels, and final ID. Suspected and ruled-out rows follow the current analysis, not an older saved list. When a counted cell's check cell is 0, that ruled-out line names the cell and says the check cell did not react. A counted cell at CC 2+ keeps the count only. Requires a specimen.
2. **Panel Summary** — one lot’s identity, typing completeness and antigen grid. Requires a panel. If the lot has untyped cells, partially typed antigens, or a lot number stored on another panel, a **Data quality (review before use)** section lists them. These are the same checks the Worklist uses.
3. **Analysis Results** — the current analysis for one specimen, including pattern evidence when a panreactive or autoantibody pattern is present. When autoadsorption leaves cells reactive, that residual comparison is included. Suspected and ruled-out rows follow that analysis. An older saved list is not printed. When a counted cell's check cell is 0, that ruled-out line names the cell and says the check cell did not react. A counted cell at CC 2+ keeps the count only. Requires a specimen.
4. **All Specimens** — every specimen in the database.
5. **All Panels** — every panel lot, with its typing completeness. The name, lot, vendor, cell count, and expiration stay in their own columns, including when the name is long.
6. **Clinical Identification** — the identification report for one specimen, including the confirmed ID when you have confirmed one. A panreactive or autoantibody workup also lists the pattern evidence. Explain citations name the run, so a supporting cell on an autoadsorbed aliquot is not read as the untreated reaction. That wording is evidence, not a diagnosis. An ordinary alloantibody report does not add that block. Requires a specimen. When two or more antibodies are called, the interpretation includes a **Multiple-antibody separation** section. It shows each antibody's isolated reactive cells against the required number, marked **SHORT** when they fall short, or the exemption. After confirmation it checks the confirmed antibodies; before confirmation it checks the suspected antibodies that meet the ID rule.

Panel Summary, Panel Antigram, and the antigen grid on Clinical Identification leave out an antigen that is NT on every cell. A cell that is NT in a column typed on another cell prints NT. A typed minus stays a minus. The stored panel order is unchanged, and Edit on the Panels tab still shows the full order.
7. **Panel Antigram** — the bench antigram for one lot. Requires a panel.

8. **Pending Work** — specimens and panels that still need attention. It does not ask for a specimen or a panel.

**Find** filters the specimen list by accession, type, phenotype, notes, or final ID. **Specimen** or **Panel** appears only for the report types that need one.

## Send it out

- **Copy** puts the full preview on the clipboard.
- **Print** prints the preview. Ctrl+P does the same while this tab is open.
- **Export CSV** saves a spreadsheet. Availability depends on the report type. Specimen and panel lists, and the single-specimen and single-panel summaries, export as CSV. Specimen Summary CSV uses the same current ruled-out list as the preview. When a counted cell's check cell is 0, the CheckCell column names that cell. A counted cell at CC 2+ leaves that column blank.
- **Export PDF** saves a PDF. Clinical Identification and Panel Antigram use a landscape page.

The preview is read-only. To change what it says, update the specimen, the panel, the grades, or the confirmed ID, then return to this tab. The preview refreshes when you change the report type or the selected specimen or panel. Changing the report updates the status line to name that report.

**Help** opens this chapter.

## Report record

Every **Print**, **Export PDF**, and **Export CSV** is written to the audit log. The record holds the report type, the output, the file name, the software version, and a SHA-256 fingerprint of exactly what was issued. Specimen reports also record the confirmed identification and supervisor review at that moment, and appear on the specimen's Timeline, for example *Report exported to PDF: Clinical Identification (A123.pdf); ID at issue: anti-E; fingerprint 3F2A…*. Panel reports appear in the panel's audit history. An export that fails writes no record.

The record also holds the report layout version (for example `T-1A2B3C4D`) from **Preferences > Report template**, which is printed in the Clinical Identification header too.

If a Clinical Identification report was issued and the identification was later cleared and confirmed again, the specimen's status says **Reissue the Clinical Identification report** until a new one is printed or exported.

A Clinical Identification report for a specimen whose identification was ever cleared is marked in its header:
- **AMENDED REPORT** when an identification is confirmed again. Under the final identification, an **Amendment history** lists each earlier identification in order: what it was, who confirmed it and when, who cleared it and when, and the reason given.
- **PREVIOUS IDENTIFICATION WITHDRAWN** when no identification is confirmed now. The same history appears in the interpretation.

Below the history, **Superseded reports** lists each Clinical Identification report printed or exported before the identification was last cleared. Each entry shows when it was issued, how (print, PDF or CSV) and the file name, who issued it, the identification it carried, and the start of its fingerprint, so those copies can be found and recalled or marked superseded. Reports issued after the clear are not listed.

The history comes from the audit log, so the report and the log always agree.

## Recording who received a report

**Sent to** next to the Print and Export buttons is optional. Type who receives this copy, for example "Dr. Lee, 4 West, fax". It is recorded with the print or export in the audit log (up to 200 characters), shown on the investigation timeline, and listed with each superseded report, so everyone who received an identification that was later cleared can be notified. Leave it blank when the report is not being sent anywhere; the superseded list then says "recipient not recorded".

## Send to LIS

When an HL7 outbound folder is set in **Tools → Preferences**, HemoIQ sends the final identification to the laboratory information system (LIS) as an HL7 v2.5 ORU^R01 message. It writes one file per message to that folder, and the interface engine picks it up from there. Each file is named by its message control id, for example `HIQ26122409301512301.hl7`. HemoIQ writes it under a temporary name and renames it when it is complete, so the engine never reads a half-written file.

- **Automatically:** a message is sent when you confirm an identification on the Analysis tab, and again when a confirmed identification is cleared. A first confirmation has result status **F** (final). A confirmation that replaces a cleared one has status **C** (corrected). A clear also sends status **C**: the earlier antibody results are marked deleted, with the reason, and the message says that no identification is currently confirmed.
- **On demand:** **Send to LIS** appears next to **Copy** for the specimen reports. It sends the specimen's current result again, or its withdrawal if the identification was cleared. It needs the Record results permission.

The message carries the MRN, the patient's name, date of birth and sex as recorded, and the accession as the filler order number. It also carries the collection and received times, one antibody result for each identified antibody (local codes that keep the antigen's case, such as `ANTI-K` and `ANTI-k`), the interpretation comment, and the antigen-negative blood requirement from the patient record. It names who confirmed the identification. A message sent after the supervisor review (with **Send to LIS**) also names the reviewer; recording the review does not send a message by itself. A note states that HemoIQ is decision support and that its analysis is evidence, not a diagnosis.

A failed send (for example, an unreachable network folder) never undoes the confirmation. The status line says what happened, and the failure is listed in **Tools → LIS Message Log**. Fix the folder, then use **Send to LIS** to send the result again. Each message written or failed is recorded in the audit log (`lis_message_sent`, `lis_message_failed`) by control id and file name. The message content itself is not stored in HemoIQ.

## Bench worksheet and clinical workup

**Bench Worksheet** prints a blank grid for manual grading: the specimen header, each linked panel (or the selected one) with its antigen typing, blank IS / 37 / AHG / CC cells and the lab's extra phases, an autocontrol row and signature lines. It is not a result.

The Specimen Summary and Clinical Identification reports include a **Clinical workup and transfusion requirements** block: the antibody history card, the transfusion requirements, anti-CD38 therapy and RhIG doses, the specimen age, the warm-autoantibody plan and aliquots, the eluate interpretation, the critical-result calls and the grid review status.
