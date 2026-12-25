# Audit log

**Tools → Audit Log** shows the append-only record of clinical actions. Events are never edited or deleted in this window.

Columns:

- **UTC** — when the event was recorded, in Coordinated Universal Time.
- **Operator** — the Windows login that recorded the action. Lab initials used on Confirm ID stay in the exported before-and-after detail.
- **Action** — what happened, such as confirming or clearing an identification, or saving a reaction.
- **Type** — the kind of record, such as a specimen.
- **Entity** — which record the event refers to.
- **Reason** — the text entered when a reason was required, including the reason from **Clear** on a confirmed ID.

**Find** narrows the newest 5,000 events by accession, action, Windows login, record type, or reason. **Export CSV…** saves those visible rows as a spreadsheet. **Close** returns to the main window. **Help** opens this chapter.

The log is a history of actions taken in the application. It is not the clinical report. Use **Reports** for the identification document, and use this dialog when you need to see who confirmed or cleared an ID and why.

**Tools > Verify Audit Log…** checks that no entry was edited, deleted or inserted outside HemoIQ. Each entry carries a hash of its content and of the entry before it; the check reports the first entry that fails, and is itself recorded. See **Security, backups and de-identified export**.
