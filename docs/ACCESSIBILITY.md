# HemoIQ accessibility

This page records what HemoIQ does for people who use a screen reader, the keyboard only, Windows
high contrast or larger text, how it is checked, and the gaps that remain. It covers improvement
items #31 (themes), #40 (localization) and #41 (accessibility).

HemoIQ is a WPF application. Screen readers (Narrator, NVDA, JAWS) read it through UI Automation.

## What is checked automatically

Each check below runs with every build (`dotnet test`). A failure names the control or file.

| Check | Test | What it fails on |
|---|---|---|
| Accessible names in every tab | `AccessibilityGuardTests.EveryViewControl_HasAnAccessibleName` | The main window is laid out off-screen, never shown. Every tab and inner tab is visited. It fails on a visible, focusable Button, TextBox, ComboBox, CheckBox, RadioButton, DatePicker, PasswordBox, ListBox or DataGrid that has no name. A name is what the automation peer reports: `AutomationProperties.Name`, a `LabeledBy` label, or the control's own text. |
| Accessible names in dialogs | `AccessibilityGuardTests.EveryDialogControl_HasAnAccessibleName` | The same check for 31 dialogs, each shown off-screen and closed again. |
| Access keys in the menu | `AccessibilityGuardTests.EveryMenuItem_HasAnAccessKey` | A main-menu item without an underlined letter, or two top-level menus sharing a letter. The help topic titles under **Help > Topics** are built at run time and are exempt. |
| No double-click-only actions | `AccessibilityGuardTests.EveryDoubleClickAction_HasAKeyboardRoute` | A `MouseDoubleClick` in XAML that has neither `a11y:KeyboardActivation.EnterOpens="True"` nor a reviewed keyboard route. |
| Status announcements | `AccessibilityGuardTests.StatusBar_AlertsAndBusyText_AreLiveRegions` | The status text, alert button text or busy text is not a polite live region. |
| Text size 150 % | `AccessibilityGuardTests.TextSize_At150Percent_...` | Window, menu and status-bar text does not scale, or a tab fails to lay out at 150 %. |
| Contrast | `ThemeTests.TextAndClinicalColours_MeetWcagAA` | A text or background pair in the Light, Dark or High contrast theme is below 4.5:1 (WCAG 2.1 AA). There are about 60 pairs, among them every reaction grade, the heat map, the status chips and the alert banners. |
| Meaning without colour | `ThemeTests` + this page | The heat map, grades and worklist always show text (✕, +, grade, category name) as well as colour. |
| Every theme lays out | `ThemeRenderingTests` | Any tab of the main window fails to lay out in Light, Dark, High contrast or Windows high contrast. |
| UI Automation tree (round 2 #37) | `AutomationTreeAuditTests` | Walks the automation tree that Narrator and NVDA read (`AutomationPeer.GetChildren`) for every main tab, inner tab and dialog. Fails on a focusable element of any type (tabs, tree views, grid splitters, document viewers, status bar, not only the controls above) without a name; a focusable element whose control type is Custom, Pane or Group, except where that type is correct (scroll viewers, expanders, group boxes, and WPF's DatePicker); a list, tree or combo item read as a .NET type name; any explicit `TabIndex`; and a Tab order that goes back up the screen between two fields of the same panel. A probe test checks that the audit finds each of these. |

Reviewed exceptions are listed in each test, with the reason. There are none for accessible names today.

## What was done

- **Names.** About 200 text boxes, combo boxes, date pickers, lists and grids now have
  `AutomationProperties.Name`. The name is taken from the label beside the control, for example
  "Accession Number" or "Expiration Date". Grids are named after what they list, for example
  "Suspected antibodies" or "Worklist items". Count cards and heat-map boxes already had names and
  help text. In code-built dialogs (Selected cell) the caption is the name.
- **Grids.** Rows are read as their cell text. Columns have text headers. The Typing column header in
  Panels is a text block with a tool tip, not a picture.
- **Keyboard.**
  - Every list or grid that opens a row on double-click also opens it on **Enter**
    (`a11y:KeyboardActivation.EnterOpens`). This covers Specimens, Home recent specimens, Analysis
    suspected antibodies, the Analytics drill-down, Search investigations, Select panel and Training
    cases.
  - The Worklist and Search results already handled Enter.
  - The Reactions grid menu opens with **Shift+F10** or the **Menu** key. WPF provides this for every
    context menu.
  - The Panels antigen grid is edited with **+**, **−**, **N**, **Enter** and **Space**.
  - There is no drag and drop.
- **Announcements.** The status bar text, the alert button and the busy indicator are polite live
  regions (`a11y:LiveRegion.Setting="Polite"`). When their text changes, HemoIQ raises
  `LiveRegionChanged`, so a screen reader reads, for example, "Analysis complete" or
  "2 specimens expired" without moving focus.
- **Focus.** Light keeps the Windows focus rectangle. Dark and High contrast draw a 2 px focus ring
  in the theme's `FocusBorder` colour, which is at least 3:1 against the background. Windows high
  contrast uses the system focus colours.
- **High contrast.**
  - When Windows high contrast is on, HemoIQ uses the Windows system colours unchanged, whatever theme
    is chosen.
  - **Preferences > Theme > High contrast** gives a black theme with white, yellow and green text for
    labs that want it without changing Windows.
  - Clinical colours (grades, heat map, ruled out) map to system roles, and their meaning is
    always also given in text.
- **Text size.**
  - HemoIQ follows **Settings > Accessibility > Text size** (100 to 225 %), which WPF does not do by
    itself.
  - The base font size of every window, and the menu, status bar and tool tip fonts, are multiplied by
    that factor.
  - The change applies without a restart.

## Keyboard map

| Keys | Action |
|---|---|
| **Alt** or **F10** | Move to the menu bar. The underlined letter opens a menu: **F**ile, **E**dit, **T**ools, **H**elp. |
| **Ctrl+K** | Command palette. Every command and every tab ("Show the Analytics tab"). **Up** and **Down** choose, **Enter** runs, **Esc** closes. |
| **Ctrl+G** | Go to box: accession, panel lot or MRN, then **Enter**. |
| **Ctrl+S / Ctrl+R / Ctrl+N** | Save the tab, refresh all, new item. |
| **Ctrl+Tab / Ctrl+Shift+Tab** | Next and previous tab, when focus is in a tab control. |
| **Tab / Shift+Tab** | Next and previous control, in reading order. |
| **Enter** | Open the selected row in a list or grid. In a dialog, the default button. |
| **Esc** | Cancel a dialog, or close the palette. |
| **Shift+F10** or **Menu** key | Context menu (Reactions grid). |
| **Space** | Toggle a check box or press a button. |
| **F1** | Help for the control or tab with focus. |
| Reaction grid | **0–4**, **W**, **M**, **H**, **N**; **Enter** moves on; **Ctrl+Z / Ctrl+Y**. |
| Panel antigen grid | **+**, **−**, **N**, **Enter / Space** to cycle. |

## Known gaps

- **Menus and scroll bars in Dark** (fixed, round 2 #36). The menu bar, drop-down menus, context
  menus, scroll bars, tooltips and separators are drawn by `Themes/ControlStyles.xaml` in the Dark
  and built-in High contrast themes, so they follow the theme. Light keeps the Windows look, and
  under Windows high contrast no styles are applied.
- **Fixed font sizes.** Headings, count-card numbers and some report previews set their own font
  size, so they do not grow with the Windows text size. At 175 % and above some fixed-width dialogs
  wrap or clip long labels.
- **Tab order** follows the order of controls in each file, and no view sets `TabIndex`. The UI
  Automation audit checks that, within each panel, Tab does not go back up the screen. It cannot
  judge an order that is legal but unhelpful (for example, from a filter row straight to the Save
  button); that is part of the manual script below.
- **Faint text.** `FaintText` (#78909C, Light) is 3.3:1 on white. It is used only for hints and
  placeholder text and is excluded from the AA check.
- **Charts.** ScottPlot charts are pictures to a screen reader. The same figures are in the table
  beside each chart (Analytics counts, titer history).
- **No session with a screen reader yet** (round 2 #37 is Partial). The UI Automation audit is the
  automated half: names, control types, item text and Tab order. Whether names make sense when
  heard, and whether announcements come at the right time, needs a person. Run the script below
  before validation and record the result here.
- **Localization.** Every view and dialog is translatable; English, a draft Spanish translation (not yet
  clinically reviewed) and pseudo-localization are offered. The accessibility tests also run in Spanish
  and pseudo-localization. Clinical text stays English. See `developer-conventions.md`.

## Manual screen-reader test script (Narrator and NVDA)

Run once with **Narrator** (Windows + Ctrl + Enter) and once with **NVDA** (current release, default
settings), on a test database (Tools > Demo data, or a training copy), never on live patient data.
Use the keyboard only. For each step, record Pass or Fail, the screen reader and version, and what
was heard if it was wrong. Fixes go in the view, and the audit test gains a check where possible.

| # | Do | Expect to hear or see |
|---|---|---|
| 1 | Start HemoIQ. Press Alt, then the arrow keys through **File**, **Tools** and **Help**. | Each menu and item by name, with its shortcut; submenus announced as such. |
| 2 | Ctrl+K, type "worklist", Enter. | The command palette's search box by name, then the result, then "Worklist" tab selected. |
| 3 | Tab through the Worklist filter, list and buttons. | Every control named; the list announces the number of items and each item's category and title (not a type name). |
| 4 | Open the notifications bell (Tab to it, Enter). Tab to an item's **Open** button, Enter. | "Notifications, N items"; each Open and Dismiss button with the item's title; the target screen selected. Escape closes the list and returns to the bell. |
| 5 | Specimens tab: Tab to the specimen list, arrow down, Enter. | Each row's accession; the Specimen record dialog title and its section tabs ("Specimen sections"). |
| 6 | Reactions tab: select a specimen and panel, Load Reactions. Turn on **Keyboard grading** (Tab to it, Space). In the grid type `0 w 1+ 2+ NT`. | The check box state; each phase cell's grade as it is entered; focus moving across the phases and to the next cell. Backspace moves back one cell. Ctrl+Z is announced in the status bar. |
| 7 | Save & Analyze. | "Analysis complete" (or the status text) announced politely, without moving focus. |
| 8 | Analysis tab: Tab to **Analysis sections**, arrow through the inner tabs. On Suspected Antibodies, arrow through the rows. | Each section name; each candidate row. The row tooltip (Explain Analysis text) is reachable with Narrator + 0 / NVDA + Tab where the reader supports it. |
| 9 | Confirm the identification: on Suspected Antibodies press Enter on a row to add it to **Final ID**, Tab to the confirm button, confirm, and answer any reason prompt. | Each field and button named; the confirmation and any warning or reason dialog read in full. |
| 10 | Tools > Preferences: Tab through every field to Save. Turn on **Touch mode**, Save. | Every field named in screen order; no jump back up the dialog. Touch mode: larger targets, nothing unnamed. |
| 11 | Tools > Lab Setup Wizard: Next and Skip this step through all five steps, then Skip setup. | "Step n of 5" and each field; Next and Finish named; the wizard closes. |
| 12 | Help > Topics: arrow through the topic tree, Tab to the text. | "Help topics", each topic's title (not a type name), then "Help text" and the topic read as a document. |
| 13 | Let the session lock (Preferences, session lock after 1 minute idle), then unlock. | The lock screen's prompt and field announced; focus returns to the window. |
| 14 | Repeat steps 3, 6 and 8 in the Dark and High contrast themes and at 150 % text size. | The same names; nothing clipped or invisible. |

Results:

| Date | Reader and version | Steps passed | Notes |
|---|---|---|---|
| (not yet run) | | | |

