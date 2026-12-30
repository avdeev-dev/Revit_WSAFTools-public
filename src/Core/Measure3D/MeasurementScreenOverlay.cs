using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using WpfWindow=System.Windows.Window;
using WpfPoint=System.Windows.Point;
using WpfRect=System.Windows.Rect;
using WpfColor=System.Windows.Media.Color;

namespace VKiPT.Utilities
{
    // Private screen-space annotation surface. Revit camera/UIView are only
    // sampled in the existing valid Revit API callback. The WPF render/timer
    // has detached values only; no model, appearance or external-server write.
    internal sealed class MeasurementScreenOverlay : IDisposable
    {
        readonly IntPtr owner; // exact Revit application main HWND
        readonly WpfWindow panel;
        readonly DispatcherTimer timer;
        OverlayWindow overlay;
        IntPtr viewportOwner;
        FrameworkElement floatingRoot;
        Document document;
        long viewId;
        MeasurementDetachedLine[] lines=Array.Empty<MeasurementDetachedLine>();
        bool disposed,suspended;
        internal string LastWarning{get;private set;}="";
        internal MeasurementScreenOverlay(UIApplication app,WpfWindow panel)
        {
            owner=app.MainWindowHandle;this.panel=panel;
            timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(125)};
            timer.Tick+=GuardTick;timer.Start();
        }
        static MeasurePoint3 Point(XYZ v)=>new MeasurePoint3(v.X,v.Y,v.Z);
        static bool SameDocument(Document a,Document b)=>ReferenceEquals(a,b)||(a!=null&&b!=null&&a.Equals(b));
        IntPtr PanelHandle()=>panel==null||!panel.IsVisible?IntPtr.Zero:new WindowInteropHelper(panel).Handle;

        internal void Show(UIApplication ui,View3D view,IEnumerable<MeasurementGraphicLine> values)
        {
            if(disposed)throw new ObjectDisposedException(nameof(MeasurementScreenOverlay));
            Clear();
            if(view==null||!view.IsValidObject||view.IsTemplate||ui?.ActiveUIDocument==null||
                !SameDocument(view.Document,ui.ActiveUIDocument.Document)||ui.ActiveUIDocument.ActiveView.Id!=view.Id)
                throw new InvalidOperationException("Измерение можно показать только в исходном 3D-виде.");
            var list=new List<MeasurementDetachedLine>();
            foreach(var line in values??Enumerable.Empty<MeasurementGraphicLine>())
            {
                if(list.Count>=MeasurementGraphicPrimitives.MaximumLines||line==null||line.A==null||line.B==null)
                    throw new InvalidOperationException("Некорректная геометрия измерения.");
                var copy=new MeasurementDetachedLine(Point(line.A),Point(line.B),line.Color,line.Label??"");
                if(!MeasurementGraphicPrimitives.Valid(copy)||!MeasurementGraphicPrimitives.Supported(copy.Label))
                    throw new InvalidOperationException("Некорректная геометрия или подпись измерения.");
                list.Add(copy);
            }
            if(list.Count==0)return;
            document=view.Document;viewId=view.Id.Value;lines=list.ToArray();Update(ui,view);
        }

