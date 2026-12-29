using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;

namespace VKiPT.Utilities
{
    // Detached Revit document windows have a different native/WPF lifetime.
    // Own only our strip HWNDs; never resize, reparent or edit their document grids.
    internal sealed class FloatingStripHost : IDisposable
    {
        private readonly FrameworkElement root;
        private readonly IntPtr owner;
        private readonly StripView[] contents;
        private readonly List<StripWindow> windows=new List<StripWindow>();
        private bool disposed,active,placed;
        internal IntPtr Owner=>owner;
        internal bool IsPresented=>!disposed&&windows.Count>0&&windows.All(w=>!w.IsClosed&&w.IsVisible);
        internal bool HasVisibleWindow=>windows.Any(w=>!w.IsClosed&&w.IsVisible);
        internal bool IsReady=>active&&placed&&IsPresented&&contents.All(v=>v.IsDispatchReady);
        internal FloatingStripHost(AdaptiveNativeGuard.FloatingDocument doc,Func<IntPtr,bool,bool,StripView[]> factory)
        {
            owner=doc.Handle;root=doc.Root;
            uint dpi=StripNative.GetDpiForWindow(owner);if(dpi==0)dpi=96;
            contents=factory(owner,AdaptiveLayoutPolicy.Compact(doc.Bounds.Width*96.0/dpi,false)||doc.Bounds.Height*96.0/dpi<225,false);
            try
            {
                foreach(var v in contents)
                {
                    var w=new StripWindow(owner,v,false);
                    new WindowInteropHelper(w).Owner=owner;
                    windows.Add(w);
                }
            }
            catch{Dispose();throw;}
        }
        internal bool Matches(AdaptiveNativeGuard.FloatingDocument doc)=>
            !disposed&&owner==doc.Handle&&ReferenceEquals(root,doc.Root)&&windows.All(w=>!w.IsClosed);
        internal bool StillOwnsDocument => !disposed&&StripNative.IsWindow(owner)&&root.IsLoaded&&root.IsVisible&&
            ReferenceEquals(HwndSource.FromHwnd(owner)?.RootVisual,root)&&windows.All(w=>!w.IsClosed);
        internal bool OwnsWindow(IntPtr hwnd)=>windows.Any(w=>w.OwnsWindow(hwnd));
        internal void SetActive(bool value){active=value;foreach(var v in contents)v.SetAdaptiveActive(value);}
        internal void CloseMenus(){foreach(var v in contents)v.CloseMenu();}
        internal void Suspend(){placed=false;SetActive(false);foreach(var w in windows)w.Suspend();}
        internal bool Place(AdaptiveNativeGuard.FloatingDocument doc,Func<IntPtr,bool> retireFallback=null)
        {
            placed=false;
            if(!Matches(doc)||!StripNative.IsWindow(owner)){Suspend();return false;}
            uint dpi=StripNative.GetDpiForWindow(owner);if(dpi==0)dpi=96;
            // Width is in physical pixels; density thresholds are WPF DIP.
            bool compact=doc.Bounds.Height*96.0/dpi<225||
                AdaptiveLayoutPolicy.Compact(doc.Bounds.Width*96.0/dpi,contents.Length>0&&contents[0].AdaptiveCompact);
            foreach(var v in contents)v.SetAdaptiveCompact(compact);
            int reserved=contents.Sum(v=>v.StripHeight+24);
            if(!StripPlacementGate.TryFit(doc.Bounds,doc.Bounds,doc.Bounds,dpi,reserved,out var bounds))
            {Suspend();return false;}
            if(retireFallback!=null&&!retireFallback(owner)){Suspend();return false;}
            foreach(var w in windows)w.Place(bounds.Left,bounds.Top,bounds.Right,bounds.Bottom,dpi);
            placed=IsPresented;
            if(!placed)Suspend();
            return placed;
        }
        public void Dispose()
        {
            if(disposed)return;
            // Disable and hide first, even if a later Close encounters an error.
            try{Suspend();}catch(Exception ex){CrashLog.Write(ex,"мультилента: скрытие вынесенного вида");}
            disposed=true;
            foreach(var w in windows.ToArray())
                try{if(!w.IsClosed)w.Close();}catch(Exception ex){CrashLog.Write(ex,"мультилента: вынесенный вид");}
            windows.Clear();
            foreach(var v in contents)
                try{v.Dispose();}catch(Exception ex){CrashLog.Write(ex,"мультилента: вынесенный вид");}
        }
    }
}
