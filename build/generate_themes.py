# HemoIQ theme generator: one table -> HemoIQ/Themes/{Light,Dark,HighContrast}.xaml and ThemeRoles.cs
# (the role of each brush key, used to build the Windows high-contrast theme from SystemColors).
# Usage: python build/generate_themes.py HemoIQ/Themes [pairs.txt]
# Add a brush: add a row below (key, role, Light, Dark, built-in High contrast, comment), run this,
# and use it in XAML as {DynamicResource Key}. ThemeTests checks that every theme has every key
# and that the listed text/background pairs reach WCAG AA (4.5:1).
# key, role, light, dark, highcontrast(built-in black), comment
# roles: bg, fill (clinical/status background), text, muted (secondary/greyed text), accent (emphasis text),
#        border, banner (strong coloured background), bannertext, scrim
import sys, os

T = [
 # ── Surfaces and text ──
 ("WindowBackground", "bg", "#FFFFFF", "#1E1E1E", "#000000", "Window and dialog background"),
 ("Text", "text", "#000000", "#E8E8E8", "#FFFFFF", "Default text"),
 ("PanelBackground", "bg", "#F5F7FA", "#262B31", "#000000", "Home cards and grouped panels"),
 ("NeutralBackground", "bg", "#ECEFF1", "#2C3238", "#000000", "Neutral cards and status strips"),
 ("PopupBackground", "bg", "#FFFFFF", "#252526", "#000000", "Command palette and pop-ups"),
 ("PopupBorder", "border", "#90A4AE", "#5A6A72", "#FFFFFF", "Command palette border"),
 ("OverlayScrim", "scrim", "#66000000", "#99000000", "#CC000000", "Dims the window behind the command palette"),
 ("HeadingText", "text", "#37474F", "#CFD8DC", "#FFFFFF", "Card labels and headings"),
 ("SubtleText", "muted", "#546E7A", "#A9BCC6", "#FFFFFF", "Hints and field captions"),
 ("FaintText", "muted", "#78909C", "#93A7B1", "#FFFFFF", "Time stamps and shortcuts (secondary)"),
 ("SecondaryText", "muted", "#555555", "#B4B4B4", "#FFFFFF", "Italic explanations"),
 ("BodyText", "text", "#333333", "#D6D6D6", "#FFFFFF", "Body text"),
 ("DimText", "muted", "#696969", "#ABABAB", "#FFFFFF", "Dialog introductions"),
 ("MutedText", "muted", "#808080", "#A0A0A0", "#FFFFFF", "Notes under options"),
 ("InactiveText", "muted", "#757575", "#8F8F8F", "#C0C0C0", "Out-of-stock and inactive rows"),
 ("Border", "border", "#CFD8DC", "#3F4A51", "#FFFFFF", "Card and box borders"),
 ("StrongBorder", "border", "#B0BEC5", "#55636B", "#FFFFFF", "Chart and dashboard card borders"),
 ("GridLine", "border", "#BDBDBD", "#4A4A4A", "#FFFFFF", "Heat map cell lines"),
 ("LightBorder", "border", "#D3D3D3", "#444444", "#FFFFFF", "Light borders"),
 ("Accent", "accent", "#1565C0", "#64B5F6", "#FFFF00", "Accent text and counts"),
 ("SelectedRow", "fill", "#E3F2FD", "#1B3A57", "#00264D", "Row found by a search"),
 ("SelectedCellBackground", "banner", "#1565C0", "#1E88E5", "#FFFF00", "Cell found by a search"),
 ("SelectedCellText", "bannertext", "#FFFFFF", "#000000", "#000000", "Text on the found cell"),
 # ── Meaning colours: information, warning, danger, success ──
 ("Info", "accent", "#0D47A1", "#90CAF9", "#00FFFF", "Treatment banner text"),
 ("InfoBackground", "fill", "#E3F2FD", "#0E2A44", "#000000", "Treatment banner"),
 ("InfoBorder", "border", "#1565C0", "#1E88E5", "#00FFFF", "Treatment banner border"),
 ("Danger", "accent", "#C62828", "#EF9A9A", "#FF8080", "Danger text"),
 ("DangerStrong", "accent", "#B71C1C", "#FFCDD2", "#FF8080", "Critical titer banner text"),
 ("DangerBorder", "border", "#C62828", "#E57373", "#FF8080", "Critical titer banner border"),
 ("DangerBackground", "fill", "#FFCDD2", "#4E1F22", "#4D0000", "Untyped panel or inconsistent status rows"),
 ("DangerBannerBackground", "fill", "#FDECEA", "#3A1B1D", "#000000", "Critical titer banner"),
 ("ErrorText", "accent", "#B22222", "#FF8A80", "#FF8080", "Validation messages"),
 ("Warning", "accent", "#A86400", "#FFB74D", "#FFFF00", "Separation short and typing issues (darkened from #B26A00 for 4.5:1)"),
 ("WarningStrong", "accent", "#FF4500", "#FF8A65", "#FFFF00", "Stale-analysis warning"),
 ("WarningBackground", "fill", "#FFF8E1", "#3B3216", "#000000", "Warning banners"),
 ("WarningBorder", "border", "#F9A825", "#C49000", "#FFFF00", "Warning banner border"),
 ("AlertWarningBackground", "fill", "#FFF3CD", "#463C14", "#3D3D00", "Status-bar alert and view-only session"),
 ("AlertWarningBorder", "border", "#E0C36A", "#8C7A2E", "#FFFF00", "Status-bar alert border"),
 ("AlertDangerBackground", "fill", "#F8D7DA", "#4A2226", "#4D0000", "Urgent alert"),
 ("AlertDangerBorder", "border", "#D9A0A6", "#8E4850", "#FF8080", "Urgent alert border"),
 ("Success", "accent", "#2E7D32", "#81C784", "#00FF00", "Success text"),
 ("SuccessBackground", "fill", "#E8F5E9", "#1C3520", "#002B00", "Success banner"),
 ("SuccessBorder", "border", "#2E7D32", "#43A047", "#00FF00", "Success banner border"),
 ("SaveFailedBackground", "banner", "#B71C1C", "#8E1B1B", "#800000", "Save & Analyze failed banner"),
 ("SaveSucceededBackground", "banner", "#1B5E20", "#1B5E20", "#004000", "Save & Analyze succeeded banner"),
 ("OnStatusText", "bannertext", "#FFFFFF", "#FFFFFF", "#FFFFFF", "Text on the save banners"),
 # ── Clinical meaning colours (always with a symbol or text as well) ──
 ("RuledOutText", "accent", "#C62828", "#EF9A9A", "#FF8080", "Ruled-out antigen header (also bold, with a tooltip)"),
 ("RuledOutNoteText", "accent", "#2E7D32", "#81C784", "#00FF00", "Ruled Out column on the Reactions grid"),
 ("RuledOutRowBackground", "fill", "#DCEDC8", "#25381C", "#002B00", "Reactions row that ruled something out"),
 ("DestroyedText", "muted", "#9E9E9E", "#8A8A8A", "#C0C0C0", "Antigen destroyed by treatment (also struck through)"),
 ("IncompleteRowBackground", "fill", "#BBDEFB", "#1A3550", "#00264D", "Reactions row with no grades yet"),
 ("ChangedBackground", "fill", "#FFF8E1", "#3B3216", "#3D3D00", "Changed row in a comparison"),
 ("MeetsRuleBackground", "fill", "#C8E6C9", "#1F3B22", "#002B00", "Suspected antibody that meets the identification rule"),
 ("RuleNotMetBackground", "fill", "#FFF8E1", "#3B3216", "#3D3D00", "Suspected antibody that does not yet meet the rule"),
 ("InvalidBackground", "fill", "#FFCDD2", "#4E1F22", "#4D0000", "Invalid check cell"),
 ("ExpiredBackground", "fill", "#FFCDD2", "#4E1F22", "#4D0000", "Expired specimen or panel lot"),
 ("ExpiringBackground", "fill", "#FFF9C4", "#3D3A14", "#3D3D00", "Expiring specimen or panel lot"),
 ("FinalCallBackground", "fill", "#E8F5E9", "#1C3520", "#002B00", "Specimen with a confirmed identification"),
 ("AntigenPositiveBackground", "fill", "#C8E6C9", "#1F3B22", "#002B00", "Antigen-positive typing cell"),
 ("AntigenNegativeBackground", "fill", "#F5F5F5", "#2A2A2A", "#000000", "Antigen-negative typing cell"),
 ("AntigenCellText", "text", "#424242", "#E0E0E0", "#FFFFFF", "Typing cell text"),
 ("AntigenSelectedBorder", "border", "#757575", "#BDBDBD", "#FFFF00", "Selected typing cell"),
 ("SlashStroke", "text", "#212121", "#E0E0E0", "#FFFFFF", "Rule-out slash over an antigen"),
 # Reaction grades: background and text per grade
 ("GradeZeroBackground", "fill", "#FFFFFF", "#1E1E1E", "#000000", "Grade 0 (non-reactive)"),
 ("GradeZeroText", "text", "#000000", "#E8E8E8", "#FFFFFF", ""),
 ("GradeWeakBackground", "fill", "#FFFDE7", "#3A3720", "#000000", "Grade w+"),
 ("GradeWeakText", "text", "#000000", "#FFF8E1", "#FFFFFF", ""),
 ("GradeOneBackground", "fill", "#FFF9C4", "#4A4519", "#000000", "Grade 1+"),
 ("GradeOneText", "text", "#000000", "#FFFDE7", "#FFFFFF", ""),
 ("GradeTwoBackground", "fill", "#FFB74D", "#8A5300", "#3D3D00", "Grade 2+"),
 ("GradeTwoText", "text", "#000000", "#FFFFFF", "#FFFFFF", ""),
 ("GradeThreeBackground", "fill", "#D32F2F", "#B71C1C", "#800000", "Grade 3+ (darkened from #E53935 for 4.5:1 with white text)"),
 ("GradeThreeText", "text", "#FFFFFF", "#FFFFFF", "#FFFFFF", ""),
 ("GradeFourBackground", "fill", "#B71C1C", "#7F0000", "#800000", "Grade 4+"),
 ("GradeFourText", "text", "#FFFFFF", "#FFFFFF", "#FFFFFF", ""),
 ("GradeMixedFieldBackground", "fill", "#E1BEE7", "#4A2F55", "#2B0040", "Grade MF"),
 ("GradeMixedFieldText", "text", "#000000", "#FFFFFF", "#FFFFFF", ""),
 ("GradeHemolysisBackground", "fill", "#880E4F", "#880E4F", "#4D0026", "Grade H"),
 ("GradeHemolysisText", "text", "#FFFFFF", "#FFFFFF", "#FFFFFF", ""),
 ("GradeNotTestedBackground", "fill", "#EEEEEE", "#333333", "#000000", "Grade NT"),
 ("GradeNotTestedText", "muted", "#616161", "#BDBDBD", "#C0C0C0", ""),
 # Heat map (exclusion matrix) roles; every role also has a symbol
 ("HeatRuledOutStrongBackground", "fill", "#81C784", "#2E6B32", "#004000", "Ruled out, homozygous"),
 ("HeatRuledOutBackground", "fill", "#C8E6C9", "#1F3B22", "#002B00", "Ruled out, heterozygous"),
 ("HeatConsistentStrongBackground", "fill", "#64B5F6", "#1F5A8C", "#003366", "Consistent with a suspect (suspected), homozygous"),
 ("HeatConsistentBackground", "fill", "#BBDEFB", "#1A3550", "#00264D", "Consistent with a suspect (suspected)"),
 ("HeatConflictingStrongBackground", "fill", "#FF8A65", "#8C3A1F", "#4D1A00", "Conflicting, homozygous"),
 ("HeatConflictingBackground", "fill", "#FFCCBC", "#4A2A20", "#330F00", "Conflicting"),
 ("HeatNotEvaluableBackground", "fill", "#E0E0E0", "#3A3A3A", "#262626", "Not evaluable"),
 ("HeatNeutralStrongBackground", "fill", "#F5F5F5", "#2A2A2A", "#000000", "No role, homozygous"),
 ("HeatNeutralBackground", "fill", "#FFFFFF", "#1E1E1E", "#000000", "No role"),
 ("HeatText", "text", "#000000", "#F0F0F0", "#FFFFFF", "Heat map text"),
 # Training banner and lock screen
 ("TrainingBannerBackground", "banner", "#6A1B9A", "#6A1B9A", "#800080", "Training mode banner"),
 ("TrainingBannerText", "bannertext", "#FFFFFF", "#FFFFFF", "#FFFFFF", ""),
 ("LockOverlayBackground", "banner", "#263238", "#101417", "#000000", "Inactivity lock screen"),
 ("LockOverlayText", "bannertext", "#FFFFFF", "#FFFFFF", "#FFFFFF", ""),
 ("LockOverlaySubtleText", "bannertext", "#CFD8DC", "#B0BEC5", "#FFFFFF", ""),
 # Worklist status cards and rows
 ("StatCardLabel", "text", "#5D4037", "#D7CCC8", "#FFFFFF", "Worklist card labels"),
 ("StatusIncomplete", "accent", "#E65100", "#FFB74D", "#FFFF00", "Incomplete reactions"),
 ("StatusIncompleteBackground", "fill", "#FFECB3", "#45391A", "#3D3D00", ""),
 ("StatusStale", "accent", "#EF6C00", "#FFA270", "#FFFF00", "Stale analysis"),
 ("StatusStaleBackground", "fill", "#FFE0B2", "#47331C", "#3D2600", ""),
 ("StatusExpiring", "accent", "#F9A825", "#FFD54F", "#FFFF00", "Expiring"),
 ("StatusExpiringBackground", "fill", "#FFF9C4", "#3D3A14", "#3D3D00", ""),
 ("StatusExpired", "accent", "#C62828", "#EF9A9A", "#FF8080", "Expired"),
 ("StatusExpiredBackground", "fill", "#FFCDD2", "#4E1F22", "#4D0000", ""),
 ("StatusReview", "accent", "#0277BD", "#81D4FA", "#00FFFF", "Awaiting review"),
 ("StatusReviewBackground", "fill", "#E1F5FE", "#123247", "#00264D", ""),
 ("StatusTiter", "accent", "#6A1B9A", "#CE93D8", "#FF80FF", "Critical titer"),
 ("StatusTiterBackground", "fill", "#F3E5F5", "#35213D", "#2B0040", ""),
 # Analytics stat cards
 ("StatBlue", "accent", "#1565C0", "#64B5F6", "#00FFFF", ""),
 ("StatBlueBackground", "fill", "#E3F2FD", "#0E2A44", "#000000", ""),
 ("StatBlueBorder", "border", "#90CAF9", "#1E5A8C", "#00FFFF", ""),
 ("StatCyan", "accent", "#00838F", "#4DD0E1", "#00FFFF", ""),
 ("StatCyanBackground", "fill", "#E0F7FA", "#0C3236", "#000000", ""),
 ("StatCyanBorder", "border", "#80DEEA", "#16707A", "#00FFFF", ""),
 ("StatGreen", "accent", "#2E7D32", "#81C784", "#00FF00", ""),
 ("StatGreenBackground", "fill", "#E8F5E9", "#1C3520", "#000000", ""),
 ("StatGreenBorder", "border", "#A5D6A7", "#2E6B32", "#00FF00", ""),
 ("StatOrange", "accent", "#EF6C00", "#FFA270", "#FFFF00", ""),
 ("StatDeepOrange", "accent", "#E65100", "#FF9E40", "#FFFF00", ""),
 ("StatOrangeBackground", "fill", "#FFF3E0", "#3D2A14", "#000000", ""),
 ("StatOrangeBorder", "border", "#FFCC80", "#8C5A1F", "#FFFF00", ""),
 ("StatPurple", "accent", "#6A1B9A", "#CE93D8", "#FF80FF", ""),
 ("StatPurpleBackground", "fill", "#F3E5F5", "#35213D", "#000000", ""),
 ("StatPurpleBorder", "border", "#CE93D8", "#6A3A7A", "#FF80FF", ""),
 ("StatRed", "accent", "#C62828", "#EF9A9A", "#FF8080", ""),
 ("StatRedBackground", "fill", "#FFEBEE", "#3A1B1D", "#000000", ""),
 ("StatRedBorder", "border", "#EF9A9A", "#8E3A3A", "#FF8080", ""),
 # Search antigen chips
 ("ChipBackground", "fill", "#EEEEEE", "#333333", "#000000", "Any"),
 ("ChipText", "text", "#424242", "#E0E0E0", "#FFFFFF", ""),
 ("ChipBorder", "border", "#BDBDBD", "#5A5A5A", "#FFFFFF", ""),
 ("ChipPositiveBackground", "fill", "#C8E6C9", "#1F3B22", "#002B00", "Antigen +"),
 ("ChipPositiveText", "accent", "#1B5E20", "#A5D6A7", "#00FF00", ""),
 ("ChipPositiveBorder", "border", "#43A047", "#43A047", "#00FF00", ""),
 ("ChipNegativeText", "muted", "#616161", "#BDBDBD", "#FFFFFF", "Antigen −"),
 ("ChipNegativeBorder", "border", "#9E9E9E", "#8A8A8A", "#FFFFFF", ""),
 # Charts (ScottPlot)
 ("ChartBackground", "bg", "#FFFFFF", "#1E1E1E", "#000000", "Chart figure"),
 ("ChartText", "text", "#000000", "#E0E0E0", "#FFFFFF", "Chart axes, ticks and titles"),
 ("ChartGrid", "border", "#1A000000", "#33FFFFFF", "#80FFFFFF", "Chart grid lines"),
 ("ChartSeries0", "accent", "#1565C0", "#64B5F6", "#FFFF00", "Chart series colours"),
 ("ChartSeries1", "accent", "#C62828", "#EF9A9A", "#FF8080", ""),
 ("ChartSeries2", "accent", "#2E7D32", "#81C784", "#00FF00", ""),
 ("ChartSeries3", "accent", "#EF6C00", "#FFB74D", "#FFA500", ""),
 ("ChartSeries4", "accent", "#6A1B9A", "#CE93D8", "#FF80FF", ""),
 ("ChartSeries5", "accent", "#00838F", "#4DD0E1", "#00FFFF", ""),
 ("ChartSeries6", "accent", "#AD1457", "#F48FB1", "#FFC0CB", ""),
 ("ChartSeries7", "accent", "#5D4037", "#BCAAA4", "#FFFFFF", ""),
 ("ChartSeries8", "accent", "#455A64", "#B0BEC5", "#C0C0C0", ""),
 ("ChartSeries9", "accent", "#9E9D24", "#E6EE9C", "#80FF80", ""),
 ("ChartCritical", "accent", "#99FF0000", "#CCFF6E6E", "#FFFF0000", "Critical titer line"),
 # Control chrome used by the dark and high-contrast control styles (Light uses the Windows styles)
 ("ControlBackground", "bg", "#DDDDDD", "#3A3D41", "#000000", "Buttons, combo boxes, headers"),
 ("ControlHoverBackground", "bg", "#BEE6FD", "#4A4F55", "#1A1A1A", ""),
 ("ControlPressedBackground", "bg", "#C4E5F6", "#2A5A85", "#333333", ""),
 ("ControlBorder", "border", "#707070", "#6A6F75", "#FFFFFF", ""),
 ("ControlHoverBorder", "border", "#3C7FB1", "#8AB4F8", "#FFFF00", ""),
 ("ControlText", "text", "#000000", "#E8E8E8", "#FFFFFF", ""),
 ("ControlDisabledText", "muted", "#838383", "#8A8A8A", "#00FF00", "Disabled controls (green in high contrast, as Windows does)"),
 ("ControlDisabledBackground", "bg", "#F4F4F4", "#2A2C2F", "#000000", ""),
 ("InputBackground", "bg", "#FFFFFF", "#252526", "#000000", "Text boxes and lists"),
 ("HeaderBackground", "bg", "#F0F0F0", "#2D3035", "#000000", "Grid column headers and tabs"),
 ("TabSelectedBackground", "bg", "#FFFFFF", "#1E1E1E", "#000000", "Selected tab"),
 ("FocusBorder", "border", "#0078D7", "#8AB4F8", "#FFFF00", "Keyboard focus outline"),
 ("SelectionBackground", "banner", "#0063B1", "#264F78", "#FFFF00", "Selected rows and list items"),
 ("SelectionText", "bannertext", "#FFFFFF", "#FFFFFF", "#000000", ""),
 ("InactiveSelectionBackground", "fill", "#F0F0F0", "#3A3D41", "#333333", "Selected row when the grid has no focus"),
 ("InactiveSelectionText", "text", "#000000", "#E8E8E8", "#FFFFFF", ""),
]