        internal void Update(UIApplication ui,View3D view)
        {
            if(disposed||lines.Length==0)return;
            // Update is only called by session after native pick returns or
            // from Idling when not busy. A dispatcher tick never re-shows.
            suspended=false;
            try
            {
                if(view==null||!view.IsValidObject||view.IsTemplate||!SameDocument(view.Document,document)||
                    view.Id.Value!=viewId||ui?.ActiveUIDocument==null||!SameDocument(ui.ActiveUIDocument.Document,document)||
                    ui.ActiveUIDocument.ActiveView.Id.Value!=viewId){Clear();return;}
                if(!Native.Available(owner)){Hide();return;}
                var open=ui.ActiveUIDocument.GetOpenUIViews();
                try
                {
                    var current=open.Where(v=>v.ViewId.Value==viewId).ToArray();
                    if(current.Length!=1){Unavailable("Активное окно 3D-вида не определено.");return;}
                    using(var rect=current[0].GetWindowRectangle())
                    {
                        if(rect==null){Unavailable("Границы окна 3D-вида недоступны: результат в панели.");return;}
                        var r=new Native.RECT(rect.Left,rect.Top,rect.Right,rect.Bottom);
                        // A detached Revit document is a distinct HWND (possibly
                        // outside the main window or even on another monitor).
                        // Use the same verified document-root/UIView matcher as
                        // the multiribbon; never accept an arbitrary window just
                        // because it contains the viewport rectangle.
                        IntPtr panelHandle=PanelHandle();
                        IntPtr target=Native.ResolveOwner(owner,panelHandle,viewportOwner,r,out var root);
                        if(target==IntPtr.Zero)
                        {Unavailable("Окно активного 3D-вида не подтверждено: результат в панели.");return;}
                        if(target!=viewportOwner||!ReferenceEquals(floatingRoot,root)){DropOverlay();viewportOwner=target;floatingRoot=root;}
                        if(!Native.Safe(owner,viewportOwner,panelHandle,floatingRoot)){Hide();return;}
                        MeasurementScreenProjection projection=null;
                        if(!view.IsPerspective)
                        {
                            var corners=current[0].GetZoomCorners();
                            if(corners!=null&&corners.Count==2&&corners[0]!=null&&corners[1]!=null)
                                MeasurementScreenProjection.TryCreate(Point(corners[0]),Point(corners[1]),Point(view.RightDirection),
                                    Point(view.UpDirection),r.Width,r.Height,out projection);
                        }
                        // A perspective zoom plane is not an orthographic
                        // basis. Retain a visible pinned numeric card, not a
                        // guessed segment that could imply wrong geometry.
                        LastWarning=projection!=null?"":view.IsPerspective?
                            "Перспектива: число закреплено на экране без неточной проекции линии.":
                            "Проекция 3D-вида недоступна: число закреплено на экране.";
                        if(overlay==null||overlay.IsClosed){DropOverlay();overlay=new OverlayWindow(viewportOwner);}
                        overlay.SetScene(lines,projection);
                        if(!overlay.Place(r,panelHandle))Unavailable("Не удалось расположить измерение над 3D-видом.");
                    }
                }
                finally{foreach(var v in open)v.Dispose();}
            }
            catch(Exception ex)
            {
                Unavailable("Экранная графика недоступна: "+ex.Message);
                CrashLog.Write(ex,"измерения 3D: экранная графика");
            }
        }
        void Hide(){if(overlay?.IsVisible==true)overlay.Hide();}
        // Never reparent a living HWND. WPF owner is set only at construction.
        // An owner closed by Revit can have auto-closed the owned WPF window.
        void DropOverlay()
        {
            var old=overlay;overlay=null;
            if(old!=null&&!old.IsClosed){if(old.IsVisible)old.Hide();old.Close();}
        }
        void Unavailable(string reason){Hide();LastWarning=reason;}
        // Timer checks HWND state ONLY. During modal selection/view change,
        // never call Revit or re-show from a WPF dispatch (native pick pumps).
        void GuardTick(object sender,EventArgs args)
        {
            if(disposed||overlay?.IsVisible!=true)return;
            try{if(suspended||!Native.Safe(owner,viewportOwner,PanelHandle(),floatingRoot)||!overlay.MatchesOwnerPosition())Hide();}
            catch{Hide();}
        }
        internal void Suspend(){suspended=true;Hide();}
        internal void Clear()
        {
            Suspend();lines=Array.Empty<MeasurementDetachedLine>();document=null;viewId=0;LastWarning="";
            DropOverlay();viewportOwner=IntPtr.Zero;floatingRoot=null;
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;timer.Stop();timer.Tick-=GuardTick;
            try{Clear();}finally{DropOverlay();}
        }

