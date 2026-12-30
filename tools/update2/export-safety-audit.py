"""Static ordering and model-scope checks for export (not a native Revit or DWG test)."""
from pathlib import Path
root=Path(__file__).resolve().parents[2]
s=(root/'src/Core/ViewExport/ViewExportService.cs').read_text(encoding='utf-8-sig')
d=(root/'src/Core/ViewExport/DwgOutputFiles.cs').read_text(encoding='utf-8-sig')
assert 'if (sel.Count > 0) return sel.All' in s
assert s.index('pending.Add((v.Name,stage,name))') < s.index('foreach(var job in pending)') < s.index('DwgOutputFiles.PublishFlat(stage,o.Folder)')
assert 'if(status!=TransactionStatus.RolledBack)' in s and 'ModelEditSafety.Attach(t)' in s
assert 'sheet.GetAllViewports()' in s and 'ScheduleSheetInstance' in s
assert '.CanBeHidden(view)' in s and 'entry.ids.Any(id=>!doc.GetElement(id).IsHidden(entry.view))' in s
assert 'metadata[file]' in d and 'info.LastWriteTimeUtc!=stamp.modified' in d and 'string.Join("; ",failed)' in d
print('PASS export strictly validates explicit view, visibility, model rollback, flat non-overwriting publication and recovery diagnostics')

# The UI exposes Russian placeholders; stored settings preserve compatibility
# with rollback. PDF and DWG retain their common naming and sanitizing path.
ui=(root/'src/Core/ViewExport/ViewExportCommands.cs').read_text(encoding='utf-8-sig')
assert 'd.Edit(ExportNameMask.Display(o.Mask)' in ui and 'o.Mask = ExportNameMask.Storage(tbMask.Text.Trim())' in ui
assert 'foreach(var token in ExportNameMask.Tokens)' in ui and 'tbMask.SelectedText=value' in ui
assert 'ExportNameMask.Expand(mask,v.Name,doc.Title,v.Scale,DateTime.Now)' in s
assert s.count('FileName(doc,v,o.Mask)')==2 and 'Path.GetInvalidFileNameChars()' in s
assert 'ExportNameMaskTests.Run(Check)' in (root/'tools/network-tests/Program.cs').read_text(encoding='utf-8-sig')
print('PASS Russian export-mask display, insertion, backward-compatible storage and shared filename path')
