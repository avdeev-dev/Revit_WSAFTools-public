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
            if(!ExperimentalMode.Enabled||!Permissions.Allowed("Measurement3D"))return Result.Cancelled;
            if(!(ui.ActiveUIDocument?.ActiveView is View3D view)||view.IsTemplate||ui.ActiveUIDocument.Document.IsFamilyDocument)
            {TaskDialog.Show("Измерения 3D","Откройте пространственный вид проекта и выполните команду в режиме «Тест».");return Result.Cancelled;}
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
        internal const string ActivateSlot="VKiPT.Measure3D.Activate",StopSlot="VKiPT.Measure3D.Stop";
        readonly UIApplication app;
        readonly Document document;
        readonly ElementId viewId;
        readonly FluentDialog window;
        readonly MeasurementPanel panel;
        readonly TasksBridge bridge;
        readonly MeasurementScreenOverlay graphics;
        readonly Action activate,stop;
        bool closed,disposed,busy,stopping,invalidated;
        string lastOverlayWarning="";
        internal static void Open(UIApplication app,View3D view)
        {
            if(AppDomain.CurrentDomain.GetData(ActivateSlot) is Action present){present();return;}
            var session=new MeasurementSession(app,view);
            try
            {
                AppDomain.CurrentDomain.SetData(ActivateSlot,session.activate);AppDomain.CurrentDomain.SetData(StopSlot,session.stop);
                session.app.Idling+=session.OnIdle;session.app.Application.DocumentChanged+=session.OnDocumentChanged;
                session.TryRefreshLinks();session.window.Show();
            }
            catch{session.StopInApi();throw;}
        }
        MeasurementSession(UIApplication app,View3D view)
        {
            this.app=app;document=view.Document;viewId=view.Id;
            window=new FluentDialog(app.MainWindowHandle,"Измерения 3D · "+VersionInfo.Version,530,620,370,430);
            graphics=new MeasurementScreenOverlay(app,window);
            panel=new MeasurementPanel(window,Measure,()=>Request(ui=>ClearMeasurement(ui,"Измерения очищены."),false),()=>Request(ui=>TryRefreshLinks(),false),()=>window.Close(),ClearAfterModeChange);
            window.SetBody(panel);bridge=TasksBridge.Create();activate=()=>{
                if(closed||disposed||busy)return;
                if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
                if(!window.IsVisible)window.Show();window.Activate();
            };
            stop=StopInApi;
            window.Closed+=(s,e)=>{
                closed=true;
                // The screen window must go away even before Revit is idle.
                try{graphics.Suspend();}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: скрытие наложения");}
                // Release graphics promptly via the API bridge; Idling disposes
                // the bridge outside its executing handler, even if a raise fails.
                if(!busy&&!stopping&&!disposed)bridge.TryRun(ui=>ClearGraphics(ui),out _);
            };
        }
        bool SameView(UIApplication ui)=>document.IsValidObject&&ui.ActiveUIDocument?.Document!=null&&ui.ActiveUIDocument.Document.Equals(document)&&ui.ActiveUIDocument.ActiveView?.Id==viewId;
        View3D RequireView(UIApplication ui)
        {
            if(closed||disposed||!ExperimentalMode.Enabled||!SameView(ui)||!(ui.ActiveUIDocument.ActiveView is View3D view)||view.IsTemplate)
                throw new InvalidOperationException("Исходный 3D-вид или режим «Тест» больше недоступен. Откройте инструмент снова.");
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
            try{graphics.Clear();lastOverlayWarning="";}catch(Exception ex){CrashLog.Write(ex,"измерения 3D: очистка при смене режима");}
        }
        void UpdateGraphics(UIApplication ui)
        {
            try
            {
                graphics.Update(ui,(View3D)ui.ActiveUIDocument.ActiveView);
                string warning=graphics.LastWarning??"";
                if(warning!=lastOverlayWarning&&!closed&&warning.Length!=0)panel.SetStatus(warning);
                lastOverlayWarning=warning;
            }
            catch(Exception ex)
            {
                CrashLog.Write(ex,"измерения 3D: обновление наложения");
                try{graphics.Suspend();}catch{}
                if(!closed)panel.SetStatus("Экранное наложение недоступно. Численный результат остаётся в окне.");
            }
        }
        void OnIdle(object sender,IdlingEventArgs e)
        {
            if(disposed||busy)return;
            var ui=sender as UIApplication??app;
            try
            {
                if(closed||!ExperimentalMode.Enabled||!SameView(ui)){StopInApi();return;}
                if(invalidated){invalidated=false;ClearMeasurement(ui,"Модель изменилась. Выполните новый замер.");TryRefreshLinks();}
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
                        if(hide&&ExperimentalMode.Enabled&&SameView(ui))
                        {
                            if(!window.IsVisible){window.Show();window.Activate();}
                            UpdateGraphics(ui);
                        }
                    }
                }
            },out string error)){busy=false;panel.SetBusy(false);panel.SetStatus(error);}
        }
        void ClearGraphics(UIApplication ui){graphics.Clear();lastOverlayWarning="";}
        void ClearMeasurement(UIApplication ui,string text)
        {
            ClearGraphics(ui);if(!closed){panel.ClearResult();panel.SetStatus(string.IsNullOrEmpty(graphics.LastWarning)?text:text+" "+graphics.LastWarning);}
        }
        internal void Measure(MeasurementOptions options)=>Request(ui=>{
            var view=RequireView(ui);var selection=ui.ActiveUIDocument.Selection;
            MeasurementReadout result;bool numeric=true,permanent=false;
            if(options.Mode==0)
            {
                // PointOnElement obtains a real picked surface point. PickPoint
                // would depend on the sketch plane and is deliberately not used.
                XYZ a=PickPoint(selection,"Измерения 3D: укажите первую точку на поверхности (Esc — отмена)");
                RequireView(ui);
                XYZ b=PickPoint(selection,"Измерения 3D: укажите вторую точку на поверхности (Esc — отмена)");
                RequireView(ui);result=MeasurementElement.Between(a,b,options.Direction);
            }
            else if(options.Mode==1)
            {
                result=MeasurementNativeDimension.Create(ui,view,options.DimensionVertical,options.PickLinked,out permanent);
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
                warning=graphics.LastWarning;lastOverlayWarning=warning??"";
            }
            catch(Exception ex){warning="Графика недоступна: "+ex.Message;CrashLog.Write(ex,"измерения 3D: временная графика");try{ClearGraphics(ui);}catch{}}
            string outcome=options.Mode==1?(permanent?"Размер Revit создан в активном виде.":"Временный размер рядом с элементами. Модель не изменена."):
                numeric?"Замер завершён. Модель не изменена.":"Достоверная высота не получена. Модель не изменена.";
            panel.Result(result.Title,result.Detail);panel.SetStatus(warning.Length==0?outcome:outcome+" "+warning);
        },true);
        XYZ PickPoint(Selection selection,string prompt)
        {
            var r=selection.PickObject(ObjectType.PointOnElement,new MeasurementSurfaceSelection(document,true),prompt);var p=r?.GlobalPoint;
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
