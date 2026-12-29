"""Static ordering checks, not a live Revit drawing test."""
from pathlib import Path
s=(Path(__file__).resolve().parents[2]/'src/Core/Legend/SystemLegendService.cs').read_text(encoding='utf-8-sig')
assert 'v.GetBoxOutline()' in s and 'v.GetLabelOutline()' in s and 'OST_TitleBlocks' in s
assert s.index('var occupied = OccupiedSheet(doc, sheet)') < s.index('new Transaction(doc, "Условные обозначения систем")')
assert s.index('LegendPlacementGuard.Intrudes') < s.index('if (s.Group && created.Count > 1)') < s.index('t.Commit()!=TransactionStatus.Committed')
assert 'ModelEditSafety.Attach(t)' in s and 'doc.Delete(occupied' not in s
print('PASS legend viewport, label and annotation scope; existing graphics preserved, collision checked before commit')
