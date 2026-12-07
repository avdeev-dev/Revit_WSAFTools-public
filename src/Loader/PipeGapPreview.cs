using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
using WF=System.Windows.Forms;
using D=System.Drawing;

namespace VKiPT.Utilities.Loader
{
    // Experimental cursor-based plan overlay. Never calls Revit API from a timer,
    // never modifies the document, never intercepts input or installs mouse hooks.
    internal static class PipeGapPreview
    {
        const double Foot=304.8;
        const string Title="Отображение зазора";
        static readonly Stopwatch Clock=Stopwatch.StartNew();
        static WF.Timer _timer;
        static Overlay _overlay;
        static Frame _frame;
        static bool _down,_drag,_blocked;
        static G.Point _press;
        static long _lastSample,_lastAccess;
        static bool _enabled;
        static double _max=1000;
        internal static PushButton Button;
        static string Settings=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","pipe_gap_preview.txt");
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out NativeRect r);
        [StructLayout(LayoutKind.Sequential)] struct NativePoint{internal int X,Y;}
        [StructLayout(LayoutKind.Sequential)] struct NativeRect{internal int L,T,R,B;}
        static bool Key(int k)=>(GetAsyncKeyState(k)&0x8000)!=0;
        static bool Mouse=>Key(1);
        sealed class Frame
        {
            internal IntPtr Owner;
            internal D.Rectangle Screen,OwnerRect;
            internal double Left,Top,Sx,Sy;
            internal long At;
            internal G.Segment Selected;
            internal List<G.Segment> Others;
            internal G.Point Model(G.Point p)=>new G.Point(Left+(p.X-Screen.Left)/Sx,Top-(p.Y-Screen.Top)/Sy);
            internal D.PointF Pixel(G.Point p)=>new D.PointF((float)((p.X-Left)*Sx),(float)((Top-p.Y)*Sy));
        }
        static D.Rectangle Rect(NativeRect r)=>D.Rectangle.FromLTRB(r.L,r.T,r.R,r.B);
        static bool In(D.Rectangle r,G.Point p)=>p.X>=r.Left&&p.X<r.Right&&p.Y>=r.Top&&p.Y<r.Bottom;
        static G.Point Project(XYZ p,View v)=>new G.Point(p.DotProduct(v.RightDirection),p.DotProduct(v.UpDirection));
        static bool Read(Pipe p,View v,out G.Segment s)
        {
            s=default(G.Segment);
            if(!((p.Location as LocationCurve)?.Curve is Line l)||!l.IsBound)return false;
            s=new G.Segment(p.Id.Value,Project(l.GetEndPoint(0),v),Project(l.GetEndPoint(1),v));
            return s.Valid;
        }
        internal static void Init()
        {
            try
            {
                if(File.Exists(Settings)&&new FileInfo(Settings).Length<64&&double.TryParse(File.ReadAllText(Settings),NumberStyles.Float,CultureInfo.InvariantCulture,out var m)&&G.Finite(m)&&m>=10&&m<=100000)_max=m;
            }catch{}
            RefreshIcons();
        }
        internal static void RefreshIcons()
        {
            if(Button==null)return;
            string icon=_enabled?"gappreview_on":"gappreview";
            Button.LargeImage=App.Icon(icon+"32.png");Button.Image=App.Icon(icon+"16.png");
            string tip=(_enabled?"Включено":"Выключено")+". Временное измерение межосевого расстояния в проекции активного плана при перетаскивании предварительно выделенной трубы. Радиус "+_max.ToString("0.#")+" мм. Нажмите для переключения.";
            App.RememberTip(Button.Name,tip);
            Button.ToolTip=App.TipsEnabled()?tip:"";
        }
        internal static void Toggle()
        {
            if(_enabled){Stop();return;}
            _enabled=true;_frame=null;_down=Mouse;_blocked=_down;
            _timer=new WF.Timer{Interval=40};_timer.Tick+=Tick;_timer.Start();
            RefreshIcons();
        }
        internal static void Stop()
        {
            _enabled=false;_frame=null;_drag=false;_down=false;_blocked=false;
            if(_timer!=null){_timer.Stop();_timer.Tick-=Tick;_timer.Dispose();_timer=null;}
            if(_overlay!=null){_overlay.Dispose();_overlay=null;}
            try{RefreshIcons();}catch{}
        }
        internal static void Invalidate()
        {
            if(!_enabled)return;
            _frame=null;_drag=false;_blocked=Mouse;
            try{Hide();}catch(Exception ex){Trace.WriteLine("VKiPT gap preview hide: "+ex.Message);}
        }
        internal static void ViewActivated(object sender,ViewActivatedEventArgs e){if(_enabled)Invalidate();}
        internal static void DocumentChanged(object sender,Autodesk.Revit.DB.Events.DocumentChangedEventArgs e){if(_enabled)Invalidate();}
        static void Hide(){if(_overlay!=null&&_overlay.Visible)_overlay.Hide();}
        internal static void OnIdle(object sender,IdlingEventArgs e)
        {
            if(!_enabled||!(sender is UIApplication ui)||Mouse)return;
            if(_drag||_down){_drag=false;_down=false;_blocked=false;Hide();}
            long now=Clock.ElapsedMilliseconds;
            if(now-_lastAccess>=5000){_lastAccess=now;if(!App.CanUse("PipeGapPreview")){Stop();return;}}
            if(now-_lastSample<500)return;
            _lastSample=now;_frame=null;
            try
            {
                var uidoc=ui.ActiveUIDocument;var doc=uidoc?.Document;
                if(doc==null||doc.IsFamilyDocument||doc.IsModifiable||!(doc.ActiveView is ViewPlan v)||v.IsTemplate)return;
                if(GetForegroundWindow()!=ui.MainWindowHandle)return;
                var ids=uidoc.Selection.GetElementIds();if(ids.Count!=1)return;
                if(!(doc.GetElement(ids.First()) is Pipe p)||p.Pinned||!Read(p,v,out var selected))return;
                var uv=uidoc.GetOpenUIViews().FirstOrDefault(x=>x.ViewId==v.Id);
                if(uv==null)return;
                var rect=uv.GetWindowRectangle();var corners=uv.GetZoomCorners();
                if(corners.Count!=2||rect.Right<=rect.Left||rect.Bottom<=rect.Top||!GetWindowRect(ui.MainWindowHandle,out var owner))return;
                var a=Project(corners[0],v);var b=Project(corners[1],v);
                double w=Math.Abs(a.X-b.X),h=Math.Abs(a.Y-b.Y);
                if(w<1e-6||h<1e-6)return;
                var screen=D.Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);
                if(screen.Width>10000||screen.Height>10000)return;
                double sx=screen.Width/w,sy=screen.Height/h;
                if(!G.Finite(sx)||!G.Finite(sy)||Math.Abs(sx/sy-1)>0.05)return;
                var others=new List<G.Segment>();int examined=0;
                using(var collector=new FilteredElementCollector(doc,v.Id).OfClass(typeof(Pipe)).WhereElementIsNotElementType())
                foreach(Pipe q in collector)
                {
                    if(++examined>3000||Clock.ElapsedMilliseconds-now>150)return;
                    if(q.Id!=p.Id&&Read(q,v,out var s)&&G.Parallel(selected,s))others.Add(s);
                }
                _frame=new Frame{Owner=ui.MainWindowHandle,OwnerRect=Rect(owner),Screen=screen,Left=Math.Min(a.X,b.X),Top=Math.Max(a.Y,b.Y),Sx=sx,Sy=sy,Selected=selected,Others=others,At=Clock.ElapsedMilliseconds};
            }
            catch(Exception ex){_frame=null;Trace.WriteLine("VKiPT gap preview snapshot: "+ex.Message);}
        }
        static void Tick(object sender,EventArgs e)
        {
            try
            {
                bool down=Mouse;
                if(!down){_down=false;_drag=false;_blocked=false;Hide();return;}
                if(_blocked){_down=true;Hide();return;}
                var f=_frame;
                if(f==null||GetForegroundWindow()!=f.Owner||!GetWindowRect(f.Owner,out var owner)||Rect(owner)!=f.OwnerRect||
                   !GetCursorPos(out var raw)||Key(27)||Key(16)||Key(17)||Key(18))
                {_blocked=true;_down=true;_drag=false;Hide();return;}
                var cursor=new G.Point(raw.X,raw.Y);
                if(!In(f.Screen,cursor)){_blocked=true;_down=true;Hide();return;}
                if(!_down)
                {
                    _down=true;_press=cursor;
                    // Do not infer a drag from an old snapshot or a grip click.
                    if(Clock.ElapsedMilliseconds-f.At>1500||
                       G.DistanceToSegment(f.Model(cursor),f.Selected,out double part)*Math.Min(f.Sx,f.Sy)>9||
                       Math.Min(part,1-part)*(f.Selected.B-f.Selected.A).Length*Math.Min(f.Sx,f.Sy)<14)
                    {_blocked=true;Hide();return;}
                }
                if(!_drag&&(cursor-_press).Length<4)return;
                _drag=true;
                var delta=f.Model(cursor)-f.Model(_press);
                var moved=f.Selected.Shift(delta);
                if(!G.Nearest(moved,f.Others,f.Model(cursor),_max/Foot,out var m)){Hide();return;}
                var a=f.Pixel(m.A);var b=f.Pixel(m.B);
                if(!In(new D.Rectangle(0,0,f.Screen.Width,f.Screen.Height),new G.Point(a.X,a.Y))||
                   !In(new D.Rectangle(0,0,f.Screen.Width,f.Screen.Height),new G.Point(b.X,b.Y))){Hide();return;}
                if(_overlay==null)_overlay=new Overlay();
                _overlay.Display(f.Screen,a,b,"≈ "+(m.Distance*Foot).ToString("0.#")+" мм",f.Owner);
            }
            catch(Exception ex){Trace.WriteLine("VKiPT gap preview: "+ex.Message);Invalidate();}
        }
        internal static void Configure(IntPtr owner)
        {
            Invalidate();
            using(var form=new WF.Form{Text=Title,Font=new D.Font("Segoe UI",9),AutoScaleDimensions=new D.SizeF(96,96),AutoScaleMode=WF.AutoScaleMode.Dpi,
              ClientSize=new D.Size(390,162),StartPosition=WF.FormStartPosition.CenterParent,FormBorderStyle=WF.FormBorderStyle.FixedDialog,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false})
            {
                var layout=new WF.TableLayoutPanel{Dock=WF.DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new WF.Padding(12)};
                layout.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));layout.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));layout.RowStyles.Add(new WF.RowStyle(WF.SizeType.Percent,100));layout.RowStyles.Add(new WF.RowStyle(WF.SizeType.AutoSize));
                layout.Controls.Add(new WF.Label{Text="Максимальное межосевое расстояние поиска, мм",AutoSize=true},0,0);
                var value=new WF.NumericUpDown{Minimum=10,Maximum=100000,Value=(decimal)_max,DecimalPlaces=1,Increment=100,Dock=WF.DockStyle.Top};layout.Controls.Add(value,0,1);
                layout.Controls.Add(new WF.Label{Text="Измеряется расстояние между осями в проекции активного плана, не чистый просвет между наружными поверхностями. Значение обновляется по положению курсора при перетаскивании.",Dock=WF.DockStyle.Fill},0,2);
                var row=new WF.FlowLayoutPanel{AutoSize=true,FlowDirection=WF.FlowDirection.RightToLeft,Dock=WF.DockStyle.Fill};
                var ok=new WF.Button{Text="Сохранить",AutoSize=true,DialogResult=WF.DialogResult.OK};var cancel=new WF.Button{Text="Отмена",AutoSize=true,DialogResult=WF.DialogResult.Cancel};
                row.Controls.Add(cancel);row.Controls.Add(ok);layout.Controls.Add(row,0,3);form.Controls.Add(layout);form.AcceptButton=ok;form.CancelButton=cancel;
                if(form.ShowDialog(new Owner(owner))!=WF.DialogResult.OK)return;
                _max=(double)value.Value;
                Directory.CreateDirectory(Path.GetDirectoryName(Settings));File.WriteAllText(Settings,_max.ToString(CultureInfo.InvariantCulture));
                RefreshIcons();
            }
        }
        sealed class Owner:WF.IWin32Window{public IntPtr Handle{get;}internal Owner(IntPtr h){Handle=h;}}
        sealed class Overlay:WF.Form
        {
            D.PointF _a,_b;string _label;
            static readonly D.Color Transparent=D.Color.Magenta;
            internal Overlay()
            {
                FormBorderStyle=WF.FormBorderStyle.None;ShowInTaskbar=false;StartPosition=WF.FormStartPosition.Manual;
                BackColor=Transparent;TransparencyKey=Transparent;DoubleBuffered=true;
            }
            protected override bool ShowWithoutActivation=>true;
            protected override WF.CreateParams CreateParams
            {
                get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x20|0x80;return p;}
            }
            protected override void WndProc(ref WF.Message m)
            {
                if(m.Msg==0x84){m.Result=new IntPtr(-1);return;} // HTTRANSPARENT
                if(m.Msg==0x21){m.Result=new IntPtr(3);return;} // MA_NOACTIVATE
                base.WndProc(ref m);
            }
            internal void Display(D.Rectangle bounds,D.PointF a,D.PointF b,string label,IntPtr owner)
            {
                _a=a;_b=b;_label=label;
                if(Bounds!=bounds)Bounds=bounds;
                if(!Visible)Show(new Owner(owner));
                Invalidate();
            }
            protected override void OnPaint(WF.PaintEventArgs e)
            {
                base.OnPaint(e);if(string.IsNullOrEmpty(_label))return;
                var g=e.Graphics;g.SmoothingMode=D.Drawing2D.SmoothingMode.AntiAlias;
                using(var pen=new D.Pen(D.Color.FromArgb(85,145,174),2))
                using(var edge=new D.Pen(D.Color.FromArgb(240,245,248),4))
                using(var text=new D.SolidBrush(D.Color.White))
                using(var bg=new D.SolidBrush(D.Color.FromArgb(52,65,75)))
                using(var font=new D.Font("Segoe UI",10,D.FontStyle.Regular))
                {
                    g.DrawLine(edge,_a,_b);g.DrawLine(pen,_a,_b);
                    foreach(var p in new[]{_a,_b})g.FillEllipse(bg,p.X-3,p.Y-3,6,6);
                    var size=g.MeasureString(_label,font);
                    float x=Math.Max(0,Math.Min(ClientSize.Width-size.Width-10,(_a.X+_b.X-size.Width)/2));
                    float y=Math.Max(0,Math.Min(ClientSize.Height-size.Height-8,(_a.Y+_b.Y)/2-size.Height-10));
                    g.FillRectangle(bg,x,y,size.Width+10,size.Height+6);g.DrawString(_label,font,text,x+5,y+3);
                }
            }
        }
    }
    [Transaction(TransactionMode.ReadOnly)]
    public sealed class PipeGapPreviewCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            if(!App.CanUse("PipeGapPreview"))return Result.Cancelled;
            if(data.Application.ActiveUIDocument==null)return Result.Cancelled;
            PipeGapPreview.Toggle();return Result.Succeeded;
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