def argb(h):
    h = h.lstrip('#')
    if len(h) == 6: h = "FF" + h
    return "#" + h.upper()

HEADER = '''<!--
  HemoIQ theme: {name}. GENERATED from one table (see docs/developer-conventions.md, "Themes"):
  every theme defines the same brush keys. Views use them with DynamicResource so the theme can be
  switched at run time. Clinical meaning never depends on colour alone (symbols, text, tooltips).
-->
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:sys="clr-namespace:System;assembly=System.Runtime">
'''

def write(path, name, col, extra_top="", merge=""):
    out = [HEADER.format(name=name)]
    out.append(merge)
    out.append(f'    <sys:String x:Key="ThemeName">{name}</sys:String>\n')
    out.append(extra_top)
    for row in T:
        key, role, light, dark, hc, comment = row
        val = {"light": light, "dark": dark, "hc": hc}[col]
        c = f'  <!-- {comment} -->' if comment else ''
        out.append(f'    <SolidColorBrush x:Key="{key}" Color="{argb(val)}"/>{c}\n')
    out.append('</ResourceDictionary>\n')
    text = "".join(out).replace("\r\n", "\n").replace("\n", "\r\n")
    with open(path, "w", encoding="utf-8-sig", newline="") as f:
        f.write(text)

def system_overrides(col):
    m = {"WindowBrushKey": "InputBackground", "WindowTextBrushKey": "Text", "ControlBrushKey": "WindowBackground",
         "ControlTextBrushKey": "ControlText", "GrayTextBrushKey": "ControlDisabledText",
         "HighlightBrushKey": "SelectionBackground", "HighlightTextBrushKey": "SelectionText",
         "InactiveSelectionHighlightBrushKey": "InactiveSelectionBackground",
         "InactiveSelectionHighlightTextBrushKey": "InactiveSelectionText",
         "InfoBrushKey": "PopupBackground", "InfoTextBrushKey": "Text", "ControlLightBrushKey": "Border",
         "ControlDarkBrushKey": "ControlBorder",
         # Menus (#36): the menu bar strip, its text and the highlighted item.
         "MenuBarBrushKey": "HeaderBackground", "MenuBrushKey": "PopupBackground", "MenuTextBrushKey": "ControlText",
         "MenuHighlightBrushKey": "SelectionBackground"}
    rows = {r[0]: r for r in T}
    idx = {"dark": 3, "hc": 4}[col]
    s = ['    <!-- Windows colours used inside the standard control templates (text boxes, grids, lists, check boxes). -->\n']
    for k, v in m.items():
        s.append(f'    <SolidColorBrush x:Key="{{x:Static SystemColors.{k}}}" Color="{argb(rows[v][idx])}"/>\n')
    return "".join(s)