        sealed class OverlayWindow:WpfWindow
        {
            readonly IntPtr owner;
            readonly ScreenDrawing drawing=new ScreenDrawing();
            IntPtr hwnd;HwndSource source;bool configured;
            Native.RECT last,ownerAtPlacement;uint ownerDpiAtPlacement;
            internal bool IsClosed{get;private set;}
            internal OverlayWindow(IntPtr owner)
            {
                this.owner=owner;Title="Измерения 3D — графика";
                WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
                ShowActivated=false;ShowInTaskbar=false;Topmost=false;IsHitTestVisible=false;Focusable=false;
                WindowStartupLocation=WindowStartupLocation.Manual;Width=1;Height=1;Opacity=0;
                Content=drawing;new WindowInteropHelper(this).Owner=owner;
                SourceInitialized+=(s,e)=>Configure();
                Closed+=(s,e)=>{if(source!=null)source.RemoveHook(HitTest);source=null;configured=false;IsClosed=true;};
            }
            void Configure()
            {
                hwnd=new WindowInteropHelper(this).Handle;
                if(!Native.OwnWindow(hwnd,owner)||Native.GetWindow(hwnd,4)!=owner)return;
                source=HwndSource.FromHwnd(hwnd);if(source==null)return;
                source.AddHook(HitTest);
                const int bits=Native.WS_EX_NOACTIVATE|Native.WS_EX_TRANSPARENT|Native.WS_EX_TOOLWINDOW;
                Native.SetWindowLong(hwnd,-20,Native.GetWindowLong(hwnd,-20)|bits);
                configured=ClickThrough();
            }
            bool ClickThrough()
            {
                const int bits=Native.WS_EX_NOACTIVATE|Native.WS_EX_TRANSPARENT|Native.WS_EX_TOOLWINDOW|Native.WS_EX_LAYERED;
                return hwnd!=IntPtr.Zero&&(Native.GetWindowLong(hwnd,-20)&bits)==bits;
            }
            static IntPtr HitTest(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled)
            {
                if(msg==0x84){handled=true;return new IntPtr(-1);} // HTTRANSPARENT
                if(msg==0x21){handled=true;return new IntPtr(3);}  // MA_NOACTIVATE
                return IntPtr.Zero;
            }
            internal void SetScene(MeasurementDetachedLine[] lines,MeasurementScreenProjection p)=>drawing.SetScene(lines,p);
            internal bool Place(Native.RECT r,IntPtr panel)
            {
                new WindowInteropHelper(this).EnsureHandle();
                if(IsClosed||!configured||!ClickThrough()||!Native.OwnWindow(hwnd,owner)||Native.GetWindow(hwnd,4)!=owner)return false;
                if(!IsVisible||!last.Same(r)||!MatchesOwnerPosition())
                {
                    Opacity=0;
                    if(!Position(r,panel))return false;
                    if(!IsVisible)Show();
                    UpdateLayout();
                    if(!Position(r,panel)||!ClickThrough())return false;
                    if(!Native.GetWindowRect(hwnd,out var actual)||!actual.Near(r))return false;
                    if(!Native.GetWindowRect(owner,out ownerAtPlacement))return false;
                    ownerDpiAtPlacement=Native.GetDpiForWindow(owner);
                    last=r;Opacity=1;
                }
                else if(panel!=IntPtr.Zero&&Native.GetForegroundWindow()==panel)
                {
                    // Same process, known panel; keep overlay behind it.
                    if(!Position(r,panel))return false;
                }
                return IsVisible;
            }
            internal bool MatchesOwnerPosition()=>!IsClosed&&Native.GetWindow(hwnd,4)==owner&&Native.GetWindowRect(owner,out var area)&&area.Same(ownerAtPlacement)&&
                Native.GetWindowRect(hwnd,out var actual)&&actual.Near(last)&&Native.GetDpiForWindow(owner)==ownerDpiAtPlacement&&ClickThrough();
            bool Position(Native.RECT r,IntPtr panel)
            {
                if(!Native.OwnWindow(hwnd,owner)||Native.GetWindow(hwnd,4)!=owner)return false;
                bool behind=panel!=IntPtr.Zero&&panel!=hwnd&&Native.OwnWindow(panel,owner)&&Native.IsWindowVisible(panel)&&Native.GetForegroundWindow()==panel;
                return Native.SetWindowPos(hwnd,behind?panel:IntPtr.Zero,r.L,r.T,r.Width,r.Height,
                    0x0010u|0x0200u|(behind?0u:0x0004u)); // NOACTIVATE|NOOWNERZORDER
            }
        }

