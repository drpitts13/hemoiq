# Home

Home is a read-only summary of the laboratory's work. Nothing on it changes data. It is the last tab, and HemoIQ opens on it at startup unless you clear **Open on the Home tab at startup** in Preferences (a setting for this workstation only).

Home refreshes in the background when you open it and whenever the Worklist refreshes while it is showing, for example after you save reactions or confirm an identification. **Refresh** reloads it now; the time of the last refresh is shown beside it.

## Work waiting

One card for each Worklist category: incomplete reactions, stale analyses, items expiring soon, expired items, and items to review. Click a card to open the Worklist showing only that category. On the Worklist, click the same card again, or **Show all**, to see every category.

## Investigations

- **Started**: investigations received in the period (the received date, or the date the specimen was added when no received date was recorded).
- **Confirmed**: final identifications confirmed in the period.
- **Awaiting review**: identifications confirmed in the period that have no supervisor review yet. It is counted only when **Require supervisor review** is on in Preferences.

**Today** is the current date. **This week** starts on Monday. Cancelled investigations are not counted.

## Alerts

- Expired panel lots, results recorded with an expired reagent, and data consistency findings are shown in red.
- Lots and specimens that expire within the Preferences warning period, and panel data issues (a duplicate lot or an untyped panel), are shown in gray.
- **Open** lists the matching items on the Worklist.
- The last time the data consistency check ran. It runs once a day by itself; when the last run is more than a day old the line says it is overdue. Run it now from **Tools > Data Consistency Report**.

## Your recent specimens

The specimens you added or changed most recently, from the audit log of the signed-in Windows login, newest first, with their investigation status and final identification. Double-click a row, or select it and choose **Open**, to show it on the Specimens tab.

## Quick actions

- **New specimen…** opens the Specimens tab and its new-specimen dialog.
- **Import panel…** opens the Panels tab and its panel import.
- **Search** opens the Search tab.

New specimen and Import panel are disabled for a view-only login. Press **Ctrl+K** anywhere for the command palette.
