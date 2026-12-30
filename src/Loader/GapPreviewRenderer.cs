using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
using P=VKiPT.Utilities.Shared.PipeGapProjection;
using D=System.Drawing;

namespace VKiPT.Utilities.Loader
{
    // All values are detached from Revit before being published.
    internal sealed class GapPreviewFrame
    {
        internal readonly IntPtr Owner;
        internal readonly D.Rectangle OwnerRect,Screen;
        internal readonly uint Dpi;
        internal readonly int Document;
        internal readonly long View;
        internal readonly double Left,Top,Sx,Sy,Maximum;
        internal readonly P.Profile Selected;
        internal readonly P.Profile[] Others;
        internal readonly bool AxisOnly;
        internal GapPreviewFrame(IntPtr owner,D.Rectangle ownerRect,D.Rectangle screen,uint dpi,int document,long view,
            double left,double top,double sx,double sy,P.Profile selected,P.Profile[] others,double maximum,bool axisOnly)
        {
            Owner=owner;OwnerRect=ownerRect;Screen=screen;Dpi=dpi;Document=document;View=view;
            Left=left;Top=top;Sx=sx;Sy=sy;Selected=selected;Others=others;Maximum=maximum;AxisOnly=axisOnly;
        }
        internal G.Point Model(G.Point p)=>new G.Point(Left+(p.X-Screen.Left)/Sx,Top-(p.Y-Screen.Top)/Sy);
        internal Point Fraction(G.Point p)=>new Point((p.X-Left)*Sx/Screen.Width,(Top-p.Y)*Sy/Screen.Height);
    }

