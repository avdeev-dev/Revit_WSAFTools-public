"""Static UI inventory. It classifies source-level UI implementations; it is not a visual or live Revit test."""
from pathlib import Path
import re

root = Path(__file__).resolve().parents[2]

# Regression guards for the approved work-tab placement and model-backed system list.
app_source = (root / "src/Loader/App.cs").read_text(encoding="utf-8-sig")
insulation_source = (root / "src/Core/Insulation/AutoInsulationForm.cs").read_text(encoding="utf-8-sig")
if 'const string TabName = "ВКиПТ Утилиты";' not in app_source:
    raise SystemExit("WFAS Tools Revit tab label changed unexpectedly")
if 'const string ViewNamingPanel = "Листы и виды"' not in app_source or 'viewNaming.AddItem(Button("VKiPT_SystemLegend"' not in app_source or 'viewNaming.AddItem(new PulldownButtonData("VKiPT_SectionMenu"' not in app_source or 'viewNaming.AddItem(Button(ViewNamingButton' not in app_source:
    raise SystemExit("The three approved Work commands must share Sheets and Views")
assert 'CreateRibbonPanel(TabName, "Условные обозначения")' not in app_source and 'CreateRibbonPanel(TabName, "Вид")' not in app_source
assert app_source.count('CreateRibbonPanel(TabName, ViewNamingPanel)')==1 and app_source.count('Button("VKiPT_SystemLegend"')==1 and '"Переименование\\nвидов/листов"' in app_source
test_panels = re.search(r'TestPanels\s*=\s*new HashSet<string>[^;]*;', app_source, re.S)
if not test_panels or '"Листы и виды"' in test_panels.group(0):
    raise SystemExit("System legend panel must remain visible outside Test mode")
insulation_read = (root / "src/Core/Insulation/InsulationService.cs").read_text(encoding="utf-8-sig")
if "SelectMany(InsulationData.RuleAbbrevs)" not in insulation_source or "RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM" not in insulation_read:
    raise SystemExit("Auto-insulation systems must use Revit's system abbreviation parameter")
registry_source = (root / "src/Shared/ToolsRegistryCatalog.cs").read_text(encoding="utf-8-sig")
experimental = re.search(r'Experimental\s*=\s*new HashSet<string>[^;]*;', registry_source, re.S)
if not experimental or '"SystemLegend"' in experimental.group(0):
    raise SystemExit("SystemLegend must be a working tool, not Experimental")
# Promoted measurement retains native ID and is registered only in shared Work Tools.
assert 'CreateRibbonPanel(TabName,"Измерения — тест")' not in app_source
assert '"Измерения — тест"' not in test_panels.group(0) and '"Measurement3D"' not in experimental.group(0)
assert app_source.count('Button("VKiPT_Measurement3D"')==1 and 'tk.AddItem(Button("VKiPT_Measurement3D"' in app_source
assert 'if(id=="VKiPT_Measurement3D")return true;' in app_source
assert 'protected override string TargetType => "VKiPT.Utilities.Measurement3DCommand";' in app_source
print("PASS promoted Work measurement, same native button/proxy identity and Test visibility gate")
# Retired Fish must not register in either mode, even through stale shortcuts.
assert 'CreateRibbonPanel(TabName, "Рыба для схем")' not in app_source
assert 'Button("VKiPT_Fish"' not in app_source
assert '"Рыба для схем"' not in test_panels.group(0)
assert '"Fish"' not in experimental.group(0)
retired = re.search(r'Retired\s*=\s*new HashSet<string>[^;]*;', registry_source, re.S)
assert retired and '"Fish"' in retired.group(0)
assert 'TargetType=="VKiPT.Utilities.FishCommand"||App.IsRetiredFeature(TargetType)' in app_source
assert '!string.Equals(id,"VKiPT_Fish",StringComparison.OrdinalIgnoreCase)' in app_source
fish = (root / "src/Core/Fish/FishCommand.cs").read_text(encoding="utf-8-sig")
entry = fish.split("public Result Execute(", 1)[1].split("private Result ExecuteEnabled(", 1)[0]
assert "return Result.Cancelled;" in entry and "FishService.Build" not in entry and "new FishForm" not in entry
assert "FishService.Build" in fish and "new FishForm" in fish
assert '"VKiPT.Utilities.FishCommand"' in (root / "src/Loader/CoreLoader.cs").read_text(encoding="utf-8-sig")
assert '!string.Equals(name,"VKiPT_Fish",StringComparison.OrdinalIgnoreCase)' in (root / "src/Core/Security/Permissions.cs").read_text(encoding="utf-8-sig")
print("PASS retired Fish registration, stale shortcuts and compatible Core cancellation")
for category in ("OST_PipeCurves", "OST_PipeFitting", "OST_PipeAccessory"):
    if category not in insulation_source:
        raise SystemExit("Auto-insulation system list is missing model category: " + category)

