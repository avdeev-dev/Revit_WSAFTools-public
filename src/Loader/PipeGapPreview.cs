using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
using P=VKiPT.Utilities.Shared.PipeGapProjection;
using D=System.Drawing;

namespace VKiPT.Utilities.Loader
{
    // Revit Idling only publishes detached immutable snapshots. The renderer
    // has its own STA dispatcher, so native Revit drag loops need not dispatch
    // our timer. No Revit API, mouse hook, transaction, or input injection there.
    internal static class PipeGapPreview
    {
        const double Foot=304.8;
        const string Title="Отображение зазора";
        static readonly Stopwatch Clock=Stopwatch.StartNew();
        static volatile GapPreviewFrame _frame;
        static GapPreviewRenderer _renderer;
        static long _lastSample,_lastAccess;
        static bool _enabled,_axis,_links;
        static string _status="";
        static double _max=1000;
        internal static PushButton Button;
        static string Settings=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","pipe_gap_preview.txt");
        static G.Point Project(XYZ p,View v)=>new G.Point(p.DotProduct(v.RightDirection),p.DotProduct(v.UpDirection));
        static double Parameter(Element e,BuiltInParameter key)
        {
            var p=e.get_Parameter(key);
            return p!=null&&p.StorageType==StorageType.Double?p.AsDouble():0;
        }
        static bool Read(Element e,View v,Transform transform,long link,out P.Profile result)
        {
            result=default(P.Profile);
            if(!((e.Location as LocationCurve)?.Curve is Line line)||!line.IsBound)return false;
            var a=Project(transform.OfPoint(line.GetEndPoint(0)),v);var b=Project(transform.OfPoint(line.GetEndPoint(1)),v);
            var axis=new G.Segment(e.Id.Value,a,b);
            if(!axis.Valid)return false;
            double radius=0;
            if(e is Pipe)radius=Parameter(e,BuiltInParameter.RBS_PIPE_OUTER_DIAMETER)/2;
            else if(e is Conduit)radius=Parameter(e,BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)/2;
            else if(e is Wall wall)
            {
                // In section the wall's location axis is not its cut profile.
                if(!(v is ViewPlan))return false;
                // LocationLine can be a finish face, not the wall centre.
                // Recover the two finite host side planes and shift the
                // projected axis to their actual midpoint. Skip ambiguous
                // compound/slanted walls instead of inventing a clearance.
                var n=axis.Direction;
                var normal=new G.Point(-n.Y,n.X);
                XYZ worldNormal=v.RightDirection.Multiply(normal.X).Add(v.UpDirection.Multiply(normal.Y));
                bool Offset(ShellLayerType side,out double value)
                {
                    value=0;bool found=false;
                    foreach(var reference in HostObjectUtils.GetSideFaces(wall,side))
                    {
                        if(!(wall.GetGeometryObjectFromReference(reference) is PlanarFace face))return false;
                        if(Math.Abs(transform.OfVector(face.FaceNormal).DotProduct(worldNormal))<0.99999)return false;
                        double x=transform.OfPoint(face.Origin).DotProduct(worldNormal);
                        if(found&&Math.Abs(value-x)>0.001)return false;
                        value=x;found=true;
                    }
                    return found;
                }
                if(!Offset(ShellLayerType.Exterior,out double exterior)||!Offset(ShellLayerType.Interior,out double interior))return false;
                radius=Math.Abs(exterior-interior)/2;
                if(Math.Abs(radius*2-wall.Width)>0.01)return false;
                axis=axis.Shift(normal*((exterior+interior)/2-axis.A.Dot(normal)));
            }
            else if(e is MEPCurve mep)
            {
                var n=axis.Direction;
                XYZ normal=v.RightDirection.Multiply(-n.Y).Add(v.UpDirection.Multiply(n.X));
                foreach(Connector c in mep.ConnectorManager.Connectors)
                {
                    if(c.ConnectorType!=ConnectorType.End)continue;
                    if(c.Shape==ConnectorProfileType.Round)radius=c.Radius;
                    else if(c.Shape==ConnectorProfileType.Rectangular||c.Shape==ConnectorProfileType.Oval)
                    {
                        var basis=c.CoordinateSystem;
                        double x=Math.Abs(transform.OfVector(basis.BasisX).DotProduct(normal))*c.Width/2;
                        double y=Math.Abs(transform.OfVector(basis.BasisY).DotProduct(normal))*c.Height/2;
                        radius=c.Shape==ConnectorProfileType.Oval?Math.Sqrt(x*x+y*y):x+y;
                    }
                    break;
                }
            }
            if(!G.Finite(radius)||radius<=0)return false;
            // Revit exposes actual insulation thickness on the host's insulation
            // element; don't silently substitute nominal pipe diameter.
            if(e is Pipe||e.Category?.Id.Value==(long)BuiltInCategory.OST_DuctCurves)
            {
                double ins=0;
                foreach(var id in InsulationLiningBase.GetInsulationIds(e.Document,e.Id))
                    if(e.Document.GetElement(id) is InsulationLiningBase layer)ins=Math.Max(ins,layer.Thickness);
                radius+=ins;
            }
            result=new P.Profile(axis,radius,link);return result.Valid;
        }
        internal static void Init()
        {
            try
            {
                if(File.Exists(Settings)&&new FileInfo(Settings).Length<128)
                {
                    var fields=File.ReadAllText(Settings).Trim().Split('|');
                    var number=fields.Length==4&&fields[0]=="v2"?fields[1]:fields.Length==1?fields[0]:"";
                    if(double.TryParse(number,NumberStyles.Float,CultureInfo.InvariantCulture,out var m)&&G.Finite(m)&&m>=10&&m<=100000)
                    {
                        _max=m;
                        if(fields.Length==4){_axis=fields[2]=="1";_links=fields[3]!="0";}
                    }
                }
            }catch{}
            RefreshIcons();
        }
        internal static void RefreshIcons()
        {
            if(Button==null)return;
            App.StateIcons(Button,_enabled?"gappreview_on":"gappreview","Зазоры",_enabled);
            string tip=(_enabled?"Включено":"Выключено")+". Выделите трубу и перетащите её за тело на плане или разрезе. "+
                (_axis?"Межосевое расстояние":"Чистый зазор")+" в проекции, с двух сторон. Радиус "+_max.ToString("0.#")+" мм."+(string.IsNullOrEmpty(_status)?"":" "+_status);
            App.RememberTip(Button.Name,tip);
            Button.ToolTip=App.TipsEnabled()?tip:"";
        }
        internal static void Toggle(UIApplication ui)
        {
            if(_enabled){Stop();return;}
            _enabled=true;_frame=null;_lastSample=0;_lastAccess=0;
            _renderer=new GapPreviewRenderer(()=>_frame);
            _renderer.Start();
            RefreshIcons();
            OnIdle(ui,null);
        }
        internal static void Stop()
        {
            _enabled=false;_frame=null;
            var previous=_renderer;_renderer=null;previous?.Stop();
            try{RefreshIcons();}catch{}
        }
        internal static void Invalidate()
        {
            if(!_enabled)return;
            _frame=null;_lastSample=0;
        }
        internal static void ViewActivated(object sender,ViewActivatedEventArgs e)=>Invalidate();
        internal static void DocumentChanged(object sender,Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)=>Invalidate();
        internal static void DocumentClosing(object sender,Autodesk.Revit.DB.Events.DocumentClosingEventArgs e)=>Invalidate();
        internal static void SelectionChanged(object sender,SelectionChangedEventArgs e)
        {
            // Do not cancel a drag merely because Revit repeats the same selection.
            var f=_frame;if(f==null)return;
            try{var ids=e.GetSelectedElements();if(ids.Count!=1||ids.First().Value!=f.Selected.Axis.Id)Invalidate();}
            catch{Invalidate();}
        }
        static void Status(string text)
        {if(_status==text)return;_status=text;try{RefreshIcons();}catch{}}
        static readonly BuiltInCategory[] Categories={BuiltInCategory.OST_PipeCurves,BuiltInCategory.OST_DuctCurves,
            BuiltInCategory.OST_CableTray,BuiltInCategory.OST_Conduit,BuiltInCategory.OST_Walls};
        // Broad native box for the screen's projected area, including possible
        // motion during this drag. Depth extends on both sides so it doesn't
        // accidentally select only one level of a plan or section.
        static Outline SearchArea(View v,double left,double top,double width,double height,double depth,double padding,Transform inverse)
        {
            var points=new List<XYZ>(8);
            foreach(double x in new[]{left-padding,left+width+padding})
            foreach(double y in new[]{top-height-padding,top+padding})
            foreach(double z in new[]{depth-10000,depth+10000})
                points.Add(inverse.OfPoint(v.RightDirection.Multiply(x).Add(v.UpDirection.Multiply(y)).Add(v.ViewDirection.Multiply(z))));
            return new Outline(new XYZ(points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z)),
                new XYZ(points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z)));
        }
        static void Collect(FilteredElementCollector collector,View v,Transform tr,long link,Outline search,
            P.Profile selected,List<P.Profile> target,double left,double top,double w,double h,double radius,long start,ref int examined)
        {
            using(var categories=new ElementMulticategoryFilter(Categories))
            using(var bounds=new BoundingBoxIntersectsFilter(search))
            foreach(var e in collector.WherePasses(categories).WherePasses(bounds).WhereElementIsNotElementType())
            {
                if(++examined>12000||Clock.ElapsedMilliseconds-start>1500)
                    throw new InvalidOperationException("Слишком много геометрии в области поиска; приблизьте вид.");
                if(link==0&&e.Id.Value==selected.Axis.Id)continue;
                P.Profile p;
                try{if(!Read(e,v,tr,link,out p))continue;}
                catch(Autodesk.Revit.Exceptions.ApplicationException){continue;}
                // Reject off-screen candidates cheaply. Never truncate a set
                // and pretend its first N elements contain the closest one.
                double pad=radius+p.HalfWidth;
                if(Math.Max(p.Axis.A.X,p.Axis.B.X)<left-pad||Math.Min(p.Axis.A.X,p.Axis.B.X)>left+w+pad||
                    Math.Max(p.Axis.A.Y,p.Axis.B.Y)<top-h-pad||Math.Min(p.Axis.A.Y,p.Axis.B.Y)>top+pad)continue;
                target.Add(p);
                if(target.Count>4000)throw new InvalidOperationException("Слишком много близких элементов; приблизьте вид.");
            }
        }
        internal static void OnIdle(object sender,IdlingEventArgs e)
        {
            if(!_enabled||!(sender is UIApplication ui)||GapPreviewNative.Mouse)return;
            long now=Clock.ElapsedMilliseconds;
            if(now-_lastAccess>=5000){_lastAccess=now;if(!App.CanUse("PipeGapPreview")){Stop();return;}}
            try
            {
                var uidoc=ui.ActiveUIDocument;var doc=uidoc?.Document;var v=uidoc?.ActiveView;
                if(doc==null||doc.IsFamilyDocument||doc.IsModifiable||v==null||v.IsTemplate||
                    !(v is ViewPlan||v is ViewSection&&(v.ViewType==ViewType.Section||v.ViewType==ViewType.Elevation)))
                {Invalidate();Status("Откройте план или разрез.");return;}
                var ids=uidoc.Selection.GetElementIds();
                if(ids.Count!=1||!(doc.GetElement(ids.First()) is Pipe p)||p.Pinned)
                {Invalidate();Status("Выделите одну незакреплённую трубу.");return;}
                // Check the actual UIView each idle, not only after a fixed
                // stale-frame timeout. Keep the candidate snapshot between
                // ordinary quiet idle intervals; Idling is not periodic by default.
                var views=uidoc.GetOpenUIViews();
                try
                {
                    var matches=views.Where(x=>x.ViewId==v.Id).ToArray();
                    if(matches.Length!=1){Invalidate();return;}
                    using(var rect=matches[0].GetWindowRectangle())
                    {
                        var corners=matches[0].GetZoomCorners();
                        if(rect==null||corners==null||corners.Count!=2){Invalidate();return;}
                        var screen=D.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
                        if(!GapPreviewNative.TryViewport(ui.MainWindowHandle,screen,out var owner,out var ownerRect,out var dpi))
                        {Invalidate();Status("Активное окно вида не подтверждено.");return;}
                        var a=Project(corners[0],v);var b=Project(corners[1],v);
                        double w=Math.Abs(a.X-b.X),h=Math.Abs(a.Y-b.Y),left=Math.Min(a.X,b.X),top=Math.Max(a.Y,b.Y);
                        if(w<1e-6||h<1e-6||!G.Finite(w)||!G.Finite(h)){Invalidate();return;}
                        double sx=screen.Width/w,sy=screen.Height/h;
                        if(!G.Finite(sx)||!G.Finite(sy)||sx<=0||sy<=0){Invalidate();return;}
                        var f=_frame;
                        // Native panning/zoom and document/selection changes require a new frame.
                        if(f!=null&&f.Document==doc.GetHashCode()&&f.View==v.Id.Value&&f.Selected.Axis.Id==p.Id.Value&&
                            f.Owner==owner&&f.OwnerRect==ownerRect&&f.Screen==screen&&f.Dpi==dpi&&
                            Math.Abs(f.Left-left)<1e-7&&Math.Abs(f.Top-top)<1e-7&&Math.Abs(f.Sx-sx)<1e-7&&Math.Abs(f.Sy-sy)<1e-7)
                        {
                            var error=_renderer?.LastError;
                            Status(!string.IsNullOrEmpty(error)?error:f.Others.Length==0?"Нет подходящих элементов в области поиска.":
                                "Готово: "+f.Others.Length+" элементов в области поиска. Перетащите трубу за тело.");
                            return;
                        }
                        _frame=null;
                        if(f==null&&now-_lastSample<250){e?.SetRaiseWithoutDelay();return;}
                        _lastSample=now;
                        if(!Read(p,v,Transform.Identity,0,out var selected)){Status("Не удалось определить наружный профиль прямой трубы в проекции.");return;}
                        double radius=_max/Foot;
                        double depth=((LocationCurve)p.Location).Curve.GetEndPoint(0).DotProduct(v.ViewDirection);
                        var others=new List<P.Profile>();int examined=0;
                        using(var search=SearchArea(v,left,top,w,h,depth,radius,Transform.Identity))
                        using(var collector=new FilteredElementCollector(doc,v.Id))
                            Collect(collector,v,Transform.Identity,0,search,selected,others,left,top,w,h,radius,now,ref examined);
#if REVIT2024
                        if(_links)
                        {
                            using(var links=new FilteredElementCollector(doc,v.Id).OfClass(typeof(RevitLinkInstance)).WhereElementIsNotElementType())
                            foreach(RevitLinkInstance link in links)
                            {
                                if(link.GetLinkDocument()==null)continue;
                                if(Clock.ElapsedMilliseconds-now>1500)throw new InvalidOperationException("Достигнут лимит поиска в связях; уменьшите область.");
                                var tr=link.GetTotalTransform();if(!tr.IsConformal||Math.Abs(tr.Scale-1)>1e-7)continue;
                                using(var search=SearchArea(v,left,top,w,h,depth,radius,tr.Inverse))
                                using(var collector=new FilteredElementCollector(doc,v.Id,link.Id))
                                    Collect(collector,v,tr,link.Id.Value,search,selected,others,left,top,w,h,radius,now,ref examined);
                            }
                        }
#endif
                        _frame=new GapPreviewFrame(owner,ownerRect,screen,dpi,doc.GetHashCode(),v.Id.Value,left,top,sx,sy,selected,others.ToArray(),radius,_axis);
                        Status(others.Count==0?"Нет подходящих элементов в области поиска.":"Готово: "+others.Count+" элементов в области поиска. Перетащите трубу за тело.");
                    }
                }
                finally{foreach(var view in views)view.Dispose();}
            }
            catch(Exception ex){_frame=null;Status("Не готово: "+ex.Message);Trace.WriteLine("VKiPT gap preview snapshot: "+ex.Message);}
        }
        internal static void Configure(IntPtr owner)
        {
            Invalidate();
            if(!GapPreviewSettingsDialog.TryShow(owner,Title,_max,_axis,_links,out double selected,out bool axis,out bool links))return;
            _max=selected;_axis=axis;_links=links;
            Directory.CreateDirectory(Path.GetDirectoryName(Settings));
            string temp=Settings+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,"v2|"+_max.ToString(CultureInfo.InvariantCulture)+"|"+(_axis?"1":"0")+"|"+(_links?"1":"0"));
                if(File.Exists(Settings))File.Replace(temp,Settings,null);else File.Move(temp,Settings);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
            RefreshIcons();
        }
    }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class PipeGapPreviewCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            if(!App.CanUse("PipeGapPreview"))return Result.Cancelled;
            if(data.Application.ActiveUIDocument==null)return Result.Cancelled;
            PipeGapPreview.Toggle(data.Application);return Result.Succeeded;
        }
    }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class PipeGapPreviewSettingsCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            if(!App.CanUse("PipeGapPreview"))return Result.Cancelled;
            try{using(HotUpdateQueue.EnterCommand())PipeGapPreview.Configure(data.Application.MainWindowHandle);return Result.Succeeded;}
            catch(Exception ex){TaskDialog.Show("Отображение зазора",ex.Message);return Result.Cancelled;}
        }
    }
}
