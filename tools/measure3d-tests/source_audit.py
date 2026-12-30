from pathlib import Path
import re
root=Path(__file__).resolve().parents[2]
read=lambda p:(root/p).read_text(encoding='utf-8-sig')
cmd=read('src/Core/Measure3D/MeasurementCommand.cs');pane=read('src/Core/Measure3D/MeasurementPanel.cs');element=read('src/Core/Measure3D/MeasurementElement.cs');app=read('src/Loader/App.cs');registry=read('src/Shared/ToolsRegistryCatalog.cs')
checks={
 'native ribbon command strictly Test and registry-gated': all(x in app for x in ('CreateRibbonPanel(TabName,"Измерения — тест")','Button("VKiPT_Measurement3D"','"VKiPT.Utilities.Measurement3DCommand"')) and '"Измерения — тест"' in re.search(r'TestPanels\s*=\s*new HashSet<string>[^;]+;',app,re.S)[0] and '"Measurement3D"' in re.search(r'Experimental\s*=\s*new HashSet<string>[^;]+;',registry,re.S)[0] and 'ExperimentalMode.Enabled||!Permissions.Allowed("Measurement3D")' in cmd,
 'modeless UI detached and existing bridge': 'Autodesk.Revit' not in pane and 'TasksBridge.Create()' in cmd and 'bridge.TryRun(ui=>' in cmd and 'RequireView(ui)' in cmd,
 '3D surface picks not work plane; link identity and transform': all(x in cmd for x in ('ObjectType.PointOnElement','reference.LinkedElementId','GetTotalTransform()','reference.GlobalPoint','transform.Inverse.OfPoint(point)')) and '.PickPoint(' not in cmd,
 'no persistent geometry, transaction or visibility modification': not any(x in cmd+element for x in ('new Transaction(','DirectShape.CreateElement','NewModelCurve','SetCategoryHidden','HideElements','SetSectionBox','SetElementIds','Document.Delete(')),
 'exact measured distance and estimate labelled': all(x in element for x in ('MeasurementMath.Distance','loc.Curve.Length','RBS_PIPE_OUTER_DIAMETER','по сетке поверхностей, оценка','face.Triangulate(1.0)','MaxVertices=100000','Превышен предел обработки геометрии')),
 'close and clear on view/document/mode changes': all(x in cmd for x in ('SameView(ui)','DocumentChanged+=','DocumentChanged-=','Idling-=','graphics.Clear()','graphics.Dispose()','bridge.Dispose()','invalidated=true')) and 'MeasurementSession.StopSlot' in read('src/Core/Tasks/TasksHost.cs') and 'VKiPT.Measure3D.Stop' in app,
 'floor requires explicit link and numeric range; uses real point and preserves result status': all(x in pane for x in ('request.LinkId=','request.FloorWorkset=','mm>=100&&mm<=30000')) and 'MeasurementFloor.Calculate(document,view,resolved.element,resolved.transform,resolved.point,link' in cmd and 'numeric=h.Success' in cmd,
 'graphics failures disclosed': 'warning=graphics.LastWarning' in cmd and 'Графика недоступна' in cmd,
}
for name,ok in checks.items():
 assert ok,name
 print('PASS '+name)
