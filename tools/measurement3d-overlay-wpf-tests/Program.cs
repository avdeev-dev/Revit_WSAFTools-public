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
        Window owner=null,overlay=null;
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
            Console.WriteLine(checks+" actual Windows overlay checks passed (simulated viewport, not Revit runtime)");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{try{overlay?.Close();owner?.Close();}finally{app.Shutdown();}}
    }
}
