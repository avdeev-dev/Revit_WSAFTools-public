"""Static acceptance checks for the pipe spacing command, ribbon placement and QAT exposure."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

app = read("src/Loader/App.cs")
command = read("src/Core/PipeAlign/PipeSpacingCommand.cs")
geometry = read("src/Shared/PipeSpacingGeometry.cs")
preview = read("src/Loader/PipeGapPreview.cs")
qat_settings = read("src/Core/Common/QatSettingsCommand.cs")
qat_runtime = read("src/Loader/QatFunctions.cs")

panel_start = app.index('RibbonPanel va = app.CreateRibbonPanel(TabName, "Выравнивание");')
panel_end = app.index("// ===== Расстановка отверстий", panel_start)
alignment_panel = app[panel_start:panel_end]

required = (
    "VKiPT_PipeAlignQuick",
    "VKiPT_PipeAlign",
    "VKiPT_PipeSpacing",
    "VKiPT_PipeGapPreview",
    "VKiPT_PipeGapPreviewSettings",
)
for name in required:
    if alignment_panel.count('Button("' + name + '"') != 1:
        raise SystemExit("Expected one direct ribbon button in Выравнивание: " + name)
    print("PASS: direct Alignment panel button:", name)

if "VKiPT_PipeAlignSplit" in app or "paSplit" in app or "paSb" in app:
    raise SystemExit("Legacy pipe-alignment SplitButton remains")
if 'net.AddItem(Button("VKiPT_CopyInsert"' not in app:
    raise SystemExit("Copy with insertion was unexpectedly removed from Networks")
if "PipeGapPreview.Button = gapTools[0] as PushButton;" not in alignment_panel:
    raise SystemExit("Gap preview button is not bound to the standalone ribbon item")
print("PASS: no legacy SplitButton; gap preview remains a direct button")

if "direction.CrossProduct(l.Direction)" in command:
    raise SystemExit("Strict 3D direction rejection still blocks sloped plan-parallel pipes")
if "G.Plan(snapshots.Select(s=>s.Axis).ToList(),gap,anchorPipe.Id.Value,out var n)" not in command:
    raise SystemExit("Pipe spacing no longer uses the selected fixed pipe and active-plan geometry")
ask = command.find("var answer=Ask(ui.MainWindowHandle)")
pick_many = command.find("uidoc.Selection.PickObjects(")
pick_anchor = command.find("uidoc.Selection.PickObject(")
if ask < 0 or pick_many < 0 or pick_anchor < 0 or not ask < pick_many < pick_anchor:
    raise SystemExit("Pipe spacing must ask for distance, then select pipes, then select the fixed pipe")
if "uidoc.Selection.GetElementIds()" in command:
    raise SystemExit("Pipe spacing still consumes preselection before asking for the distance")
if "confirm.Show()" in command or "MainInstruction=\"Переместить трубы" in command:
    raise SystemExit("Redundant pipe spacing confirmation warning remains")
if "failure.GetSeverity()==FailureSeverity.Warning" not in command or "a.DeleteWarning(failure)" not in command:
    raise SystemExit("Pipe spacing transaction does not suppress scoped warnings while preserving rollback for errors")
if "параллельные в проекции активного плана" not in geometry:
    raise SystemExit("Plan-projection validation message is missing")
print("PASS: pipe spacing uses active-plan projection and a user-selected fixed pipe")
print("PASS: distance -> pipe selection -> fixed pipe selection; no stale preselection or confirmation dialog")
print("PASS: transaction-local warnings are suppressed; errors still roll back")

if "other.Owner.Document!=doc" in command or "other.Owner.Document != doc" in command:
    raise SystemExit("Connector document identity still uses managed object comparison")
if "DI.SameDocument(doc.GetHashCode(),ownerDocument.GetHashCode())" not in command:
    raise SystemExit("Connector owner document is not compared by Revit's session identity")
if "port.Connected=port.Peers.Count>0" not in command:
    raise SystemExit("Connected state is not derived from local physical peers")
print("PASS: connector ownership uses Revit document identity and ignores non-local references")

if "var other=p.Mid.Dot(n)" in geometry:
    raise SystemExit("Gap preview still measures between segment midpoints")
if "double otherFraction=(t-p.A.Dot(u))/otherAlong;" not in geometry:
    raise SystemExit("Gap preview is not measuring at the cursor station")
if "G.Nearest(moved,f.Others,f.Model(cursor),_max/Foot,out var m)" not in preview:
    raise SystemExit("Cursor preview no longer calls shared nearest-axis geometry")
print("PASS: preview measures local axis distance at cursor station")

if "foreach(var it in p.GetItems())" not in qat_settings or "it is PulldownButton" not in qat_settings:
    raise SystemExit("QAT settings no longer enumerate direct panel buttons")
if "static void Run(string name)" not in qat_runtime or "CommandHandler" not in qat_runtime:
    raise SystemExit("QAT runtime cannot execute selected ribbon buttons")
print("PASS: direct alignment commands remain selectable and executable through QAT")