MERGE = '''    <ResourceDictionary.MergedDictionaries>
        <ResourceDictionary Source="pack://application:,,,/HemoIQ;component/Themes/ControlStyles.xaml"/>
    </ResourceDictionary.MergedDictionaries>
'''

LIGHT_STYLES = '''    <!-- The application-wide control tweaks (as before themes existed); the Windows control templates are kept. -->
    <Style TargetType="Button">
        <Setter Property="Padding" Value="6,2"/>
        <Setter Property="MinWidth" Value="60"/>
    </Style>
    <Style TargetType="DataGridColumnHeader">
        <Setter Property="HorizontalContentAlignment" Value="Center"/>
        <Setter Property="FontWeight" Value="SemiBold"/>
    </Style>
'''

root = sys.argv[1]
write(os.path.join(root, "Light.xaml"), "Light", "light", LIGHT_STYLES)
write(os.path.join(root, "Dark.xaml"), "Dark", "dark", system_overrides("dark"), MERGE)
write(os.path.join(root, "HighContrast.xaml"), "HighContrast", "hc", system_overrides("hc"), MERGE)

# Role table for the system (Windows high contrast) theme, emitted as C#.
cs = ['// GENERATED by build/generate_themes.py from the same table as the theme files. Do not edit by hand.\r\n',
      'using System;\r\nusing System.Collections.Generic;\r\n\r\nnamespace HemoIQ.Themes\r\n{\r\n',
      '    public static partial class ThemeManager\r\n    {\r\n',
      '        /// <summary>The role of every brush key, used to build the Windows high-contrast theme from the system colours.</summary>\r\n',
      '        public static IReadOnlyDictionary<string, BrushRole> Roles { get; } = new Dictionary<string, BrushRole>(StringComparer.Ordinal)\r\n',
      '        {\r\n']