# The installation directory was renamed; CLR assembly/namespace identities stay pinned.
for manifest in ("WFAS_Tools.addin", "WFAS_Tools_B.addin", "tools/update3/WFAS_Tools.addin"):
    source = (root / manifest).read_text(encoding="utf-8-sig")
    if "WFAS_Tools\\" not in source or "VKiPT_Utilities" in source:
        raise SystemExit("Revit manifest does not use the WFAS_Tools install folder: " + manifest)
for script in ("tools/ci-build.ps1", "tools/update3/build-first-install.ps1",
               "tools/update3/build-bootstrap.ps1", "tools/update3/Verify/Program.cs"):
    source = (root / script).read_text(encoding="utf-8-sig")
    if re.search(r"VKiPT_Utilities[\\/]|VKiPT_Utilities\\.addin", source):
        raise SystemExit("Legacy install-folder path remains in " + script)
# Editable fields must go through the common state-safe WPF template.
for f in sorted((root / "src/Core").rglob("*.cs")):
    source = f.read_text(encoding="utf-8-sig")
    if f.name != "FluentTable.cs" and re.search(r"new\s+ComboBox\s*[{(]", source):
        raise SystemExit("Unstyled dropdown bypasses FluentTable: " + str(f))
    if re.search(r"new\s+TextBox\s*[{(]", source) and not any(
        name in source for name in ("FluentTable.TextBoxStyle", "StripFluentStyle.StyleSearch")
    ):
        raise SystemExit("Unstyled textbox: " + str(f))
table = (root / "src/Core/Common/FluentTable.cs").read_text(encoding="utf-8")
for marker in ("PART_EditableTextBox", "PART_Popup", "PART_ContentHost", "EditorSurface",
               "TextBoxStyle(d)", "ApplyDialogResources"):
    if marker not in table:
        raise SystemExit("Shared theme regression: missing " + marker)
if "ThemeEditableComboBox" in table or "FindVisualChild" in table:
    raise SystemExit("Native visual-tree repaint reintroduced")
# The only WinForms window allowed in the Loader is a noninteractive transparent drawing overlay.
for f in sorted((root / "src/Loader").rglob("*.cs")):
    source = f.read_text(encoding="utf-8-sig")
    if re.search(r"new\s+WF\.(?:Form|NumericUpDown)\s*[{(]", source):
        raise SystemExit("Unthemed legacy settings window: " + str(f))
print("PASS shared editable, noneditable, grid and standalone input theme source audit")

# Responsive-layout guards complement the Windows WPF measurement smoke.
layout_markers = {
    "src/Core/Common/FluentDialog.cs": ("typeof(DockPanel)", "DockPanel.LastChildFillProperty", "ScrollSection", "footer=new WrapPanel"),
    "src/Core/Common/FluentTable.cs": ("SystemParameters.HighContrast?d.OnAccent:d.Ink", "WrapHeaders", "FrameworkElement.ToolTipProperty,new Binding(path)"),
    "src/Core/GwsLength/GwsLengthSettingsDialog.cs": ("StretchDirection.DownOnly", "Child = responsiveScheme", "page.Children.Add(schemeDropText)", "GridUnitType.Star"),
    "src/Core/Legend/SystemLegendForm.cs": ("FluentTable.WrapHeaders(_grid)", "nameof(Row.Name),3,false,130,true", "ScrollSection(top,systems"),
    "src/Core/Tasks/TkMainForm.cs": ("ScrollSection(window.Panel(controls)",),
    "src/Core/FamilyParams/FamilyParamForm.cs": ("ScrollSection(topSection,root",),
    "src/Core/Sheets/ViewNamingWindow.cs": ("ScrollSection(window.Panel(bottom)",),
    "src/Core/Tasks/TkApp.cs": ("Screen.FromHandle(Owner.Handle).WorkingArea", "layout.TryReserve", "ReminderLog.MarkShown(p.Keys", "_pendingToasts"),
    "src/Core/Tasks/TkToast.cs": ("SWP_NOACTIVATE", "actions.DesiredSize.Height", "GetDpiForWindow", "EnsureHandle()", "SetWaitingCount"),
    "src/Core/Tasks/ToastStackLayout.cs": ("TryReserve", "candidateRight-width<left", "candidateY-height<top"),
}
for path, markers in layout_markers.items():
    source = (root / path).read_text(encoding="utf-8-sig")
    for marker in markers:
        if marker not in source:
            raise SystemExit("Responsive layout regression in " + path + ": " + marker)
