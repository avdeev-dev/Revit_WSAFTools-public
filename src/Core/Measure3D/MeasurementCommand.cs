using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Autodesk.Revit.UI.Selection;
using TaskDialog=Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class Measurement3DCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            var ui=data.Application;
            if(!Permissions.Allowed("Measurement3D"))return Result.Cancelled;
            if(!(ui.ActiveUIDocument?.ActiveView is View3D view)||view.IsTemplate||ui.ActiveUIDocument.Document.IsFamilyDocument)
            {TaskDialog.Show("Измерения 3D","Откройте пространственный вид проекта в режиме «ВКиПТ».");return Result.Cancelled;}
            try{MeasurementSession.Open(ui,view);return Result.Succeeded;}
            catch(Exception ex){message=ex.Message;CrashLog.Write(ex,"измерения 3D: открытие");return Result.Failed;}
        }
    }

    // Modeless session follows the existing WFAS ExternalEvent ownership pattern.
    // One session per Revit process, including across hot Core versions. No
    // transactions in point/floor measurement, no model-line creation.
    // Only the explicit native dimensions mode may create a verified dimension.
    internal sealed class MeasurementSession
    {
        internal const string ActivateSlot="VKiPT.Measure3D.Activate",StopSlot="VKiPT.Measure3D.Stop",ShortcutSlot="VKiPT.Measure3D.Shortcut.v2",ClearSlot="VKiPT.Measure3D.Clear.v1";
        readonly UIApplication app;
        readonly Document document;
        readonly ElementId viewId;
        readonly bool mainModeAtOpen;
        readonly FluentDialog window;
        readonly MeasurementPanel panel;
        readonly TasksBridge bridge;
        readonly MeasurementScreenOverlay graphics;
        readonly Action activate,stop;
        readonly Action<UIApplication,int,bool> shortcut;
        readonly Action<UIApplication> clearShortcut;
        SettingsSnapshot preferenceSnapshot;
        bool closed,disposed,busy,stopping,invalidated,quickResult;
        string lastOverlayWarning="";
        internal static void Open(UIApplication app,View3D view)=>StartOrRoute(app,0,true);

        // Entry for the existing strip ExternalEvent. Execute the picker in
        // this valid API callback, not by opening the panel or nesting a second
        // ExternalEvent. The hidden session owns the result and overlay.
        internal static void RunShortcut(UIApplication ui,int mode,bool settings)
        {
            if(!CommandStripSession.MainMode)throw new InvalidOperationException("Быстрые измерения доступны в основном режиме «ВКиПТ».");
            StartOrRoute(ui,mode,settings);
        }
        static void StartOrRoute(UIApplication ui,int mode,bool settings)
        {
            if(!Permissions.Allowed("Measurement3D"))throw new InvalidOperationException("Недостаточно прав для измерений 3D.");
            if(mode!=0&&mode!=2)throw new ArgumentOutOfRangeException(nameof(mode));
            if(!(ui?.ActiveUIDocument?.ActiveView is View3D view)||view.IsTemplate||ui.ActiveUIDocument.Document.IsFamilyDocument)
                throw new InvalidOperationException("Откройте пространственный вид проекта.");
            if(AppDomain.CurrentDomain.GetData(ShortcutSlot) is Action<UIApplication,int,bool> existing)
            {existing(ui,mode,settings);return;}
            // Old Core session can offer only the activation/stop contract.
            if(AppDomain.CurrentDomain.GetData(StopSlot) is Action previous)previous();
            if(AppDomain.CurrentDomain.GetData(ActivateSlot)!=null)
                throw new InvalidOperationException("Предыдущий замер ещё выполняется. Дождитесь окончания.");
            var session=new MeasurementSession(ui,view);
            try
            {
                AppDomain.CurrentDomain.SetData(ActivateSlot,session.activate);AppDomain.CurrentDomain.SetData(StopSlot,session.stop);
                AppDomain.CurrentDomain.SetData(ShortcutSlot,session.shortcut);AppDomain.CurrentDomain.SetData(ClearSlot,session.clearShortcut);
                session.app.Idling+=session.OnIdle;session.app.Application.DocumentChanged+=session.OnDocumentChanged;
                session.HandleShortcut(ui,mode,settings);
            }
            catch{session.StopInApi();throw;}
        }
        internal static void ClearShortcut(UIApplication ui)
        {
            // Never create a measurement session or open its window to clear.
            if(!CommandStripSession.MainMode||!Permissions.Allowed("Measurement3D")||
                !(ui?.ActiveUIDocument?.ActiveView is View3D view)||view.IsTemplate||ui.ActiveUIDocument.Document.IsFamilyDocument)return;
            if(AppDomain.CurrentDomain.GetData(ClearSlot) is Action<UIApplication> clear)clear(ui);
        }
        MeasurementSession(UIApplication app,View3D view)
        {
            this.app=app;document=view.Document;viewId=view.Id;mainModeAtOpen=CommandStripSession.MainMode;
            window=new FluentDialog(app.MainWindowHandle,"Измерения 3D · "+VersionInfo.Version,530,620,370,430);
            graphics=new MeasurementScreenOverlay(app,window);
            panel=new MeasurementPanel(window,Measure,()=>Request(ui=>ClearMeasurement(ui,"Измерения очищены."),false),()=>Request(ui=>TryRefreshLinks(),false),()=>window.Close(),ClearAfterModeChange,SavePreferences);
            window.SetBody(panel);bridge=TasksBridge.Create();activate=()=>{
                if(closed||disposed||busy)return;
                if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
                if(!window.IsVisible)window.Show();window.Activate();
            };
            stop=StopInApi;shortcut=HandleShortcut;
            clearShortcut=ui=>{
                if(closed||disposed||!SameView(ui)||mainModeAtOpen!=CommandStripSession.MainMode||!Permissions.Allowed("Measurement3D"))return;
                if(busy)throw new InvalidOperationException("Сначала завершите текущий замер.");
                if(!panel.HasResult)return;
                // Only this session's screen annotations and readout. A native
                // Revit Dimension remains in the model; no transaction.
                ClearMeasurement(ui,"Измерения очищены.");
            };
            window.Closed+=(s,e)=>{
                closed=true;
                // The screen window must go away even before Revit is idle.
                try{graphics.Suspend();}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: скрытие наложения");}
                // Release graphics promptly via the API bridge; Idling disposes
                // the bridge outside its executing handler, even if a raise fails.
                if(!busy&&!stopping&&!disposed)bridge.TryRun(ui=>ClearGraphics(ui),out _);
            };
        }
        bool ReloadPreferences(out MeasurementPreferences preferences)
        {
            preferences=new MeasurementPreferences();
            try
            {
                preferenceSnapshot=MeasurementPreferenceStore.Snapshot();
                preferences=MeasurementPreferenceStore.Load(preferenceSnapshot);
                panel.ApplyPreferences(preferences);return true;
            }
            catch(Exception ex)
            {
                panel.ApplyPreferences(preferences);
                panel.SetStatus("Настройки измерений не прочитаны: "+ex.Message+" Сохраните параметры заново.");
                CrashLog.Write(ex,"измерения 3D: чтение настроек");return false;
            }
        }
        void SavePreferences(MeasurementPreferences preferences)
        {
            // No Revit API: called from the modeless settings WPF controls.
            preferenceSnapshot=MeasurementPreferenceStore.Save(preferenceSnapshot??MeasurementPreferenceStore.Snapshot(),preferences);
        }
        void HandleShortcut(UIApplication ui,int mode,bool settings)
        {
            if(busy)throw new InvalidOperationException("Сначала завершите текущий замер.");
            if(closed||disposed||!SameView(ui)||mainModeAtOpen!=CommandStripSession.MainMode)
            {
                StopInApi();
                if(AppDomain.CurrentDomain.GetData(ShortcutSlot)!=null)throw new InvalidOperationException("Предыдущий сеанс измерений ещё закрывается.");
                StartOrRoute(ui,mode,settings);return;
            }
            RequireView(ui);
            // Left click is always a quick command, even when a previous
            // settings window is open. Only explicit settings may activate it.
            if(!settings&&window.IsVisible)window.Hide();
            panel.SelectMode(mode);
            // Load the latest local saved choices; refresh linked instances
            // in the actual active document, never reuse another view's list.
            if(mode==2||settings)TryRefreshLinks();
            bool valid=ReloadPreferences(out var preferences);
            if(settings){activate();return;}
            var options=preferences.ForMode(mode);
            if(!valid||(mode==2&&!panel.CanMeasureFloor))
            {
                if(valid&&mode==2&&!panel.SavedFloorUnavailable)panel.SetStatus("Не найден подходящий загруженный источник пола.");
                ReportShortcutDiagnostic(mode,panel.StatusText+"\nДля изменения параметров нажмите ПКМ по быстрой кнопке.");
                return;
            }
            busy=true;panel.SetBusy(true);panel.SetStatus("Выберите точки в 3D-виде.");
            bool cancelled=false,completed=false;
            string diagnostic=null,diagnosticDetail=null;
            try
            {
                graphics.Suspend();if(window.IsVisible)window.Hide();
                bool numeric=Perform(ui,options);
                quickResult=numeric;completed=true;
                if(MeasurementShortcutPolicy.ResultNeedsDiagnostic(numeric,lastOverlayWarning))
                {
                    diagnostic=panel.ResultHeading+"\n"+panel.StatusText;
                    diagnosticDetail=panel.ResultDetails;
                }
            }
            catch(Autodesk.Revit.Exceptions.OperationCanceledException)
            {cancelled=true;panel.SetStatus("Выбор отменён. Предыдущий замер сохранён.");}
            catch(Exception ex)
            {
                panel.SetStatus("Замер не выполнен: "+ex.Message);CrashLog.Write(ex,"измерения 3D: быстрая команда");
                diagnostic=panel.StatusText;
            }
            finally
            {
                busy=false;if(!closed&&!disposed)
                {
                    panel.SetBusy(false);
                    if(SameView(ui))UpdateGraphics(ui);
                    if(completed&&quickResult&&diagnostic==null&&MeasurementShortcutPolicy.OverlayUnavailable(lastOverlayWarning))
                    {
                        diagnostic=panel.ResultHeading+"\n"+panel.StatusText;
                        diagnosticDetail=panel.ResultDetails;
                    }
                    if(cancelled&&!quickResult&&!window.IsVisible)StopInApi();
                }
            }
            // One short diagnostic after a failed direct action only. Never
            // automatically open the main measurement window, including on idle.
            if(!cancelled&&!closed&&!disposed&&diagnostic!=null)ReportShortcutDiagnostic(mode,diagnostic,diagnosticDetail);
        }
        static void ReportShortcutDiagnostic(int mode,string text,string detail=null)
        {
            var dialog=new TaskDialog(MeasurementShortcutPolicy.Caption(mode,false)){MainContent=text,CommonButtons=TaskDialogCommonButtons.Ok};
            if(!string.IsNullOrWhiteSpace(detail))dialog.ExpandedContent=detail;
            dialog.Show();
        }
        bool SameView(UIApplication ui)=>document.IsValidObject&&ui.ActiveUIDocument?.Document!=null&&ui.ActiveUIDocument.Document.Equals(document)&&ui.ActiveUIDocument.ActiveView?.Id==viewId;
        View3D RequireView(UIApplication ui)
        {
            if(closed||disposed||mainModeAtOpen!=CommandStripSession.MainMode||!Permissions.Allowed("Measurement3D")||!SameView(ui)||!(ui.ActiveUIDocument.ActiveView is View3D view)||view.IsTemplate)
                throw new InvalidOperationException("Исходный 3D-вид или режим больше недоступен. Откройте инструмент снова.");
            return view;
        }
        void OnDocumentChanged(object sender,DocumentChangedEventArgs e)
        {
            // Notification only: do not access WPF or graphics API from a
            // document change callback. Clear on the next valid context.
            try{if(!disposed&&e.GetDocument().Equals(document))invalidated=true;}catch{invalidated=true;}
        }
        void ClearAfterModeChange()
        {
            // Pure WPF overlay operation; no Revit API call from the control.
            try{graphics.Clear();lastOverlayWarning="";quickResult=false;}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: очистка при смене режима");}
        }
        void UpdateGraphics(UIApplication ui)
        {
            try
            {
                graphics.Update(ui,(View3D)ui.ActiveUIDocument.ActiveView);
                string warning=graphics.LastWarning??"";
                if(warning!=lastOverlayWarning&&!closed&&warning.Length!=0)panel.SetStatus(warning);
                if(quickResult&&!window.IsVisible&&warning!=lastOverlayWarning&&MeasurementShortcutPolicy.OverlayUnavailable(warning))
                    StripLocal.Log("MEASURE3D overlay unavailable: "+warning);
                lastOverlayWarning=warning;
            }
            catch(Exception ex)
            {
                CrashLog.Write(ex,"измерения 3D: обновление наложения");
                try{graphics.Suspend();}catch{}
                lastOverlayWarning="Экранное наложение недоступно. Для просмотра результата откройте настройки измерения.";
                if(!closed)panel.SetStatus(lastOverlayWarning);
            }
        }
        void OnIdle(object sender,IdlingEventArgs e)
        {
            if(disposed||busy)return;
            var ui=sender as UIApplication??app;
            try
            {
                if(closed||mainModeAtOpen!=CommandStripSession.MainMode||!Permissions.Allowed("Measurement3D")||!SameView(ui)){StopInApi();return;}
                if(invalidated)
                {
                    invalidated=false;
                    if(!window.IsVisible){StopInApi();return;}
                    ClearMeasurement(ui,"Модель изменилась. Выполните новый замер.");TryRefreshLinks();
                }
                else UpdateGraphics(ui);
            }
            catch(Exception ex){CrashLog.Write(ex,"измерения 3D: жизненный цикл");StopInApi();}
        }
        void StopInApi()
        {
            if(disposed)return;stopping=true;
            try{if(!closed)window.Close();}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: закрытие");closed=true;}
            if(busy)return;disposed=true;closed=true;
            try{app.Idling-=OnIdle;}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: снятие Idling");}
            try{app.Application.DocumentChanged-=OnDocumentChanged;}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: снятие DocumentChanged");}
            try{ClearGraphics(app);}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: очистка графики");}
            try{graphics.Dispose();}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: удаление графики");}
            try{bridge.Dispose();}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: закрытие внешнего события");}
            finally
            {
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(ActivateSlot),activate))AppDomain.CurrentDomain.SetData(ActivateSlot,null);
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(StopSlot),stop))AppDomain.CurrentDomain.SetData(StopSlot,null);
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(ShortcutSlot),shortcut))AppDomain.CurrentDomain.SetData(ShortcutSlot,null);
                if(ReferenceEquals(AppDomain.CurrentDomain.GetData(ClearSlot),clearShortcut))AppDomain.CurrentDomain.SetData(ClearSlot,null);
            }
        }
        void TryRefreshLinks()
        {
            try{RefreshLinks();}
            catch(Exception ex){panel.SetLinks(Array.Empty<MeasurementLinkChoice>());panel.SetStatus("Связи недоступны: "+ex.Message+". Другие режимы доступны.");CrashLog.Write(ex,"измерения 3D: список связей");}
        }
        void RefreshLinks()
        {
            RequireView(app);
            var list=new List<MeasurementLinkChoice>();
            foreach(var instance in new FilteredElementCollector(document).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
            {
                var linked=instance.GetLinkDocument();if(linked==null)continue;
                if(list.Count>=128)throw new InvalidOperationException("Более 128 загруженных экземпляров связей; список не построен.");
                string[] ws=Array.Empty<string>();
                if(linked.IsWorkshared)
                {
                    ws=new FilteredWorksetCollector(linked).OfKind(WorksetKind.UserWorkset).ToWorksets().Select(x=>x.Name).OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase).ToArray();
                    if(ws.Length>1500)throw new InvalidOperationException("Слишком много рабочих наборов в связи "+instance.Name+".");
                }
                list.Add(new MeasurementLinkChoice{Id=instance.UniqueId,Caption=$"{instance.Name} · экз. {instance.Id.Value}",Worksets=ws,
                    IsArchitecture=MeasurementFloor.IsCandidateLink(instance,false),IsStructural=MeasurementFloor.IsCandidateLink(instance,true)});
            }
            panel.SetLinks(list.OrderBy(x=>x.Caption,StringComparer.CurrentCultureIgnoreCase).ToArray());
        }
        void Request(Action<UIApplication> action,bool hide)
        {
            if(closed||disposed||busy)return;busy=true;panel.SetBusy(true);panel.SetStatus("Ожидание Revit…");
            if(!bridge.TryRun(ui=>{
                try
                {
                    RequireView(ui);
                    if(hide){graphics.Suspend();if(window.IsVisible)window.Hide();}
                    action(ui);
                }
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){if(!closed)panel.SetStatus("Выбор отменён. Предыдущий замер сохранён.");}
                catch(Exception ex){if(!closed)panel.SetStatus("Замер не выполнен: "+ex.Message);CrashLog.Write(ex,"измерения 3D: операция");}
                finally
                {
                    busy=false;
                    if(!closed&&!disposed)
                    {
                        panel.SetBusy(false);
                        if(hide&&mainModeAtOpen==CommandStripSession.MainMode&&SameView(ui))
                        {
                            if(!window.IsVisible){window.Show();window.Activate();}
                            UpdateGraphics(ui);
                        }
                    }
                }
            },out string error)){busy=false;panel.SetBusy(false);panel.SetStatus(error);}
        }
        void ClearGraphics(UIApplication ui){graphics.Clear();lastOverlayWarning="";quickResult=false;}
        void ClearMeasurement(UIApplication ui,string text)
        {
            ClearGraphics(ui);if(!closed){panel.ClearResult();panel.SetStatus(string.IsNullOrEmpty(graphics.LastWarning)?text:text+" "+graphics.LastWarning);}
        }
        internal void Measure(MeasurementOptions options)=>Request(ui=>{quickResult=Perform(ui,options);},true);
        bool Perform(UIApplication ui,MeasurementOptions options)
        {
            var view=RequireView(ui);var selection=ui.ActiveUIDocument.Selection;
            MeasurementReadout result;bool numeric=true,permanent=false;
            if(options.Mode==0)
            {
                // PointOnElement obtains a real picked surface point. PickPoint
                // would depend on the sketch plane and is deliberately not used.
                var first=PickPhysicalReference(selection,options.PickLinked,
                    "Измерения 3D: укажите первую точку на физическом элементе (Esc — отмена)");
                XYZ a=ReadPickedPoint(first);RequireView(ui);
                if(options.Direction==MeasurementDirection.Spatial)
                {
                    XYZ b=PickPoint(selection,options.PickLinked,"Измерения 3D: укажите вторую точку на физическом элементе (Esc — отмена)");
                    RequireView(ui);result=MeasurementElement.FreeBetween(a,b);
                }
                else
                {
                    // Exactly two clicks, actual geometry of the chosen
                    // reference is read from the selection (no separate plane).
                    var target=PickPhysicalReference(selection,options.PickLinked,
                        options.PerpendicularFromFirst?(options.Direction==MeasurementDirection.Auto?"Выберите второй элемент — автоматический перпендикуляр (Esc — отмена)":"Выберите второй элемент, по нормали первой поверхности (Esc — отмена)"):"Выберите второй элемент, к грани/ребру которого нужен угол 90° (Esc — отмена)");
                    RequireView(ui);
                    try{result=options.PerpendicularFromFirst
                        ?MeasurementPerpendicular.FromFirst(document,first,target,options.Direction,options.PickLinked)
                        :MeasurementPerpendicular.Between(document,a,target,options.Direction,options.PickLinked);}
                    catch(InvalidOperationException ex)
                    {result=new MeasurementReadout{Title="Перпендикуляр не подтверждён",Detail=ex.Message};numeric=false;}
                }
            }
            else if(options.Mode==1)
            {
                result=MeasurementNativeDimension.Create(ui,view,options.DimensionVertical,options.PickLinked,options.DimensionKeepLocalPlane,options.DimensionAxes,out permanent);
            }
            else
            {
                // PointOnElement is the single native pick type which can
                // admit host surfaces and references in loaded links together.
                var filter=new MeasurementSurfaceSelection(document,options.PickLinked);
                var picked=selection.PickObject(ObjectType.PointOnElement,filter,
                    options.PickLinked?"Укажите поверхность элемента основной модели или связи (Esc — отмена)":"Укажите поверхность элемента основной модели (Esc — отмена)");
                RequireView(ui);var resolved=Resolve(picked,true);
                RevitLinkInstance link=null;
                if(!string.IsNullOrEmpty(options.LinkId))
                {
                    link=document.GetElement(options.LinkId) as RevitLinkInstance;
                    if(link==null||!link.IsValidObject||link.GetLinkDocument()==null)throw new InvalidOperationException("Выбранный экземпляр связи недоступен. Обновите связи.");
                }
                var h=MeasurementFloor.Calculate(document,view,resolved.element,resolved.transform,resolved.point,link,options.FloorWorkset,options.IncludeInsulation,options.Whole,options.SearchMm,options.Structural);
                result=new MeasurementReadout{Title=h.Summary,Detail=h.Detail};numeric=h.Success;
                if(h.Success&&h.Lower!=null&&h.Floor!=null)
                {
                    var delta=h.Lower.Z-h.Floor.Z;
                    result.Lines.Add(new MeasurementGraphicLine{A=h.Floor,B=h.Lower,Label=MeasurementElement.Mm(Math.Abs(delta)<=U.Mm(.1)?0:delta),Color=2});
                }
            }
            RequireView(ui);invalidated=false;
            // Don't retain an older graphic after a new numerical result, and
            // never imply graphics succeeded when rendering is unavailable.
            string warning="";
            try
            {
                graphics.Clear();
                if(result.Lines.Count>0)graphics.Show(ui,view,result.Lines);
                warning=graphics.LastWarning;
            }
            catch(Exception ex){warning="Графика недоступна: "+ex.Message;CrashLog.Write(ex,"измерения 3D: временная графика");try{ClearGraphics(ui);}catch{}}
            lastOverlayWarning=warning??"";
            string outcome=options.Mode==1?(permanent?"Размер Revit создан в активном виде.":"Временный размер рядом с элементами. Модель не изменена."):
                numeric?"Замер завершён. Модель не изменена.":options.Mode==0?"Перпендикуляр не подтверждён. Модель не изменена.":"Достоверная высота не получена. Модель не изменена.";
            panel.Result(result.Title,result.Detail);panel.SetStatus(warning.Length==0?outcome:outcome+" "+warning);
            return numeric;
        }
        Reference PickPhysicalReference(Selection selection,bool allowLinks,string prompt)
        {
            var filter=new MeasurementSurfaceSelection(document,allowLinks,physicalOnly:true);
            var reference=selection.PickObject(ObjectType.PointOnElement,filter,prompt);
            // Revalidate the actual returned reference (not just hover) so
            // free and perpendicular measurements share the same gate.
            if(!filter.AllowReference(reference,null))
                throw new InvalidOperationException("Выберите физический элемент модели, а не уровень, ось, опорную плоскость или аннотацию.");
            return reference;
        }
        XYZ PickPoint(Selection selection,bool allowLinks,string prompt)
        {
            return ReadPickedPoint(PickPhysicalReference(selection,allowLinks,prompt));
        }
        XYZ ReadPickedPoint(Reference r)
        {
            var p=r?.GlobalPoint;
            if(p==null||!MeasurementElement.Point(p).Finite)throw new InvalidOperationException("Revit не вернул пространственную точку на поверхности.");
            if(document.GetElement(r.ElementId) is RevitLinkInstance)Resolve(r,true); // validate linked hit coordinates, never guess a transform
            return p;
        }
        (Element element,Transform transform,XYZ point) Resolve(Reference reference,bool requirePoint)
        {
            var hostElement=document.GetElement(reference.ElementId);
            if(hostElement==null||!hostElement.IsValidObject)throw new InvalidOperationException("Выбранный элемент недоступен.");
            Element element=hostElement;Transform transform=Transform.Identity;
            if(hostElement is RevitLinkInstance link)
            {
                var linked=link.GetLinkDocument();if(linked==null||reference.LinkedElementId==ElementId.InvalidElementId)throw new InvalidOperationException("Не определён элемент связи. Включите выбор элемента из связанной модели.");
                element=linked.GetElement(reference.LinkedElementId);transform=link.GetTotalTransform();
                if(element==null||!element.IsValidObject||element is RevitLinkInstance)throw new InvalidOperationException("Вложенная или недоступная связь не поддерживается для этого замера.");
            }
            var point=reference.GlobalPoint;
            if(requirePoint)
            {
                if(point==null||!MeasurementElement.Point(point).Finite)throw new InvalidOperationException("Не получена точка на элементе; укажите поверхность в 3D-виде.");
                // Broad phase only: disallow an implausible linked point rather
                // than guessing whether another coordinate transform is needed.
                if(hostElement is RevitLinkInstance)
                {
                    var bb=element.get_BoundingBox(null);if(bb==null)throw new InvalidOperationException("Нет габарита связанного элемента для проверки координат.");
                    var local=bb.Transform.Inverse.OfPoint(transform.Inverse.OfPoint(point));double pad=U.Mm(20);
                    if(local.X<bb.Min.X-pad||local.X>bb.Max.X+pad||local.Y<bb.Min.Y-pad||local.Y>bb.Max.Y+pad||local.Z<bb.Min.Z-pad||local.Z>bb.Max.Z+pad)
                        throw new InvalidOperationException("Координата щелчка не совпадает с выбранным элементом связи; замер не выполнен.");
                }
            }
            return (element,transform,point);
        }
    }
}
