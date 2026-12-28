# Getting started

HemoIQ helps licensed immunohematology professionals document antibody-panel reactions and compute rule-out and probability statistics. A qualified professional must confirm identification. This software does not issue or release blood units and is not a substitute for licensed clinical judgment.

## How to open help

- Press **F1** to open help for the section you are in. On Analysis, F1 follows the inner tab that is selected.
- Click **Help** on a tab or dialog to open that section.
- Choose **Help → User Manual** to open this manual at the beginning.
- Choose **Help → Topics** to jump to any chapter.
- **Help → Keyboard Shortcuts** opens the shortcut list. **Help → About** shows the product name, version, and intended use.

The manual stays open while you work. Use **Find** to search titles and chapter text. **Print chapter** prints the page you are reading. **Print manual** prints every chapter in order. **Save manual** writes the whole manual, including the intended-use statement and the contents, as a PDF, a Markdown file, or plain text. **Close**, or Escape, dismisses the manual and leaves the screen you were on.

## A typical workup

1. Set **Tools → Preferences** for the lab name, identification cell rule, rule-out counts, and extra phases.
2. On **Panels**, add a lot or import one, review the antigram, and activate it.
3. On **Specimens**, add the accession and clinical context, then attach the panel.
4. On **Reactions**, enter grades and choose **Save & Analyze**.
5. On **Analysis**, review the evidence and **Confirm ID** with your initials.
6. On **Reports**, print or export the clinical identification report.

**Worklist** shows incomplete reactions, stale analyses, and specimens or panels that are expiring or expired. **Analytics** summarizes confirmed identifications. **Search** finds panel cells by antigen profile. **Rules** stores per-antibody rule-out overrides.

## Menus

- **File → Exit** closes the application after you confirm.
- **Edit → Save** (Ctrl+S) saves the antigen grid on Panels or the grades on Reactions.
- **Edit → Refresh All** (Ctrl+R) reloads every tab.
- **Edit → New Item** (Ctrl+N) adds a specimen, panel, or rule, depending on the tab.
- **Tools** opens Preferences, Purge Database, Open Archive, Audit Log, and Load Demo Data. It also has **Notifications**, the **Lab Setup Wizard** (see **Lab setup wizard**), and **Reset Layout**, which forgets your column widths, splitters, zoom, last tab and window position.

## Notifications

The bell at the top right shows how many things need attention: expired or expiring panel lots, an investigation that used an expired reagent, supervisor reviews and additional testing that are overdue, a failed or overdue backup, a data consistency problem, and an available update. Click it (or **Tools > Notifications**) for the list, most urgent first. **Open** goes to the screen for the item; **Dismiss** hides it for you only, on this workstation, until the problem changes (a new backup failure or a newer release shows again). **Show dismissed** brings them back. The list is built from the same items as the Worklist and the status-bar alert.

The first time the application starts, it shows the intended-use statement. The status bar at the bottom reports the result of the last action. Opening a screen replaces that line with a line for the screen you are looking at, so a worklist message does not stay on Search. Returning to Search shows the last search result again, including the homozygous or heterozygous wording.
