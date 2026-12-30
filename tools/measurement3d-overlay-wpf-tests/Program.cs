using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VKiPT.Utilities;

internal static class Program
{
    [StructLayout(LayoutKind.Sequential)]struct RECT {internal int L,T,R,B;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out RECT r);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr wp,IntPtr lp);
    const BindingFlags Any=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static int checks;
    static void Check(bool success,string label)
    {if(!success)throw new InvalidOperationException(label);Console.WriteLine("PASS "+label);checks++;}
    static void Pump(Window w)
    {
        w.UpdateLayout();
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
        Dispatcher.PushFrame(frame);
    }
    [STAThread]static int Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Window owner=null,overlay=null,floating=null,panel=null;
        try
        {
            owner=new Window{Width=620,Height=440,Left=80,Top=80,WindowStartupLocation=WindowStartupLocation.Manual,Title="WFAS test owner",ShowInTaskbar=false};
            owner.Show();Pump(owner);
            var ownerHandle=new WindowInteropHelper(owner).Handle;
            Check(ownerHandle!=IntPtr.Zero&&GetWindowRect(ownerHandle,out _),"actual Windows owner HWND");
            GetWindowRect(ownerHandle,out var area);
            var native=typeof(MeasurementScreenOverlay).GetNestedType("Native",BindingFlags.NonPublic);
            var rectType=native.GetNestedType("RECT",BindingFlags.NonPublic);
            var rect=Activator.CreateInstance(rectType,Any,null,new object[]{area.L+30,area.T+60,area.R-30,area.B-30},null);
            var type=typeof(MeasurementScreenOverlay).GetNestedType("OverlayWindow",BindingFlags.NonPublic);
            overlay=(Window)Activator.CreateInstance(type,Any,null,new object[]{ownerHandle},null);
            var width=area.R-area.L-60;var height=area.B-area.T-90;
            MeasurePoint3 P(double x,double y,double z)=>new MeasurePoint3(x,y,z);
            Check(MeasurementScreenProjection.TryCreate(P(0,0,0),P(width,height,0),P(1,0,0),P(0,1,0),width,height,out var projection),"viewport projection fixture");
            var lines=new[]{new MeasurementDetachedLine(P(width*.2,height*.2,10),P(width*.8,height*.7,50),2,"3051,6 мм")};
            type.GetMethod("SetScene",Any).Invoke(overlay,new object[]{lines,projection});
            Check((bool)type.GetMethod("Place",Any).Invoke(overlay,new object[]{rect,IntPtr.Zero}),"actual overlay placed in requested viewport");
            Pump(overlay);
            var h=new WindowInteropHelper(overlay).Handle;
            int bits=0x08000000|0x20|0x80|0x80000;
            Check((GetWindowLong(h,-20)&bits)==bits&&(GetWindowLong(h,-20)&8)==0,"layered transparent no-activate HWND and not always-on-top");
            Check(GetWindow(h,4)==ownerHandle&&!overlay.Topmost&&!overlay.ShowActivated&&!overlay.Focusable&&!overlay.IsHitTestVisible,"owned passive WPF overlay");
            Check(SendMessage(h,0x84,IntPtr.Zero,IntPtr.Zero).ToInt64()==-1,"actual WM_NCHITTEST returns HTTRANSPARENT");
            Check(SendMessage(h,0x21,IntPtr.Zero,IntPtr.Zero).ToInt64()==3,"actual WM_MOUSEACTIVATE returns MA_NOACTIVATE");
            Check(GetWindowRect(h,out var actual)&&Math.Abs(actual.L-(area.L+30))<=2&&Math.Abs(actual.T-(area.T+60))<=2&&Math.Abs(actual.R-(area.R-30))<=2&&Math.Abs(actual.B-(area.B-30))<=2,"actual viewport window rectangle");
            var visual=(FrameworkElement)overlay.Content;
            int w=(int)visual.ActualWidth,hp=(int)visual.ActualHeight;
            Check(w>80&&hp>50,"screen drawing has nonempty WPF layout");
            var bitmap=new RenderTargetBitmap(w,hp,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);var px=new byte[w*hp*4];bitmap.CopyPixels(px,w*4,0);
            Check(px.Where((b,i)=>i%4==3).Count(a=>a>100)>300&&px.Where((b,i)=>i%4==3).Count(a=>a==0)>300,"actual WPF render contains measurement ink and clear background");
            Check((bool)type.GetMethod("MatchesOwnerPosition",Any).Invoke(overlay,null),"owner position confirmed");
            overlay.Hide();Pump(owner);Check(!overlay.IsVisible,"hidden overlay does not remain visible for selection");
            overlay.Close();overlay=null;Pump(owner);Check(!IsWindow(h),"overlay HWND destroyed on close");

            // Real same-process, same-GUI-thread floating HWND whose viewport
            // extends outside main. Its synthetic WPF document root deliberately
            // matches the exact production AvalonDock root allowlist.
            floating=new Xceed.Wpf.AvalonDock.Controls.LayoutDocumentFloatingWindowControl
            {Owner=owner,Width=430,Height=300,Left=owner.Left+owner.Width-320,Top=owner.Top+owner.Height-100,
                WindowStartupLocation=WindowStartupLocation.Manual,Title="WFAS test floating document",ShowInTaskbar=false};
            floating.Show();Pump(floating);
            var fh=new WindowInteropHelper(floating).Handle;
            Check(fh!=ownerHandle&&fh!=IntPtr.Zero&&GetWindowRect(fh,out _),"actual separate floating document HWND");
            GetWindowRect(fh,out var floatArea);
            var floatView=new StripScreenRect(floatArea.L+10,floatArea.T+40,floatArea.R-10,floatArea.B-10);
            Check(floatView.Right>area.R||floatView.Bottom>area.B||floatView.Left<area.L||floatView.Top<area.T,"floating viewport extends outside main owner");
            var floatRoot=HwndSource.FromHwnd(fh)?.RootVisual as FrameworkElement;
            Check(AdaptivePaneHost.TryFloatingBounds(floatRoot,fh,new[]{floatView},out var proven)&&proven.Equals(floatView),"real document-root and exact viewport validation");
            var candidate=new AdaptiveNativeGuard.FloatingDocument{Handle=fh,Root=floatRoot,Bounds=proven};
            var floatRect=Activator.CreateInstance(rectType,Any,null,new object[]{floatView.Left,floatView.Top,floatView.Right,floatView.Bottom},null);
            panel=new Window{Owner=owner,Width=250,Height=180,Title="WFAS test panel",ShowInTaskbar=false};
            panel.Show();Pump(panel);
            var ph=new WindowInteropHelper(panel).Handle;
            var select=native.GetMethod("SelectOwner",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
            IntPtr Select(IntPtr prior,IntPtr foreground,AdaptiveNativeGuard.FloatingDocument[] candidates)
            {
                object[] args={ownerHandle,ph,prior,floatRect,foreground,candidates,null};
                return (IntPtr)select.Invoke(null,args);
            }
            Check(Select(IntPtr.Zero,fh,new[]{candidate})==fh,"floating viewport exact foreground owner selected");
            Check(Select(fh,ph,new[]{candidate})==fh&&Select(IntPtr.Zero,ph,new[]{candidate})==fh,"own panel retains verified floating owner; unique outside-main candidate");
            Check(Select(fh,ownerHandle,new[]{candidate})==IntPtr.Zero,"main foreground cannot display detached viewport over main");
            Check(Select(IntPtr.Zero,fh,new[]{candidate,candidate})==IntPtr.Zero,"ambiguous verified candidate refused");
            Check(Select(IntPtr.Zero,fh,Array.Empty<AdaptiveNativeGuard.FloatingDocument>())==IntPtr.Zero,"same-process HWND without proof refused");
            var panelRoot=HwndSource.FromHwnd(ph)?.RootVisual as FrameworkElement;
            Check(!AdaptivePaneHost.TryFloatingBounds(panelRoot,ph,new[]{floatView},out _),"ordinary WPF dialogue is not a floating document");
            overlay=(Window)Activator.CreateInstance(type,Any,null,new object[]{fh},null);
            type.GetMethod("SetScene",Any).Invoke(overlay,new object[]{lines,projection});
            Check((bool)type.GetMethod("Place",Any).Invoke(overlay,new object[]{floatRect,ph}),"overlay placed over detached viewport");
            Pump(overlay);
            var floatOverlay=new WindowInteropHelper(overlay).Handle;
            Check(GetWindow(floatOverlay,4)==fh&&GetWindow(floatOverlay,4)!=ownerHandle&&(GetWindowLong(floatOverlay,-20)&bits)==bits&&
                (GetWindowLong(floatOverlay,-20)&8)==0,"re-created overlay owned by actual floating HWND and remains click-through");
            Check(GetWindowRect(floatOverlay,out var fa)&&Math.Abs(fa.L-floatView.Left)<=2&&Math.Abs(fa.R-floatView.Right)<=2&&
                Math.Abs(fa.T-floatView.Top)<=2&&Math.Abs(fa.B-floatView.Bottom)<=2,"detached overlay actual bounds match viewport");
            floating.Close();floating=null;Pump(owner);
            Check(!IsWindow(floatOverlay)||!(bool)type.GetMethod("MatchesOwnerPosition",Any).Invoke(overlay,null),"floating owner closure invalidates overlay");
            if(IsWindow(floatOverlay))overlay.Close();
            overlay=null;
            Console.WriteLine(checks+" actual Windows overlay checks passed (simulated viewport, not Revit runtime)");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{try{overlay?.Close();panel?.Close();floating?.Close();owner?.Close();}finally{app.Shutdown();}}
    }
}
