from pathlib import Path
root=Path(__file__).resolve().parents[2]
base=root/'src/Core/FamilyParams'
fill=(base/'FamilyParamFiller.cs').read_text(encoding='utf-8-sig')
form=(base/'FamilyParamForm.cs').read_text(encoding='utf-8-sig')
loi=(base/'LoiFillService.cs').read_text(encoding='utf-8-sig')
preview=(base/'ParameterPreview.cs').read_text(encoding='utf-8-sig')
dialog=(base/'LoiDialogs.cs').read_text(encoding='utf-8-sig')
checks={
 'preview and writer traverse same Walk': fill.count('Walk(doc,jobs,nested,systemParam,pr,')==2,
 'nested fallback is visible as actual symbol owner': 'visit(p, isType?(Element)sub.Symbol:sub' in fill,
 'existing type keys alone authorize writes': '!approved.ApprovedType(owner.Id.Value,p.Id.Value)' in fill and 'typeTargets.Contains((owner,parameter))' in preview,
 'manual confirm and staleness check precede transaction': form.index('ConfirmModelCurrent(uidoc,Handle,"Предпросмотр заполнения параметров",preview)') < form.index('preview.Matches(fresh)') < form.index('new DB.Transaction(doc,"Заполнение параметров семейств")'),
 'full re-read watches changes and revalidates scope': 'DocumentChanged+=changedHandler;' in form and 'finally{uidoc.Application.Application.DocumentChanged-=changedHandler;}' in form and 'changed||!preview.Matches(fresh)||!ScopeCurrent()' in form,
 'confirmed preview passed to Fill': 'this,preview);' in form,
 'LOI confirm and scope check precede transaction': loi.index('if(!confirm(preflight))') < loi.index('!preflight.Matches(Preview())') < loi.index('new Transaction(doc,"Заполнение LOI ОПР")'),
 'preview performs no setter and no transaction': all(x not in preview for x in ('.Set(','.SetValueString(','.ClearValue(', 'new Transaction(')),
 'document watcher always removed after modal confirmation': 'DocumentChanged+=handler;' in dialog and 'finally{application.Application.DocumentChanged-=handler;}' in dialog,
 'type approval defaults unchecked and prevents submit': 'вне выбранной области",false)' in dialog and 'approval.IsChecked==true' in dialog,
 'all project instances counted through non-type collector': 'new FilteredElementCollector(doc).WhereElementIsNotElementType()' in preview and 'OutsideInstances++' in preview,
}
for name,passed in checks.items():
    if not passed:raise AssertionError(name)
    print('PASS:',name)
