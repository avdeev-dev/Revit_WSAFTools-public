"""Static acceptance checks for link naming, visibility labels and host worksets."""
from pathlib import Path

root = Path(__file__).resolve().parents[2]

def read(path):
    return (root / path).read_text(encoding="utf-8-sig")

app = read("src/Core/Visibility/VisApp.cs")
pane = read("src/Core/Visibility/VisPaneView.cs")
settings = read("src/Core/Visibility/VisSettings.cs")
names = read("src/Core/Visibility/VisLinkNames.cs")
strip = read("src/Core/CommandStrip/StripView.cs")
multi = read("src/Core/CommandStrip/MultiStripSettingsCommand.cs")
tests = read("tools/network-tests/VisLinkNameTests.cs")

if "public List<VisItem> Links = new List<VisItem>(), Worksets = new List<VisItem>()" not in app:
    raise SystemExit("Visibility snapshot does not contain host worksets")
if "new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset)" not in app or "s.Worksets.Add(item)" not in app:
    raise SystemExit("Visibility snapshot does not collect every user workset in the host model")
if "var worksets=_snap.Worksets" not in pane or "VisApp.ToggleWorkset(app,id,!ws.On)" not in pane:
    raise SystemExit("Рабочие наборы view does not list and toggle host worksets")
if 'SubButton("Рабочие наборы"' not in pane or 'SubButton("Связанные файлы"' not in pane:
    raise SystemExit("Visibility panel labels are not renamed")
if "VisLinkNames.Labels(_snap.Links.Select(x=>x.Name),_vs.LinkAliases,_vs.UseShortNames)" not in pane:
    raise SystemExit("Link labels do not honor the per-user short-name toggle")
if "public bool UseShortNames;" not in settings or 'case "SN": o.UseShortNames=p[1]=="1"; break;' not in settings:
    raise SystemExit("Short-name mode is not persisted")
if 'new List<string>{"SN\\t"+(UseShortNames?"1":"0")}' not in settings:
    raise SystemExit("Short-name mode is not written to settings")
if "Полные имена связей отображаются по умолчанию" not in settings or "Сокращение наименований" not in settings:
    raise SystemExit("Full-name default and explicit short-name toggle are missing")
if "bool useShortNames=false" not in names or "useShortNames&&aliases!=null" not in names:
    raise SystemExit("Link aliases are still used by default")
if "VisibilityGroupLabel(key)" not in strip or 'key=="Связи"?"Связанные файлы":key=="РН связей"?"Рабочие наборы":key' not in strip:
    raise SystemExit("Multi-ribbon visibility button labels are not renamed")
if 'key=="Связи"?"Видимость связи":key' in strip or "MenuHeaderVisibilityGroupLabel" in strip:
    raise SystemExit("Legacy or malformed visibility label expression remains")
if "MenuHeader(VisibilityGroupLabel(key))" not in strip:
    raise SystemExit("Visibility menu header does not use the renamed label")
if 'new[]{"Связи","Связанные файлы"}' not in multi or 'new[]{"РН связей","Рабочие наборы"}' not in multi:
    raise SystemExit("Multi-ribbon settings still show legacy names")
if "full link names are default" not in tests or "manual short names" not in tests:
    raise SystemExit("Link naming regression tests are missing")
print("PASS: full link names are default; manual short names are opt-in")
print("PASS: all host user worksets are listed and toggled on the active view")
print("PASS: multi-ribbon labels use Связанные файлы and Рабочие наборы")

# 4.7.10 regression guards; runtime behavior requires an actual Revit host.
assert "OfClass(typeof(RevitLinkType))" in app and "as RevitLinkType" in app
assert "OfClass(typeof(RevitLinkInstance))" not in app
assert "v.GetWorksetVisibility(ws)" in app and "WorksetDefaultVisibilitySettings.GetWorksetDefaultVisibilitySettings(doc)" in app
assert "VisApp.ToggleLink(app,id,!it.On)" in pane and "_actionPending" in pane
assert "TextWrapping=compact?TextWrapping.Wrap" in pane and "if(compact)b.MinHeight=24" in pane
assert "OpenLinkGraphics" not in app and "LinkRow(" not in pane
assert "NativeGraphicsOpened" not in pane and "NativeGraphicsOpened" not in strip
print("PASS: link type, explicit workset settings, pending guard, wrapped names; no redundant VG shortcuts")