for path in ("src/Core/Documentation/DocumentationAuditForm.cs", "src/Core/Network/NetworkReportForm.cs", "src/Core/Network/NetworkGapForm.cs"):
    if " — Alpha" in (root / path).read_text(encoding="utf-8-sig"):
        raise SystemExit("Legacy release terminology in current dialog: " + path)
toast_app = (root / "src/Core/Tasks/TkApp.cs").read_text(encoding="utf-8-sig")
due_scan = toast_app.split("static List<Pending> FindDue", 1)[1].split("void CheckReminders", 1)[0]
if "ReminderLog.MarkShown" in due_scan:
    raise SystemExit("Due detection must not consume undisplayed reminders")
if toast_app.index("if(!placed)") > toast_app.index("ReminderLog.MarkShown(p.Keys"):
    raise SystemExit("Reminder must be marked only after successful on-screen placement")
print("PASS responsive layout, full-value tooltips, scrollable panels and monitor placement source audit")
print("PASS reminder queue defers persistence until successful visible placement")

rows = []
panes = []
counts = {"WPF FluentDialog": 0, "WPF custom window": 0, "WinForms with FluentTheme": 0, "WinForms pending redesign": 0}
for f in sorted((root / "src").rglob("*.cs")):
    path = f.relative_to(root).as_posix()
    source = f.read_text(encoding="utf-8-sig")
    if re.search(r"RegisterDockablePane\s*\(|GetDockablePane\s*\(|IDockablePaneProvider", source):
        panes.append(path)

    is_form = bool(re.search(
        r":\s*(?:System\.Windows\.Forms\.)?Form\b|new\s+(?:System\.Windows\.Forms\.)?Form\s*[{(]",
        source))
    is_wpf_window = bool(re.search(
        r":\s*(?:System\.Windows\.)?Window\b|new\s+(?:System\.Windows\.)?Window\s*[{(]",
        source))
    is_fluent_dialog = bool(re.search(r"new\s+FluentDialog\s*\(", source))
    if not (is_form or is_wpf_window or is_fluent_dialog):
        continue

    if is_form:
        if re.search(r"FluentTheme\.Apply\s*\(", source):
            kind = "WinForms with FluentTheme (review layout/control coverage)"
            counts["WinForms with FluentTheme"] += 1
        else:
            kind = "WinForms pending redesign"
            counts["WinForms pending redesign"] += 1
    elif is_fluent_dialog:
        kind = "WPF FluentDialog"
        counts["WPF FluentDialog"] += 1
    else:
        kind = "WPF custom window (manual review)"
        counts["WPF custom window"] += 1
    rows.append((path, kind))

report = [
    "# UI source inventory",
    "",
    "Static source classification only. It does not validate layout, DPI, theme switching, keyboard access, or live Revit behavior.",
    "",
    "| Implementation | Files |",
    "|---|---:|",
]
report.extend(f"| {kind} | {count} |" for kind, count in counts.items())
report.extend(["| **Total window/dialog source files** | **" + str(len(rows)) + "** |", "",
               "| File | Implementation |", "|---|---|"])
report.extend(f"| {path} | {kind} |" for path, kind in rows)
report.extend(["", "Native dockable pane registrations/providers: " + str(len(panes)), *panes])
report.extend(["", "Remaining WinForms requiring full per-file review:"])
report.extend("- " + path for path, kind in rows if kind.startswith("WinForms"))
out = root / "ui-audit.md"
out.write_text("\n".join(report) + "\n", encoding="utf-8")
print("Dialog source files:", len(rows), "; WPF FluentDialog:", counts["WPF FluentDialog"],
      "; custom WPF:", counts["WPF custom window"],
      "; WinForms:", counts["WinForms with FluentTheme"] + counts["WinForms pending redesign"],
      "; native pane references:", len(panes))
winforms = counts["WinForms with FluentTheme"] + counts["WinForms pending redesign"]
if panes:
    raise SystemExit("Native pane implementation remains")
if winforms:
    raise SystemExit("WinForms windows remain; WPF migration is incomplete")
for required in (
    "src/Core/CeilingSpace/AbCeilingForm.cs",
    "src/Core/LowHeight/LowHeightForm.cs",
    "src/Core/ClearHeight/SettingsForm.cs",
):
    source = (root / required).read_text(encoding="utf-8-sig")
    if "new FluentDialog(" not in source or re.search(r"System\.Windows\.Forms|:\s*Form\b", source):
        raise SystemExit("Expected WPF FluentDialog migration missing: " + required)
