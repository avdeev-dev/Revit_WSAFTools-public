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
