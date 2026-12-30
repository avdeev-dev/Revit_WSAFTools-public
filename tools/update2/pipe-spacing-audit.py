"""Static acceptance checks for pipe spacing command, AutoGap and QAT exposure."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

app = read("src/Loader/App.cs")
command = read("src/Core/PipeAlign/PipeSpacingCommand.cs")
geometry = read("src/Shared/PipeSpacingGeometry.cs")
options = read("src/Shared/PipeSpacingOptions.cs")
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
    "VKiPT_AutoPipeSpacing",
    "VKiPT_PipeGapPreview",
    "VKiPT_PipeGapPreviewSettings",
)
for name in required:
    if alignment_panel.count('Button("' + name + '"') != 1:
        raise SystemExit("Expected one direct ribbon button in Выравнивание / Зазоры: " + name)
    print("PASS: direct Alignment panel button:", name)

if "VKiPT_PipeAlignSplit" in app or "paSplit" in app or "paSb" in app:
    raise SystemExit("Legacy pipe-alignment SplitButton remains")
if 'Button("VKiPT_CopyInsert"' not in app:
    raise SystemExit("Copy with insertion was unexpectedly removed from Networks")
if "PipeGapPreview.Button = previewTools[0] as PushButton;" not in alignment_panel:
    raise SystemExit("Gap preview button is not bound to the correct stacked item")
assert 'RibbonPanel gaps=app.CreateRibbonPanel(TabName,"Зазоры")' in alignment_panel
assert alignment_panel.index('Button("VKiPT_RotateAxis"')<alignment_panel.index('RibbonPanel gaps=')
assert alignment_panel.index('RibbonPanel gaps=')<alignment_panel.index('Button("VKiPT_PipeSpacing"')
print("PASS: separate spacing group, stable button ids, rotation in alignment and preview binding")

if "direction.CrossProduct(l.Direction)" in command:
    raise SystemExit("Strict 3D direction rejection still blocks sloped plan-parallel pipes")
if "internal static Result ExecuteAuto" not in command or "ExecuteCore(data,ref message,elements,true)" not in command:
    raise SystemExit("AutoGap command does not use the quick execution path")
if "var answer=quick?LoadOptions():Ask(ui.MainWindowHandle,LoadOptions())" not in command:
    raise SystemExit("Standard and AutoGap commands do not share persisted settings")
if "if(!quick)SaveOptions(answer)" not in command:
    raise SystemExit("Accepted standard settings are not persisted")
if "if(answer.ChooseFixedPipe)" not in command or "uidoc.Selection.PickObject(" not in command:
    raise SystemExit("Optional manual fixed-pipe selection is missing")
if "G.Plan(axes,gap,anchorId,out n)" not in command or "G.Plan(axes,gap,out n)" not in command:
    raise SystemExit("Manual and automatic anchor paths are not both present")
if "AutoAnchorId" not in geometry or "bottommost" not in geometry or "leftmost" not in geometry:
    raise SystemExit("Automatic leftmost/bottommost anchor selection is missing")
if "PipeSpacingOptionsCodec.Decode" not in command or "PipeSpacingOptionsCodec.Encode" not in command:
    raise SystemExit("Pipe spacing settings are not persisted through the versioned codec")
if "ChooseFixedPipe" not in options or "v1|" not in options:
    raise SystemExit("Pipe spacing settings codec does not persist the fixed-pipe toggle")
ask = command.find("var answer=quick?LoadOptions():Ask(ui.MainWindowHandle,LoadOptions())")
pick_many = command.find("uidoc.Selection.PickObjects(")
pick_anchor = command.find("uidoc.Selection.PickObject(")
if ask < 0 or pick_many < 0 or not ask < pick_many or pick_anchor < pick_many:
    raise SystemExit("Pipe spacing must load settings, then select pipes, with optional fixed-pipe selection afterwards")
if "uidoc.Selection.GetElementIds()" in command:
    raise SystemExit("Pipe spacing still consumes stale preselection")
if "confirm.Show()" in command or "MainInstruction=\"Переместить трубы" in command:
    raise SystemExit("Redundant pipe spacing confirmation dialog remains")
if "failure.GetSeverity()==FailureSeverity.Warning" not in command or "a.DeleteWarning(failure)" not in command:
    raise SystemExit("Pipe spacing transaction does not suppress scoped warnings while preserving rollback for errors")
if "параллельные в проекции активного плана" not in geometry:
    raise SystemExit("Plan-projection validation message is missing")
print("PASS: distance -> pipe selection -> optional fixed pipe selection")
print("PASS: AutoGap uses persisted settings and opens no settings dialog")
print("PASS: automatic anchor is leftmost for vertical and bottommost for horizontal runs")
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
renderer = read("src/Loader/GapPreviewRenderer.cs")
projection = read("src/Shared/PipeGapProjection.cs")
assert "P.Nearest(moved,f.Others,f.Model(cursor),f.Maximum,f.AxisOnly)" in renderer
assert "Dispatcher.Run()" in renderer and "ApartmentState.STA" in renderer
assert "Autodesk.Revit" not in renderer and "System.Windows.Forms" not in renderer
assert "ViewPlan||v is ViewSection" in preview and "SelectionChanged" in preview
assert "f.At" not in renderer and "Clock.ElapsedMilliseconds-f.At" not in preview
assert "RBS_PIPE_OUTER_DIAMETER" in preview and "InsulationLiningBase.GetInsulationIds" in preview
assert "new FilteredElementCollector(doc,v.Id,link.Id)" in preview
assert "new BoundingBoxIntersectsFilter(search)" in preview
assert "GapPreviewNative.Styles" in renderer and "UsesPerPixelOpacity=true" in renderer
assert "TransactionMode.ReadOnly" in preview and "new Transaction(" not in preview
assert "Math.Max(0,lo-offset)" in projection
print("PASS: live detached two-sided projected surface clearance, plan/section, native scope, no input or model mutation")

if "foreach(var it in p.GetItems())" not in qat_settings or "it is PulldownButton" not in qat_settings:
    raise SystemExit("QAT settings no longer enumerate direct panel buttons")
if "static void Run(string name)" not in qat_runtime or "CommandHandler" not in qat_runtime:
    raise SystemExit("QAT runtime cannot execute selected ribbon buttons")
print("PASS: direct alignment and AutoGap commands remain selectable and executable through QAT")
