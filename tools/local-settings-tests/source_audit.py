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
