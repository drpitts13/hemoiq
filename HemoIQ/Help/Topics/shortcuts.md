# Keyboard shortcuts

Press **F1** anywhere in the application to open help for the section you are in. On the Analysis tab, F1 follows the inner tab that is selected, such as Explain or Suspected Antibodies.

## Every tab

- **Ctrl+S** saves the current tab. On Panels it saves the antigen grid. On Reactions it saves grades without analyzing. Other tabs report that there is nothing to save.
- **Ctrl+R** refreshes every tab.
- **Ctrl+N** creates a new item for the tab you are on: a specimen, a panel, or a rule. Other tabs report that there is nothing to create.
- **Alt+F4** exits. You are asked to confirm.
- **Ctrl+G** moves to the **Go to** box. Type or scan an accession number, a panel lot, or a patient MRN and press **Enter** to open it.
- A barcode scanned while no text box or grid has focus opens the same way, so you can scan a tube label from any screen. Scanning into a text box still fills that box.
- **Ctrl+K** opens the command palette (also **Edit > Command Palette…**). Type part of a name: every menu command, every tab ("Show the Analytics tab"), **New specimen**, **Import panel antigram**, every help topic, and your recent specimens are listed, best match first. Letters in order also match, so "prf" finds Preferences. Type an accession, panel lot or MRN to get a **Go to** entry that opens it, as the Go to box does. **Up** and **Down** choose, **Enter** runs, **Esc** closes. Commands you cannot use now, for example without the needed role, are greyed out and say why; they do not run. Ctrl+K does nothing while HemoIQ is locked.

## Worklist

- **Enter** opens the selected row.
- Click a count card to filter to that category. Click it again to show all.

## Reports

- **Ctrl+P** prints the current report.

## Analytics

Use **From** and **To**, or the **30 days**, **90 days**, **12 months**, and **All time** buttons, to set the confirmation range.

## Reaction entry

- **0–4** writes the grade 0, 1+, 2+, 3+, or 4+.
- **W** writes w+. **M** writes MF. **H** writes hemolysis. **N** writes NT.
- **Enter** moves to the next phase, then to the next cell.
- **Ctrl+S** saves grades without analyzing.
- With **Keyboard grading** on, type whole grades (`0`, `w`, `1+` … `4+`, `MF`, `H`, `NT`); each moves to the next cell. **Backspace** goes back one cell. See **Reactions**.

## Grids and layout

- **Ctrl+mouse wheel**, **Ctrl+Plus** and **Ctrl+Minus** zoom the grid under the pointer or with focus (75 % to 200 %); **Ctrl+0** returns it to 100 %.
- Column widths and order, splitter positions, the tab you were on, grid zoom and the window's size and position are remembered for your Windows login. **Tools > Reset Layout** puts them all back to the defaults.

## Panel antigen grid

- Press **Edit** to enter antigen edit mode.
- Click a cell, or press **Enter** or **Space**, to cycle NT, +, ++, and −. Antigens without an antithetical pair skip ++.
- Green means the antigen is present (+ or ++). Light gray means it is absent (−).
- **Save** or **Cancel** leaves edit mode. Ctrl+S saves.

## Keyboard only and screen readers

- **Alt** or **F10** moves to the menu bar. Every menu item has an underlined letter, for example **Alt+T, P** for Tools > Preferences.
- **Tab** and **Shift+Tab** move between controls. **Ctrl+Tab** moves between tabs when a tab has focus. Ctrl+K and "Show the … tab" reach any tab.
- **Enter** opens the selected row in any list or grid that opens on a double-click: Specimens, Home, Analysis suspected antibodies, Analytics, Search, Select panel and Training cases.
- **Shift+F10** or the **Menu** key opens a context menu, such as the Reactions grid menu.
- Screen readers (Narrator, NVDA, JAWS) read each field by its label and each grid by what it lists. Changes to the status bar, the alert button and the busy indicator are read out without moving focus.
- HemoIQ follows the Windows **Text size** setting and Windows high contrast. See **Preferences > Theme and language**.