# Multi-ribbon 2.0: experiment-only, click-to-load, transaction/API guards.
assert 'advancedMenus=CommandStripSession.Enabled;' in strip
assert 'if(advancedMenus)' in strip and 'QuickVisibilityMenu(true)' in strip
assert 'AddMenu(row,"Группы связей ▾"' not in strip and 'if(!hoverMenus||pinned||closed||!IsEnabled)return;' in strip
assert 'if(advancedMenus!=CommandStripSession.Enabled||measurementAvailable!=VisApp.MeasurementShortcutsVisible()){CloseMenu();RenderTasks();RenderVisibility();}' in strip
assert 'RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM' in app and 'InsulationLiningBase' in app
assert 'RequireQuickVisibility();' in app and 'Bridge.TryRun(app=>' in app
assert 'v.IsolateElementsTemporary(ids)' not in app and 'v.HideElementsTemporary(ids)' not in app
assert 'SelectionFilterElement.Create(doc,name)' in app and 'RemoveOwnSystemFilters(doc,v)' in app
assert 'RequireEditableSystemFilters(doc,v)' in app and 'scan.SystemHints(e)' in app and 'var scan=new SystemHintScan(doc)' in app
assert 'Do(expected?.Context' in app and 'v.UnhideElements(ids)' in app
assert 'CollectQuickSystems(doc,v)' in app and 'doc.GetElement(id).GroupId!=ElementId.InvalidElementId' in app
print("PASS: experimental quick system and link visibility source guards")

# Multi-ribbon command palette: only current mode and exact native dispatch.
assert '()=>QuickCommandsMenu(false)' not in strip and '()=>QuickCommandsMenu(true)' in strip
assert 'QuickToolsMenu);' in strip
assert 'if (!panel.Visible) continue;' in app
assert 'QuickCommandAllowed(child)' in app and 'VKiPT.ButtonAllowed' in app
assert 'RevitCommandId.LookupCommandId(candidate)' in app and 'found.Count==1' in app
assert 'app.CanPostCommand(id)' in app and 'app.PostCommand(id)' in app
assert 'expected.Context.SourceViewUid!=v.UniqueId' in app and 'stillRequested()' in app
assert 'QuickCommandPreferencesTests.Run(Check);' in read("tools/network-tests/Program.cs")
assert 'QuickCommandPreferences.cs' in read("tools/network-tests/NetworkTests.csproj")
assert 'command-strip-command-favorites.txt' in strip and 'command-strip-command-recent.txt' in strip
print("PASS: experimental command catalog, guarded native dispatch and preference tests")

workflow = read(".github/workflows/unified-candidate.yml")
build = read("tools/update3/build-first-install.ps1")
assert "-CompileOnly" in workflow and "default: false" in workflow
assert workflow.count("inputs.package_candidate == true") == 3
assert workflow.count("contains(github.event.head_commit.message, '[package-candidate]')") == 3
assert "github.event_name == 'workflow_dispatch'" in workflow
assert "if($CompileOnly)" in build and build.index("if($CompileOnly)") < build.index("$stage=")
print("PASS: ordinary pushes remain compile-only; package candidates require explicit dispatch or commit marker")

assert 'new Dictionary<uint,RevitCommandId>()' in app
preferences=read("src/Core/CommandStrip/StripPreferenceEdit.cs")
assert 'LoadHiddenButtons()' in strip and 'edit.HiddenChanges(choices.Keys.Select' in strip and 'SaveMenuPreferences(changes,edit)' in strip
assert 'pair.Key=="quick-commands"||pair.Key=="quick-links"' in preferences and 'changes[FavoritesFile]' in preferences
assert 'if(!searchEnabled)hidden.Add("quick-commands")' in read("src/Core/CommandStrip/QuickCommandPreferences.cs")
assert 'profile.Scope!=doc.ProjectInformation?.UniqueId' in app
assert 'if(!v.IsTemporaryViewPropertiesModeEnabled())' in app
assert 'LinkVisibilityPresets.ExactMembers(profile,links.Keys.Concat(extra.Keys))' in app
assert 'UniqueId= x.UniqueId'.replace('= ', '=') in app
assert 'LinkVisibilityPresetsTests.Run(Check);' in read("tools/network-tests/Program.cs")
print("PASS: preserved command search preferences (search hidden), project-scoped groups and temporary link profiles")

assert 'QuickToolsMenu);' in strip and 'Add("quick-views","Виды",QuickViewsMenu)' in strip
assert 'AddMenu(row,"Команды ▾"' not in strip
assert 'Add("quick-context","Контекст",QuickSelectionMenu)' in strip and 'Add("quick-favorites","★ Избранное"' in strip
assert 'ui.RequestViewChange(target)' in app and 'doc.GetElement(row.UniqueId) as View' in app
assert 'expected.Context.SourceViewUid!=active.UniqueId' in app
assert 'ui.Selection.SetElementIds(ids)' in app and 'SequenceEqual(expected.Ids)' in app
assert 'Take(5001)' in app and 'ids.Count>5000' in app
assert 'QuickViewPreferencesTests.Run(Check);' in read("tools/network-tests/Program.cs")
print("PASS: experimental view navigation and bounded read-only selection context")