rolemap = {"bg": "Background", "fill": "Fill", "text": "Text", "muted": "Muted", "accent": "Accent", "border": "Border",
           "banner": "Banner", "bannertext": "BannerText", "scrim": "Scrim"}
for key, role, *_ in T:
    cs.append(f'            ["{key}"] = BrushRole.{rolemap[role]},\r\n')
cs.append('        };\r\n    }\r\n}\r\n')
with open(os.path.join(root, "ThemeRoles.cs"), "w", encoding="utf-8", newline="") as f:
    f.write("".join(cs))

# Contrast report
def lum(h):
    h = argb(h)[3:]
    rgb = [int(h[i:i+2], 16)/255 for i in (0, 2, 4)]
    lin = [c/12.92 if c <= 0.03928 else ((c+0.055)/1.055)**2.4 for c in rgb]
    return 0.2126*lin[0]+0.7152*lin[1]+0.0722*lin[2]
def ratio(a, b):
    la, lb = lum(a), lum(b)
    if la < lb: la, lb = lb, la
    return (la+0.05)/(lb+0.05)
if len(sys.argv) > 2:
    rows = {r[0]: r for r in T}
    pairs = [l.split() for l in open(sys.argv[2]) if l.strip() and not l.startswith('#')]
    for col, idx in (("light", 2), ("dark", 3), ("hc", 4)):
        for fg, bg in pairs:
            r = ratio(rows[fg][idx], rows[bg][idx])
            if r < 4.5: print(f"{col}: {fg} on {bg} = {r:.2f}")
