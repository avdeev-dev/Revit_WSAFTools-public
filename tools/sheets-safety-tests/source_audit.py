from pathlib import Path
root=Path(__file__).resolve().parents[2]
src=root/"src/Core/Sheets"
service=(src/"SheetsService.cs").read_text()
commands=(src/"SheetsCommands.cs").read_text()
forms=(src/"SheetsForms.cs").read_text()
naming=(src/"ViewNamingWindow.cs").read_text()
checks={
    "project-wide existing viewport and schedule lookup": all(t in service for t in ("OfClass(typeof(Viewport))","OfClass(typeof(ScheduleSheetInstance))","Record(vp.ViewId,vp.SheetId)","Record(schedule.ScheduleId,schedule.OwnerViewId)","!schedule.IsTitleblockRevisionSchedule")),
    "Revit placement status includes partial schedules and unplaceable views": all(t in service for t in ("GetPlacementOnSheetStatus()","ViewPlacementOnSheetStatus.PartiallyPlaced","ViewPlacementOnSheetStatus.NotApplicable")),
    "ambiguous filtered schedule requires explicit opt-in": "filtered.Definition.IsFilteredBySheet&&!wasPlaced&&!o.RepeatMultiPlace" in service,
    "filter-by-sheet derived schedule identity verified": all(t in service for t in ("schedule.Definition.IsFilteredBySheet","PlacedViewId(doc,x.id,x.view)","return sc.ScheduleId")),
    "default prefilter before sheet creation": service.index("SheetPlacementPolicy.CanPlace(")<service.index("ViewSheet.Create("),
    "explicit repeat restricted to multi-place categories": "v is ViewSchedule||v.ViewType==ViewType.Legend,o.RepeatMultiPlace" in service,
    "nonpersistent explicit repeat": 'window.Check("Разрешить повторное размещение легенд и спецификаций",false)' in forms and forms.count("RepeatMultiPlace")==1,
    "already placed and residual tail logged": all(t in service for t in ("уже размещён полностью или частично","for(;index<views.Count;index++)","не обработан в режиме одного листа","SheetPlacementPolicy.Complete(requested,placed,skipped)")),
    "source uniqueness and typed parameter writes": "LookupParameter(" not in service+forms and all(t in service for t in ("GetParameters(param.Trim()).GroupBy(p=>p.Id)","matches.Length!=1","p.StorageType!=StorageType.String||p.IsReadOnly","!p.Set(value)","SheetPlacementPolicy.SameText(p.AsString(),value)")),
    "reserved sheet params and conflicting inputs guarded": all(t in service for t in ("BuiltInParameter.SHEET_NUMBER","BuiltInParameter.SHEET_NAME","x.id==p.Id&&x.value!=value")),
    "placement ownership and text verification before/after commit": all(t in service for t in ("vp.SheetId==id&&vp.ViewId==item.view","sc.OwnerViewId==id&&sc.ScheduleId==item.view","VerifySheet(doc,sheet.Id,candidate,sheetName","VerifySheet(doc,item.sheet,item.number,item.name")),
    "postcommit exact instance set including schedules except titleblock revisions": all(t in service for t in ("sheet.GetAllViewports()","OwnedByView(id).OfClass(typeof(ScheduleSheetInstance))","!sc.IsTitleblockRevisionSchedule","SheetPlacementPolicy.ExactInstances")),
    "same geometry verification before page commit and after outer commit": all(t in service for t in ("VerifySheet(doc,sheet.Id,candidate,sheetName,placementIds,expectedText,o)","var finalArea=VerifySheet(doc,item.sheet,item.number,item.name,item.placements,item.text,o)","var area=WorkingArea(doc,sheet,options)","finalPacking.Accepts(actual)","finalPacking.Add(actual)")),
    "modal placement and legacy rename stale scope checks": commands.count("SheetsService.RequireScope(")==3 and commands.index("SheetsService.RequireScope(data.Application")<commands.index("SheetsService.Place("),
    "exact document/active view and selected names verified": all(t in service for t in ("ui.Document.Equals(doc)","ui.ActiveView?.Id!=activeView","SheetPlacementPolicy.SameScope(before,SelectedViews")),
    "modeless apply snapshots full selection including unmarked rows": "var scope=facts.Select(f=>(f.Id,f.Name))" in naming and "SheetsService.RequireScope(ui,document,activeView,scope)" in naming and "selectionView=activeView" in naming,
    "preview cancellation rolls back sheets": "group.RollBack()" in commands and "group.Assimilate()" in commands,
    "both rename paths verify post-commit before assimilation": all("TransactionGroup" in x and "ModelEditSafety.Attach(t)" in x and "Не подтверждены новые имена после транзакции." in x and "group.Assimilate()" in x for x in (service,naming)),
    "Fluent scroll and checkbox": "window.SetBody(window.Scroll(body))" in forms and 'sheet.Children.Add(_cbRepeat)' in forms
}
sheet_service=(src/"SheetNamingService.cs").read_text()
sheet_pane=(src/"SheetNamingPane.cs").read_text()
sheet_rules=(src/"SheetNamingRules.cs").read_text()
checks.update({
    "fifth tab retains existing window and API bridge": all(t in naming for t in ('"4_Оформленные","Листы"','SheetNamingService.Apply(ui,document,activeView,scope,approved)','Request(ui=>','SheetNamingService.Selected(ui.ActiveUIDocument)')),
    "sheet pane has no Revit API and Russian insertion tokens": 'Autodesk.Revit' not in sheet_pane and 'SheetNamingRules.Insert(' in sheet_pane and 'SheetNamingRules.Labels' in sheet_pane,
    "kit and sheet-specific revision are read by exact source": all(t in sheet_service for t in ('GetParameters("SMNX_Комплект")','GroupBy(p=>p.Id)','GetCurrentRevision()','GetRevisionNumberOnSheet(current)')) and 'LookupParameter(' not in sheet_service,
    "entire sheet selection/number plan must match at apply": all(t in sheet_service for t in ('uidoc.ActiveView?.Id!=activeView','SheetNamingRules.SameScope(scope,Selected(uidoc))','var current=All(doc)','SheetNamingRules.PlanNumbers','numbers[x.Source.Id].Exact!=x.ExactNumber')),
    "only changed sheets assigned temporary then exact numbers": sheet_service.index('p.sheet.SheetNumber=temp')<sheet_service.index('p.sheet.SheetNumber=p.x.ExactNumber') and 'resolved.Where(p=>p.x.Source.Number!=p.x.ExactNumber)' in sheet_service,
    "strict before/after verification and rollback": all(t in sheet_service for t in ('ModelEditSafety.Attach(t)','Verify();','if(t.Commit()!=DB.TransactionStatus.Committed)','group.Assimilate()','group.RollBack()','v.number!=x.number||v.name!=x.name')),
    "hidden suffix bounded, unmarked numbers reserved": all(t in sheet_rules for t in ('k<=MaxSuffix','all.Where(x=>!moving.Contains(x.id))','r.Wanted==Visible(r.Original)','new string(Invisible,k)')),
    "hidden suffix disclosed and explicit approval": 'Revit получит уникальные номера с U+200B' in sheet_pane and 'MessageBoxResult.OK' in sheet_pane
})
for name,ok in checks.items():
    print(("PASS " if ok else "FAIL ")+name)
raise SystemExit(0 if all(checks.values()) else 1)
