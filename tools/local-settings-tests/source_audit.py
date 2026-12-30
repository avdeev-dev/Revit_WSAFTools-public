from pathlib import Path
root=Path(__file__).resolve().parents[2]
read=lambda p:(root/p).read_text(encoding="utf-8-sig")
r=read("src/Core/Common/RibbonSettings.cs")
q=read("src/Core/Common/QatSettingsCommand.cs")
t=read("src/Core/Common/UiTips.cs")
l=read("src/Loader/App.cs")
h=read("src/Core/Common/LocalSettingsFiles.cs")
assert '"WFAS_Tools", "ui.ini"' in l and '"WFAS_Tools", "ui.ini"' in t and 'LegacyFilePath' in t
assert 'LocalSettingsFiles.Save' in r and r.index('LocalSettingsFiles.Save')<r.index('UiTips.ApplySaved')<r.index('is Action refresh')
assert 'File.WriteAllLines' not in r and 'g.Panel.Visible=on' not in r and 'r.Item.Visible=on' not in r
assert 'LocalSettingsFiles.Save' in q and q.index('LocalSettingsFiles.Save')<q.index('is Action<string[]> apply')
assert 'RibbonSettingsPolicy.Migrate' in r and 'RibbonSettingsPolicy.Updated' in r
assert 'Переименование видов доступно в режиме «ВКиПТ»' in r
assert 'ScrollSection(top,root' in r and 'ScrollSection(top,root' in q
assert 'File.Replace' in h and 'IsCurrent()' in h and 'PreserveBackup' in h and 'stream.Flush(true)' in h
print("PASS: canonical tooltip setting, legacy migration, scrollable headers and guarded persistent settings before UI apply")
strip=read("src/Core/CommandStrip/StripView.cs")
session=read("src/Core/CommandStrip/CommandStripSession.cs")
pref=read("src/Core/CommandStrip/StripPreferenceEdit.cs")
dialog=read("src/Core/CommandStrip/MultiStripSettingsCommand.cs")
check=read("src/Core/CommandStrip/StripCheckBoxStyle.cs")
assert 'StripPreferenceEdit.EffectiveHidden' in session
assert 'pair.Key=="quick-commands"||pair.Key=="quick-links"' in pref and 'changes[FavoritesFile]' in pref
assert 'snapshots.Where(pair=>!changes.ContainsKey(pair.Key))' in pref and 'VerifyGuards()' in h
assert 'PrepareAdaptivePreference(requested)' in dialog and dialog.index('PrepareAdaptivePreference(requested)')<dialog.index('TrySaveUserPreferences(changes,edit,d)')<dialog.index('ApplySavedAdaptivePreference(requested)')
assert 'SuspendAdaptiveForNativeOperation()' in session and 'if(value.HasValue)adaptiveRequested=value.Value;' in session
assert 'SaveMenuPreferences(changes,edit)' in strip and 'if(!SaveMenuPreferences(new Dictionary' in strip and 'if(StripLocal.TrySaveUserPreferences(changes,owner:' in session
assert 'new CheckBox{' not in strip and strip.count('MenuCheck(')>=9 and 'StripCheckFrame' in check and 'StripCheckMark' in check and 'TextWrapping.Wrap' in check
assert 'SystemParameters.HighContrast?SystemColors.HighlightBrush:Accent' in strip and 'SystemColors.HighlightTextBrush' in strip
assert 'Application.Current.Resources' not in check
print("PASS: multiribbon snapshots, exact read-only guards, verified write before session preference, shared local theme checkboxes")

# Source shared with an immutable Loader pin: explicitly gate the Loader-only
# projection. A future intentional Loader change requires a new component pin.
import hashlib,re
styles=read("src/Core/CommandStrip/StripFluentStyle.cs")
out=[];active=True
for line in styles.splitlines():
    if line.strip()=="#if WFAS_LOADER": active=True
    elif line.strip()=="#else": active=False
    elif line.strip()=="#endif": active=True
    elif active: out.append(line.split("//",1)[0])
loader=re.sub(r"\s+","","\n".join(out))
assert hashlib.sha256(loader.encode()).hexdigest()=="daf4650990afd6308a1f3fee49e206cddefe96548e78b4ec87b6d639f479f38f", "shared style Loader projection changed; re-evaluate immutable Loader pin"
print("PASS: shared style preserves pinned Loader source projection; Core focus visuals separately targeted")

assert 'VKiPT.Utilities.RibbonSettingsPolicy.Migrate(hidden,items,true)' in l and 'items.Contains(it.Name)' in l
assert 'name=="VKiPT_ViewNamingV2"' in r and 'panels.Any(p=>p.Name=="Листы и виды")' in r
assert 'RibbonSettingsPolicy.cs' in read("src/Loader/VKiPT.Utilities.csproj")
print("PASS: grouped Work panel shares legacy visibility migration and keeps rename available")

caption=read("src/Loader/RibbonTabCaption.cs")
assert 'RibbonCaptionPolicy.ApplySlot' in l and 'RibbonCaptionPolicy.ApplySlot' in r and 'CompactTabEnabled()' in l
assert 'LocalSettingsFiles.Save' in r and r.index('LocalSettingsFiles.Save')<r.index('applyCaption(data.Application,compactTab)')
assert 'controlled.GetRibbonPanels(RibbonCaptionPolicy.FullName)' in caption and 'ui.GetRibbonPanels(RibbonCaptionPolicy.FullName)' in caption and 'SamePanelSignature' in caption
assert 'tab.Title=value' in caption and 'RestoreFull(' in caption and 'tab.Id=' not in caption and 'tab.Name=' not in caption and 'tab.IsVisible=' not in caption
assert 'RibbonTabCaption.Find(App.TabName)' in read("src/Loader/QatFunctions.cs") and 'RibbonTabCaption.Find(tabName)' in read("src/Loader/RibbonTune.cs")
assert 'CompactTabEnabled' in read("src/Core/Common/RibbonSettingsPolicy.cs") and 'RibbonCaptionPolicy.cs' in read("src/Loader/VKiPT.Utilities.csproj")
print("PASS: optional native caption only, stable API panel roster and exact rollback, settings saved before apply, QAT identity")

assert 'RibbonSettingsPolicy.MigrateMeasurement(hidden,items)' in l and 'RibbonSettingsPolicy.MigrateMeasurement(savedPanels,savedItems)' in r
assert 'p.Name=="Инструменты"&&p.GetItems().Any(it=>it.Name=="VKiPT_Measurement3D")' in r
assert 'panels.Remove("Измерения — тест")' in read("src/Core/Common/RibbonSettingsPolicy.cs")
print("PASS promoted measurement hidden-panel migration is isolated from shared Tools")