        sealed class ScreenDrawing:FrameworkElement
        {
            MeasurementDetachedLine[] lines=Array.Empty<MeasurementDetachedLine>();
            MeasurementScreenProjection projection;
            static readonly Brush Dark=Brush(17,26,38),Light=Brush(250,252,255),Blue=Brush(103,181,255),
                Mint=Brush(54,231,168),Amber=Brush(255,190,85),Muted=Brush(143,164,188);
            static readonly Typeface Font=new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
            static Brush Brush(byte r,byte g,byte b){var c=new SolidColorBrush(WpfColor.FromRgb(r,g,b));c.Freeze();return c;}
            static Pen Pen(Brush brush,double thickness){var p=new Pen(brush,thickness);p.Freeze();return p;}
            internal ScreenDrawing(){IsHitTestVisible=false;Focusable=false;ClipToBounds=true;}
            internal void SetScene(MeasurementDetachedLine[] values,MeasurementScreenProjection p)
            {
                if(ReferenceEquals(lines,values)&&(projection==null?p==null:projection.SameAs(p)))return;
                lines=values;projection=p;InvalidateVisual();
            }
            protected override void OnRender(DrawingContext dc)
            {
                base.OnRender(dc);
                double w=ActualWidth,h=ActualHeight;
                if(w<80||h<50)return;
                bool pushed=false;
                try
                {
                    dc.PushClip(new RectangleGeometry(new WpfRect(0,0,w,h)));pushed=true;
                    var occupied=new List<MeasureScreenRect>();
                    WpfPoint Pixel(MeasureScreenPoint p)=>new WpfPoint(p.X*w,p.Y*h);
                    foreach(var line in lines)
                    {
                        bool witness=line.Color==1&&string.IsNullOrEmpty(line.Label);
                        var tone=witness?Muted:line.Color==1?Blue:line.Color==2?Mint:Amber;
                        MeasureScreenPoint a=default,b=default;
                        bool projected=projection!=null&&projection.TryProject(line.A,out a)&&projection.TryProject(line.B,out b);
                        double x=0,y=0;bool vertical=false,pinned=true;
                        if(projected&&MeasurementScreenProjection.Clip(a,b,out var ca,out var cb))
                        {
                            var pa=Pixel(ca);var pb=Pixel(cb);
                            dc.DrawLine(Pen(Dark,witness?3:5),pa,pb);dc.DrawLine(Pen(tone,witness?1.4:2.6),pa,pb);
                            if(MeasurementScreenProjection.InViewport(a))Marker(dc,Pixel(a),tone,witness);
                            if((pa-pb).Length>1&&MeasurementScreenProjection.InViewport(b))Marker(dc,Pixel(b),tone,witness);
                            x=(pa.X+pb.X)/2;y=(pa.Y+pb.Y)/2;vertical=Math.Abs(pa.Y-pb.Y)>Math.Abs(pa.X-pb.X);pinned=false;
                        }
                        if(string.IsNullOrWhiteSpace(line.Label))continue;
                        // For perspective/off-screen segments, the card says
                        // explicitly that it is fixed rather than projected.
                        string label=pinned?"Замер: "+line.Label:line.Label;
                        var format=new System.Windows.Media.FormattedText(label,CultureInfo.GetCultureInfo("ru-RU"),FlowDirection.LeftToRight,Font,
                            18,Light,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                        double bw=Math.Ceiling(format.WidthIncludingTrailingWhitespace+20),bh=Math.Ceiling(format.Height+12);
                        if(!MeasurementScreenProjection.TryLabel(bw,bh,w,h,x,y,vertical,pinned,occupied,out var box))continue;
                        occupied.Add(box);
                        var badge=new WpfRect(box.X,box.Y,box.W,box.H);
                        dc.DrawRoundedRectangle(Dark,Pen(Light,1),badge,5,5);
                        dc.DrawRoundedRectangle(tone,null,new WpfRect(box.X+4,box.Y+5,3,box.H-10),1.5,1.5);
                        dc.DrawText(format,new WpfPoint(box.X+12,box.Y+6));
                    }
                }
                catch(Exception ex){CrashLog.Write(ex,"измерения 3D: экранные подписи");}
                finally{if(pushed)dc.Pop();}
            }
            static void Marker(DrawingContext dc,WpfPoint p,Brush tone,bool witness)
            {
                dc.DrawEllipse(Dark,null,p,witness?3.5:5,witness?3.5:5);
                dc.DrawEllipse(tone,null,p,witness?2:3.5,witness?2:3.5);
            }
        }