assert 'ReadExtraProfileStates(doc,v)' in app and 'v.SetCategoryHidden(new ElementId(long.Parse' in app
assert 'v.SetFilterVisibility(filter.Id,state.Value)' in app
assert 'extendedProfile.IsChecked==true' in strip
print("PASS: optional categories and attached filter visibility in temporary profiles")

assert 'ReadWorksetProfileStates(doc,v)' in app
assert 'WorksetVisibility.UseGlobalSetting:return 2' in app
assert 'v.SetWorksetVisibility(id,desired)' in app and 'WorksetVisibilityCode(v.GetWorksetVisibility(worksets[x.Key]))' in app
assert 'LinkVisibilityPresets.ExactWorksets(profile,worksets.Keys)' in app
assert 'includeWorksets.IsChecked==true' in strip and 'WorksetProfileStates' in strip
assert 'QuickContextPolicy.ForSelection(pipes,boxes>0,boxes>=2,tags)' in app
assert 'ExpectedSelectionIds!=null' in app and 'SequenceEqual(expected.ExpectedSelectionIds)' in app
assert 'PostQuickCommand(expected,row' in strip and 'QuickToolsMenu' in strip
assert 'QuickContextPolicyTests.Run(Check);' in read("tools/network-tests/Program.cs")
print("PASS: view-specific workset tri-state profiles and context-safe engineering commands")

style = read("src/Core/CommandStrip/StripFluentStyle.cs")
scroll = read("src/Core/Common/FluentScroll.cs")
session = read("src/Core/CommandStrip/CommandStripSession.cs")
assert 'FluentTheme.Make(dark)' in strip and 'dark!=FluentTheme.RevitDark()' in session
assert 'UseLayoutRounding=true' in strip and 'SnapsToDevicePixels=true' in strip
assert 'SystemParameters.HighContrast' in style and 'if(SystemParameters.HighContrast)return;' in scroll
assert 'CanContentScroll=false' in scroll and 'ScrollBarVisibility.Auto' in scroll
assert 'ids.Length>5000' in app and 'Take(5001)' in app
assert 'ReadContextCommands(app,data.Context,data.Ids,elements)' in app
assert 'content.Content=choice.Item3()' in strip
print("PASS: light/dark theme rebuild, WPF DPI rounding, Fluent scroll and bounded on-demand selection analysis")

assert 'ExperimentalMode.Enabled' not in strip and 'if (!CommandStripSession.Enabled || !Permissions.Allowed("VisPane"))' in app
assert 'ExperimentalMode.Enabled' not in multi and '(тест)' not in multi
assert 'QuickCommandAllowed(child)' in app and 'if (!panel.Visible) continue;' in app
print("PASS: unified multi-ribbon advanced controls, permissions and current-mode native dispatch")

# 4.8.32: bulk visibility uses the exact filtered list and one transactional
# action (not a loop of toggles or separate transactions).
for token in ('BulkItems(4,worksets','BulkItems(3,links)','BulkItems(_section,rows)','RunAction(expected,app=>VisApp.SetGroupVisibility(app,expected,group,ids,visible))',
              '_bulkOn.IsEnabled=_bulkOff.IsEnabled=false'):
    assert token in pane, token
bulk=app[app.index("internal static string SetGroupVisibility"):app.index("// Experimental quick visibility.")]
assert bulk.count("InView(app,")==1 and 'keys.Distinct()' in bulk and 'expected.Links' in bulk
assert 'link.UniqueId!=item.UniqueId' in bulk and 'link.IsNestedLink' in bulk
assert 'Category.GetCategory(doc,id)' in bulk and 'WorksetOn(doc,v,id)!=visible' in bulk
assert 'v.SetFilterVisibility(id,visible)' in bulk and 'v.SetCategoryHidden(id,!visible)' in bulk
assert 'SetWorksetVisibility(ws' not in bulk and 'doc.Delete(' not in bulk
assert 'enableAll.Click+=(s,e)=>Apply(true,systems,true)' in strip and 'disableAll.Click+=(s,e)=>Apply(false,false,true)' in strip
print("PASS: scoped bulk visibility, atomic transaction and status guard")

# Worksets alone use the measured content layout in both strip modes.
layout=read("src/Core/Visibility/WorksetStripLayout.cs")
assert 'Width=WorksetStripLayout.Apply(_items,sections,_full,_maxWidth);' in pane
assert 'Width=Math.Min(_maxWidth,1400)' not in pane
assert 'section.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity))' in layout
assert 'sum<=available' in layout and 'Orientation.Vertical' in layout
assert 'TextWrapping=TextWrapping.Wrap' in pane and 'ws.Name+"\\nРабочий набор основной модели"' in pane
assert 'CheckWorksetStrip(dark);' in read("tools/ui-theme-smoke/Program.cs")
print("PASS: workset-only natural content width and bounded responsive layout")
