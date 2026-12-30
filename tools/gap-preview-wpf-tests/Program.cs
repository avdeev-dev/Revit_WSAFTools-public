using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VKiPT.Utilities.Loader;
using G=VKiPT.Utilities.Shared.PipeSpacingGeometry;
using P=VKiPT.Utilities.Shared.PipeGapProjection;
using D=System.Drawing;

static class Program
{
    static int checks;
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    static void Check(bool success,string label)
    {if(!success)throw new Exception(label);Interlocked.Increment(ref checks);Console.WriteLine("PASS "+label);}
    static void Pump()
    {
        var f=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>f.Continue=false));
        Dispatcher.PushFrame(f);
    }
    [STAThread]static int Main()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var owner=new Window{Width=640,Height=440,Left=80,Top=80,WindowStartupLocation=WindowStartupLocation.Manual,Title="WFAS live preview host",ShowInTaskbar=false};
        var ready=new ManualResetEventSlim();var begin=new ManualResetEventSlim();var done=new ManualResetEventSlim();
        Exception error=null;IntPtr overlay=IntPtr.Zero;
        try
        {
            owner.Show();Pump();
            IntPtr h=new WindowInteropHelper(owner).Handle;
            Check(GapPreviewNative.Rectangle(h,out var ownerRect),"real owner HWND");
            var rect=new D.Rectangle(ownerRect.Left+25,ownerRect.Top+60,ownerRect.Width-50,ownerRect.Height-90);
            G.Point Pt(double x,double y)=>new G.Point(x,y);
            var main=new P.Profile(new G.Segment(1,Pt(2,5),Pt(18,5)),.4);
            var neighbor=new P.Profile(new G.Segment(2,Pt(2,10),Pt(18,10)),.5);
            var frame=new GapPreviewFrame(h,ownerRect,rect,GapPreviewNative.GetDpiForWindow(h),1,1,0,20,
                rect.Width/20d,rect.Height/20d,main,new[]{neighbor},20,false);
            var t=new Thread(()=>
            {
                try
                {
                    GapPreviewNative.MatchDpiContext(h);
                    using(var layer=new GapPreviewLayer(h))
                    {
                        Check(layer.Prepare(frame),"real WPF layer prepared before drag");
                        overlay=layer.Handle;
                        Check(!IsWindowVisible(overlay),"layer hidden before drag");
                        Check(GapPreviewNative.OwnOverlay(overlay,h)&&(GapPreviewNative.GetWindowLong(overlay,-20)&8)==0,"owned layered click-through non-topmost HWND");
                        Check(SendMessage(overlay,0x84,IntPtr.Zero,IntPtr.Zero).ToInt64()==-1,"HTTRANSPARENT");
                        Check(SendMessage(overlay,0x21,IntPtr.Zero,IntPtr.Zero).ToInt64()==3,"MA_NOACTIVATE");
                        ready.Set();
                        if(!begin.Wait(8000))throw new Exception("host did not start native-loop rehearsal");
                        var gaps=P.Nearest(main,new[]{neighbor},Pt(8,5),20,false);
                        Check(layer.Display(frame,gaps),"display while host dispatcher is blocked");
                        Pump();Pump();
                        Check(IsWindowVisible(overlay),"actual HWND visible");
                        Check(GapPreviewNative.Rectangle(overlay,out var actual)&&actual==rect,"exact viewport bounds");
                        var visual=layer.Visual;
                        int w=(int)visual.ActualWidth,hh=(int)visual.ActualHeight;
                        Check(w>80&&hh>50,"WPF layout");
                        var bmp=new RenderTargetBitmap(w,hh,96,96,PixelFormats.Pbgra32);
                        bmp.Render(visual);var px=new byte[w*hh*4];bmp.CopyPixels(px,w*4,0);
                        Check(px.Where((b,i)=>i%4==3).Count(x=>x>100)>300&&px.Where((b,i)=>i%4==3).Count(x=>x==0)>300,"actual ink and transparent background");
                        var moved=main.Shift(Pt(0,2));
                        Check(layer.Display(frame,P.Nearest(moved,new[]{neighbor},Pt(8,7),20,false)),"second frame while host blocked");
                        Pump();layer.Hide();Pump();
                        Check(!IsWindowVisible(overlay),"release hides actual native layer");
                    }
                    Check(!IsWindow(overlay),"owned layer disposed");
                }
                catch(Exception ex){error=ex;}
                finally{ready.Set();done.Set();}
            }){IsBackground=true};
            t.SetApartmentState(ApartmentState.STA);t.Start();
            var until=DateTime.UtcNow.AddSeconds(12);
            while(!ready.IsSet&&DateTime.UtcNow<until){Pump();Thread.Sleep(10);}
            Check(ready.IsSet,"separate STA ready");
            if(error!=null)throw error;
            begin.Set();
            // No Dispatcher.PushFrame here; mimic Revit blocking its UI
            // dispatcher during a native mouse gesture.
            Check(done.Wait(12000),"renderer completed without host dispatcher");
            if(error!=null)throw error;
            Console.WriteLine(checks+" actual Windows WPF/live dispatcher checks (simulated host; not Revit)");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{begin.Set();owner.Close();app.Shutdown();}
    }
}