        static class Native
        {
            internal const int WS_EX_NOACTIVATE=0x08000000,WS_EX_TRANSPARENT=0x20,WS_EX_TOOLWINDOW=0x80,WS_EX_LAYERED=0x80000;
            [StructLayout(LayoutKind.Sequential)] internal struct RECT
            {
                internal int L,T,R,B;
                internal RECT(int l,int t,int r,int b){L=l;T=t;R=r;B=b;}
                internal int Width=>R-L;
                internal int Height=>B-T;
                internal bool Same(RECT o)=>L==o.L&&T==o.T&&R==o.R&&B==o.B;
                internal bool Near(RECT o)=>Math.Abs(L-o.L)<=2&&Math.Abs(T-o.T)<=2&&Math.Abs(R-o.R)<=2&&Math.Abs(B-o.B)<=2;
            }
            [StructLayout(LayoutKind.Sequential)] struct GUI
            {internal uint Size,Flags;internal IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;internal RECT CaretRect;}
            [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
            [DllImport("user32.dll")]internal static extern bool IsWindow(IntPtr h);
            [DllImport("user32.dll")]internal static extern bool IsWindowVisible(IntPtr h);
            [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
            [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
            [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
            [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref GUI info);
            [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
            [DllImport("user32.dll")]internal static extern bool GetWindowRect(IntPtr h,out RECT r);
            [DllImport("user32.dll")]internal static extern IntPtr GetWindow(IntPtr h,uint command);
            [DllImport("user32.dll")]internal static extern uint GetDpiForWindow(IntPtr h);
            [DllImport("user32.dll",EntryPoint="GetWindowLongW")]internal static extern int GetWindowLong(IntPtr h,int index);
            [DllImport("user32.dll",EntryPoint="SetWindowLongW")]internal static extern int SetWindowLong(IntPtr h,int index,int value);
            [DllImport("user32.dll")]internal static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);

            internal static bool OwnWindow(IntPtr h,IntPtr owner)
            {
                if(h==IntPtr.Zero||owner==IntPtr.Zero||h==owner||!IsWindow(h)||!IsWindow(owner))return false;
                uint thread=GetWindowThreadProcessId(h,out uint pid),parentThread=GetWindowThreadProcessId(owner,out uint parent);
                return pid!=0&&thread!=0&&thread==parentThread&&pid==parent;
            }
            internal static bool InOwner(IntPtr owner,int l,int t,int r,int b)
                =>GetWindowRect(owner,out var area)&&r>l&&b>t&&(long)r-l>=80&&(long)b-t>=50&&(long)r-l<=32768&&(long)b-t<=32768&&
                    l>=area.L-2&&t>=area.T-2&&r<=area.R+2&&b<=area.B+2;
            internal static bool Available(IntPtr h)=>h!=IntPtr.Zero&&IsWindow(h)&&IsWindowVisible(h)&&IsWindowEnabled(h)&&!IsIconic(h);
            static bool SameRoot(IntPtr h,FrameworkElement root)=>root!=null&&root.IsLoaded&&root.IsVisible&&root.Dispatcher.CheckAccess()&&
                ReferenceEquals(HwndSource.FromHwnd(h)?.RootVisual,root);
            internal static IntPtr ResolveOwner(IntPtr owner,IntPtr panel,IntPtr previous,RECT r,out FrameworkElement root)
            {
                root=null;
                if(!Available(owner))return IntPtr.Zero;
                var foreground=GetForegroundWindow();
                // Main viewport remains cheap and requires exact main HWND.
                if(foreground==owner&&InOwner(owner,r.L,r.T,r.R,r.B)&&
                    (previous==owner||previous==IntPtr.Zero||!Available(previous)))return owner;
                if(foreground!=owner&&!OwnWindow(foreground,owner))return IntPtr.Zero;
                var view=new StripScreenRect(r.L,r.T,r.R,r.B);
                var docs=AdaptiveNativeGuard.FindFloatingDocuments(owner,new[]{view});
                return SelectOwner(owner,panel,previous,r,foreground,docs,out root);
            }
            // Read-only choice from proven document roots. Foreground can only
            // be the exact viewport HWND or this session's own panel; an
            // unrelated same-process popup never qualifies. If the panel is
            // focused, use an already proven owner; the sole floating match
            // outside the main is unambiguous. Overlapping matches without
            // foreground/prior identity fail closed.
            internal static IntPtr SelectOwner(IntPtr owner,IntPtr panel,IntPtr previous,RECT r,IntPtr foreground,
                AdaptiveNativeGuard.FloatingDocument[] docs,out FrameworkElement root)
            {
                root=null;if(!Available(owner))return IntPtr.Zero;
                bool main=InOwner(owner,r.L,r.T,r.R,r.B);
                if(foreground!=owner&&!OwnWindow(foreground,owner))return IntPtr.Zero;
                var matches=(docs??Array.Empty<AdaptiveNativeGuard.FloatingDocument>()).Where(d=>d!=null&&
                    d.Handle!=panel&&d.Handle!=owner&&OwnWindow(d.Handle,owner)&&Available(d.Handle)&&
                    SameRoot(d.Handle,d.Root)&&InOwner(d.Handle,r.L,r.T,r.R,r.B)&&
                    d.Bounds.Left==r.L&&d.Bounds.Top==r.T&&d.Bounds.Right==r.R&&d.Bounds.Bottom==r.B).ToArray();
                if(foreground==owner)
                    return main&&!matches.Any(d=>d.Handle==previous)?owner:IntPtr.Zero;
                var selected=matches.Where(d=>d.Handle==foreground).ToArray();
                if(selected.Length==1){root=selected[0].Root;return selected[0].Handle;}
                if(foreground!=panel||!Available(panel))return IntPtr.Zero;
                if(previous==owner&&main&&matches.Length==0)return owner;
                selected=matches.Where(d=>d.Handle==previous).ToArray();
                if(selected.Length==1){root=selected[0].Root;return selected[0].Handle;}
                if(matches.Length==1&&!main){root=matches[0].Root;return matches[0].Handle;}
                if(matches.Length==0&&main&&previous!=IntPtr.Zero&&!Available(previous))return owner;
                return IntPtr.Zero;
            }
            internal static bool Safe(IntPtr owner,IntPtr target,IntPtr panel,FrameworkElement root)
            {
                if(!Available(owner)||!Available(target)||
                    (target!=owner&&(!OwnWindow(target,owner)||!SameRoot(target,root))))return false;
                IntPtr foreground=GetForegroundWindow();
                if(foreground!=target&&(foreground!=panel||!OwnWindow(panel,owner)||!Available(panel)))return false;
                uint thread=GetWindowThreadProcessId(owner,out uint pid);
                if(pid==0||thread==0)return false;
                var gui=new GUI{Size=(uint)Marshal.SizeOf(typeof(GUI))};
                if(!GetGUIThreadInfo(thread,ref gui)||(gui.Flags&0x1e)!=0||gui.MoveSize!=IntPtr.Zero||gui.Capture!=IntPtr.Zero)return false;
                // Don't retain a stale projection while orbiting/panning or
                // interacting with native Revit UI. Resume only on fresh Idling.
                return (GetAsyncKeyState(1)&0x8000)==0&&(GetAsyncKeyState(2)&0x8000)==0&&(GetAsyncKeyState(4)&0x8000)==0;
            }
        }
    }
}