    internal static class GapPreviewNative
    {
        internal const int Transparent=0x20,ToolWindow=0x80,NoActivate=0x08000000,Layered=0x80000;
        internal const int Styles=Transparent|ToolWindow|NoActivate|Layered;
        [StructLayout(LayoutKind.Sequential)] internal struct NativePoint{internal int X,Y;}
        [StructLayout(LayoutKind.Sequential)] internal struct NativeRect{internal int L,T,R,B;}
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out NativePoint p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out NativeRect r);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NativePoint p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        internal static void MatchDpiContext(IntPtr owner){var context=GetWindowDpiAwarenessContext(owner);if(context!=IntPtr.Zero)SetThreadDpiAwarenessContext(context);}
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr h,uint command);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] internal static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32.dll")] internal static extern bool ShowWindowAsync(IntPtr h,int command);
        internal static bool Key(int k)=>(GetAsyncKeyState(k)&0x8000)!=0;
        internal static bool Mouse=>Key(1);
        internal static bool CancelInput=>Key(27)||Key(16)||Key(17)||Key(18)||Key(2)||Key(4);
        internal static bool Rectangle(IntPtr h,out D.Rectangle value)
        {value=default(D.Rectangle);if(!GetWindowRect(h,out var r))return false;value=D.Rectangle.FromLTRB(r.L,r.T,r.R,r.B);return true;}
        internal static bool In(D.Rectangle r,G.Point p)=>p.X>=r.Left&&p.X<r.Right&&p.Y>=r.Top&&p.Y<r.Bottom;
        static bool Available(IntPtr h)=>h!=IntPtr.Zero&&IsWindow(h)&&IsWindowVisible(h)&&IsWindowEnabled(h)&&!IsIconic(h);
        internal static bool TryViewport(IntPtr main,D.Rectangle screen,out IntPtr target,out D.Rectangle ownerRect,out uint dpi)
        {
            target=IntPtr.Zero;ownerRect=default(D.Rectangle);dpi=0;
            if(screen.Width<80||screen.Height<50||screen.Width>16000||screen.Height>16000||!Available(main))return false;
            var foreground=GetForegroundWindow();
            // The viewport must be inside the actual main Revit window.
            // Detached views need the dedicated document-root proof used by 3D;
            // do not accept a same-process dialog that happens to overlap it.
            if(foreground!=main||!Rectangle(main,out ownerRect)||!ownerRect.Contains(screen))return false;
            target=main;dpi=GetDpiForWindow(main);return dpi>0;
        }
        internal static bool Safe(GapPreviewFrame f)=>f!=null&&Available(f.Owner)&&GetForegroundWindow()==f.Owner&&
            Rectangle(f.Owner,out var owner)&&owner==f.OwnerRect&&GetDpiForWindow(f.Owner)==f.Dpi;
        internal static bool CursorOverOwner(IntPtr owner,NativePoint p)
        {
            var hit=WindowFromPoint(p);
            return hit!=IntPtr.Zero&&GetAncestor(hit,2)==owner;
        }
        internal static bool OwnOverlay(IntPtr h,IntPtr owner)
        {
            if(h==IntPtr.Zero||!IsWindow(h)||GetWindow(h,4)!=owner)return false;
            GetWindowThreadProcessId(h,out uint pid);GetWindowThreadProcessId(owner,out uint opid);
            return pid!=0&&pid==opid&&(GetWindowLong(h,-20)&Styles)==Styles;
        }
    }

    // One background STA only while enabled. The native drag can block Revit's
    // own Dispatcher; our detached WPF drawing remains responsive. No calls
    // back to the host dispatcher and no synchronous thread joins on shutdown.
    internal sealed class GapPreviewRenderer
    {
        readonly Func<GapPreviewFrame> current;
        volatile bool stop;
        volatile string lastError="";
        internal string LastError=>lastError;
        long retryAfter;
        readonly Stopwatch clock=Stopwatch.StartNew();
        GapPreviewLayer layer;
        GapPreviewFrame active;
        bool down,drag,blocked;
        G.Point press;
        internal GapPreviewRenderer(Func<GapPreviewFrame> current){this.current=current;}
        internal void Start()
        {
            var thread=new Thread(Run){IsBackground=true,Name="WFAS live gap preview"};
            thread.SetApartmentState(ApartmentState.STA);thread.Start();
        }
        internal void Stop()=>stop=true;
        void Run()
        {
            var dispatcher=Dispatcher.CurrentDispatcher;
            var timer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(40)};
            try
            {
                down=GapPreviewNative.Mouse;blocked=down;
                timer.Tick+=(s,e)=>
                {
                    if(stop){timer.Stop();Hide(true);dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);return;}
                    try{Tick();}
                    catch(Exception ex){lastError="Экранный слой: "+ex.Message;retryAfter=clock.ElapsedMilliseconds+1500;Trace.WriteLine("VKiPT gap overlay: "+ex.Message);blocked=true;Hide(true);}
                };
                timer.Start();Dispatcher.Run();
            }
            catch(Exception ex){Trace.WriteLine("VKiPT gap renderer: "+ex.Message);}
            finally{timer.Stop();Hide(true);}
        }
        void Hide(bool dispose=false)
        {
            if(layer==null)return;
            try{if(dispose){var old=layer;layer=null;old.Dispose();}else layer.Hide();}
            catch(Exception ex){Trace.WriteLine("VKiPT gap overlay cleanup: "+ex.Message);}
        }
        void Cancel(){blocked=true;down=true;drag=false;active=null;Hide();}
        void Tick()
        {
            bool pressed=GapPreviewNative.Mouse;
            if(!pressed)
            {
                down=false;drag=false;blocked=false;active=null;Hide();
                var ready=current();
                if(ready!=null&&clock.ElapsedMilliseconds>=retryAfter)
                {
                    GapPreviewNative.MatchDpiContext(ready.Owner);
                    if(GapPreviewNative.Safe(ready))
                    {
                        if(layer==null||layer.Owner!=ready.Owner){Hide(true);layer=new GapPreviewLayer(ready.Owner);}
                        if(!layer.Prepare(ready)){lastError="Не подтверждено окно экранного слоя.";retryAfter=clock.ElapsedMilliseconds+1500;Hide(true);}
                        else lastError="";
                    }
                }
                else Hide(true);
                return;
            }
            if(blocked){down=true;Hide();return;}
            var f=current();
            if(f!=null)GapPreviewNative.MatchDpiContext(f.Owner);
            if(stop||!GapPreviewNative.Safe(f)||GapPreviewNative.CancelInput||!GapPreviewNative.GetCursorPos(out var raw))
            {Cancel();return;}
            var cursor=new G.Point(raw.X,raw.Y);
            if(!GapPreviewNative.In(f.Screen,cursor)){Cancel();return;}
            if(!down)
            {
                down=true;press=cursor;active=f;
                if(!GapPreviewNative.CursorOverOwner(f.Owner,raw)){Cancel();return;}
                var at=f.Model(cursor);
                double scale=Math.Min(f.Sx,f.Sy);
                double d=G.DistanceToSegment(at,f.Selected.Axis,out double part);
                // Body footprint, rather than a fixed 9px axis-only hit.
                if(d>f.Selected.HalfWidth+8/scale||
                    Math.Min(part,1-part)*(f.Selected.Axis.B-f.Selected.Axis.A).Length*scale<12)
                {Cancel();return;}
            }
            if(!ReferenceEquals(active,f)){Cancel();return;}
            if(!drag&&(cursor-press).Length<4)return;
            drag=true;
            var moved=f.Selected.Shift(f.Model(cursor)-f.Model(press));
            var values=P.Nearest(moved,f.Others,f.Model(cursor),f.Maximum,f.AxisOnly);
            if(values.Length==0){Hide();return;}
            if(layer==null||layer.Owner!=f.Owner){Cancel();return;}
            if(!GapPreviewNative.Safe(f)||stop||!layer.Display(f,values)){lastError="Не удалось показать экранный слой.";retryAfter=clock.ElapsedMilliseconds+1500;Cancel();Hide(true);}
        }
    }

    // Native WPF HwndSource with the same layered/no-activate/transparent
    // policy as Measure3D, without a modal window or permanent topmost flag.
    internal sealed class GapPreviewLayer:IDisposable
    {
        internal readonly IntPtr Owner;
        HwndSource source;
        GapDrawing drawing;
        D.Rectangle positioned;bool shown;
        internal FrameworkElement Visual=>drawing;
        internal IntPtr Handle=>source?.Handle??IntPtr.Zero;
        internal GapPreviewLayer(IntPtr owner){Owner=owner;}
        internal bool Prepare(GapPreviewFrame f)
        {
            if(source==null)
            {
                var p=new HwndSourceParameters("WFAS — зазоры"){
                    ParentWindow=Owner,WindowStyle=unchecked((int)0x80000000),
                    ExtendedWindowStyle=GapPreviewNative.Styles,UsesPerPixelOpacity=true,
                    PositionX=f.Screen.Left,PositionY=f.Screen.Top,Width=f.Screen.Width,Height=f.Screen.Height};
                source=new HwndSource(p);source.AddHook(HitTest);
                if(source.CompositionTarget!=null)source.CompositionTarget.BackgroundColor=Colors.Transparent;
                drawing=new GapDrawing();source.RootVisual=drawing;
            }
            if(!GapPreviewNative.OwnOverlay(Handle,Owner))return false;
            var r=f.Screen;
            if(positioned!=r)
            {
                if(!GapPreviewNative.SetWindowPos(Handle,IntPtr.Zero,r.Left,r.Top,r.Width,r.Height,0x0010u|0x0200u|0x0004u))return false;
                positioned=r;
            }
            return GapPreviewNative.Rectangle(Handle,out var actual)&&actual==r&&GapPreviewNative.OwnOverlay(Handle,Owner);
        }
        internal bool Display(GapPreviewFrame f,P.Gap[] values)
        {
            // The layer is created and positioned before the native mouse
            // operation. Showing uses the no-activate asynchronous Win32
            // path; subsequent frames change only the detached visual.
            if(source==null||positioned!=f.Screen||!GapPreviewNative.OwnOverlay(Handle,Owner))return false;
            drawing.SetScene(f,values);
            if(!shown){if(!GapPreviewNative.ShowWindowAsync(Handle,4))return false;shown=true;}
            return true;
        }
        static IntPtr HitTest(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if(msg==0x84){handled=true;return new IntPtr(-1);}
            if(msg==0x21){handled=true;return new IntPtr(3);}
            return IntPtr.Zero;
        }
        internal void Hide(){if(shown&&Handle!=IntPtr.Zero)GapPreviewNative.ShowWindowAsync(Handle,0);shown=false;}
        public void Dispose()
        {
            var old=source;source=null;drawing=null;
            if(old==null)return;
            old.RemoveHook(HitTest);old.Dispose();
        }
        sealed class GapDrawing:FrameworkElement
        {
            GapPreviewFrame frame;P.Gap[] gaps=Array.Empty<P.Gap>();
            static readonly Brush Dark=Brush(17,26,38),Light=Brush(250,252,255),Mint=Brush(54,231,168),Amber=Brush(255,190,85);
            static readonly Typeface Font=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
            static Brush Brush(byte r,byte g,byte b){var bsh=new SolidColorBrush(Color.FromRgb(r,g,b));bsh.Freeze();return bsh;}
            static Pen Pen(Brush b,double w){var p=new Pen(b,w);p.Freeze();return p;}
            internal GapDrawing(){ClipToBounds=true;IsHitTestVisible=false;Focusable=false;}
            internal void SetScene(GapPreviewFrame f,P.Gap[] g){frame=f;gaps=g;InvalidateVisual();}
            protected override void OnRender(DrawingContext dc)
            {
                base.OnRender(dc);
                if(frame==null||ActualWidth<40||ActualHeight<30)return;
                var occupied=new List<Rect>();
                foreach(var gap in gaps)
                {
                    var a=frame.Fraction(gap.A);var b=frame.Fraction(gap.B);
                    Point px(Point p)=>new Point(p.X*ActualWidth,p.Y*ActualHeight);
                    var aa=px(a);var bb=px(b);
                    bool inside(Point p)=>p.X>=0&&p.X<=ActualWidth&&p.Y>=0&&p.Y<=ActualHeight;
                    // Rendering is clipped to the UIView, but keep the label
                    // visible even when the nearest neighbour is off screen.
                    if(!inside(aa)&&!inside(bb))continue;
                    var tone=gap.Distance<1e-8?Amber:Mint;
                    dc.DrawLine(Pen(Dark,5),aa,bb);dc.DrawLine(Pen(tone,2.6),aa,bb);
                    foreach(var p in new[]{aa,bb})if(inside(p)){dc.DrawEllipse(Dark,null,p,5,5);dc.DrawEllipse(tone,null,p,3,3);}
                    string label="≈ "+(gap.Distance*304.8).ToString("0.#",CultureInfo.CurrentCulture)+" мм";
                    var text=new FormattedText(label,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,Font,16,Light,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                    double w=text.WidthIncludingTrailingWhitespace+20,h=text.Height+10;
                    if(w>ActualWidth||h>ActualHeight)continue;
                    var center=new Point((aa.X+bb.X)/2,(aa.Y+bb.Y)/2);
                    var anchor=new Point(Math.Max(0,Math.Min(ActualWidth-w,center.X-w/2)),Math.Max(0,Math.Min(ActualHeight-h,center.Y-h-8)));
                    var badge=new Rect(anchor,new Size(w,h));
                    if(occupied.Exists(r=>r.IntersectsWith(badge)))
                        badge=new Rect(anchor.X,Math.Max(0,Math.Min(ActualHeight-h,anchor.Y+h+8)),w,h);
                    if(occupied.Exists(r=>r.IntersectsWith(badge)))continue;
                    occupied.Add(badge);
                    dc.DrawRoundedRectangle(Dark,Pen(Light,1),badge,5,5);
                    dc.DrawRoundedRectangle(tone,null,new Rect(badge.X+4,badge.Y+4,3,h-8),1.5,1.5);
                    dc.DrawText(text,new Point(badge.X+12,badge.Y+5));
                }
            }
        }
    }
}
