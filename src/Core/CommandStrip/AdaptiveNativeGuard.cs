using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;

namespace VKiPT.Utilities
{
    // Read-only Win32 checks. No hooks, HWND reparenting, message interception or native layout repairs.
    internal static class AdaptiveNativeGuard
    {
        private delegate bool EnumProc(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumProc callback, IntPtr state);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumChildWindows(IntPtr parent,EnumProc callback,IntPtr state);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetGUIThreadInfo(uint thread,ref GUIThreadInfo info);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] private static extern IntPtr GetCapture();
        [DllImport("user32.dll",EntryPoint="GetWindowLongW",SetLastError=true)]
        private static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int maxCount);
        [StructLayout(LayoutKind.Sequential)] private struct NativePoint { internal int X,Y; }
        [StructLayout(LayoutKind.Sequential)] private struct GUIThreadInfo
        {
            internal uint Size,Flags;
            internal IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;
            internal StripNative.RECT CaretRect;
        }
        internal static bool TryCursor(out int x,out int y)
        {
            bool ok=GetCursorPos(out var p);x=p.X;y=p.Y;return ok;
        }
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
        internal sealed class FloatingDocument
        {
            internal IntPtr Handle;
            internal FrameworkElement Root;
            internal StripScreenRect Bounds;
        }
        // All inspection is on Revit's UI thread and only for visible same
        // thread/process top-level HWNDs. No title or arbitrary class bypass.
        internal static FloatingDocument[] FindFloatingDocuments(IntPtr owner,IReadOnlyList<StripScreenRect> views)
        {
            var result=new List<FloatingDocument>();
            if(!StripNative.IsWindow(owner)||!IsWindowEnabled(owner))return result.ToArray();
            uint thread=StripNative.GetWindowThreadProcessId(owner,out uint pid);
            var foreground=StripNative.GetForegroundWindow();
            if(thread==0||pid==0||StripNative.GetWindowThreadProcessId(foreground,out uint fgPid)!=thread||fgPid!=pid)
                return result.ToArray();
            var gui=new GUIThreadInfo{Size=(uint)Marshal.SizeOf(typeof(GUIThreadInfo))};
            if(!GetGUIThreadInfo(thread,ref gui)||(gui.Flags&0x1e)!=0||gui.MoveSize!=IntPtr.Zero)return result.ToArray();
            int visited=0;
            bool complete=EnumWindows((hwnd,_)=>{
                if(++visited>4096||result.Count>6)return false;
                try
                {
                    if(hwnd==owner||!IsWindowVisible(hwnd)||!IsWindowEnabled(hwnd)||StripNative.IsIconic(hwnd)||
                       StripNative.GetWindowThreadProcessId(hwnd,out uint other)!=thread||other!=pid||
                       (GetWindowLong(hwnd,-20)&0x08000000)!=0||
                       (DwmGetWindowAttribute(hwnd,14,out int cloak,sizeof(int))==0&&cloak!=0))return true;
                    // Current dispatcher HwndSource only; no reflection into a dialog.
                    if(!(HwndSource.FromHwnd(hwnd)?.RootVisual is FrameworkElement root))return true;
                    if(AdaptivePaneHost.TryFloatingBounds(root,hwnd,views,out var bounds))
                        result.Add(new FloatingDocument{Handle=hwnd,Root=root,Bounds=bounds});
                    return true;
                }
                catch{return true;} // Unrecognized root remains blocked by Safe.
            },IntPtr.Zero);
            return complete&&result.Count<=6?result.ToArray():Array.Empty<FloatingDocument>();
        }
        internal static bool RootedIn(IntPtr child,IntPtr owner) =>
            child!=IntPtr.Zero&&owner!=IntPtr.Zero&&GetAncestor(child,2)==owner;
        internal static bool PointerPressed() =>
            GetCapture()!=IntPtr.Zero||(GetAsyncKeyState(1)&0x8000)!=0||(GetAsyncKeyState(2)&0x8000)!=0||
            (GetAsyncKeyState(4)&0x8000)!=0||(GetAsyncKeyState(5)&0x8000)!=0||(GetAsyncKeyState(6)&0x8000)!=0;

        private static string WindowClass(IntPtr hwnd)
        {
            var name=new System.Text.StringBuilder(256);
            int length=GetClassName(hwnd,name,name.Capacity);
            return length>0&&length<name.Capacity-1?name.ToString():null;
        }

        // No app-specific process names, window titles, managed reflection, or
        // UI mutations. Real document windows are validated separately;
        // unknown native content must never pass the auxiliary-window exception.
        private static bool OrdinaryChildTree(IntPtr root,uint thread,uint pid,out string diagnostic)
        {
            bool ordinary=true;
            int visited=0;
            string detail="";
            EnumChildWindows(root,(child,_)=>{
                try
                {
                    if(++visited>512){ordinary=false;detail="child tree limit";return false;}
                    uint childThread=StripNative.GetWindowThreadProcessId(child,out uint childPid);
                    var name=WindowClass(child);
                    if(childThread!=thread||childPid!=pid||!AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild(name))
                    {ordinary=false;detail="non-ordinary child class="+(name??"unavailable");return false;}
                    return true;
                }
                catch{ordinary=false;detail="child inspection failed";return false;}
            },IntPtr.Zero);
            diagnostic=detail;
            return ordinary&&StripNative.IsWindow(root);
        }

        // Existing, validated grids are not changed merely because the user
        // switched apps, opened a menu or interacted with a modeless window.
        // While Revit is not ready to inspect, keep the attachment unchanged.
        internal static bool CanInspectAttached(IntPtr owner,Func<IntPtr,bool> isOwnPopup,out bool otherForeground,Func<IntPtr,bool> isDocument=null)
        {
            var foreground=StripNative.GetForegroundWindow();
            otherForeground=foreground!=owner&&!isOwnPopup(foreground)&&!(isDocument?.Invoke(foreground)??false);
            if(otherForeground||!StripNative.IsWindow(owner)||!IsWindowVisible(owner)||
                !IsWindowEnabled(owner)||StripNative.IsIconic(owner))return false;
            uint thread=StripNative.GetWindowThreadProcessId(owner,out uint pid);
            var gui=new GUIThreadInfo{Size=(uint)Marshal.SizeOf(typeof(GUIThreadInfo))};
            return pid!=0&&thread!=0&&GetGUIThreadInfo(thread,ref gui)&&(gui.Flags&0x1e)==0&&gui.MoveSize==IntPtr.Zero;
        }

        internal static bool Safe(IntPtr owner,Func<IntPtr,bool> isOwnPopup) => Safe(owner,isOwnPopup,out _);
        internal static bool Safe(IntPtr owner,Func<IntPtr,bool> isOwnPopup,out string reason,Func<IntPtr,bool> isDocument=null)
        {
            reason="main window unavailable or disabled";
            if(!StripNative.IsWindow(owner)||!IsWindowVisible(owner)||!IsWindowEnabled(owner)||StripNative.IsIconic(owner))return false;
            var foreground=StripNative.GetForegroundWindow();
            reason="another foreground window";
            if(foreground!=owner&&!isOwnPopup(foreground)&&!(isDocument?.Invoke(foreground)??false))return false;
            uint thread=StripNative.GetWindowThreadProcessId(owner,out uint pid);
            reason="main GUI thread unavailable";
            if(pid==0||thread==0)return false;
            var gui=new GUIThreadInfo{Size=(uint)Marshal.SizeOf(typeof(GUIThreadInfo))};
            reason="native menu or move/resize";
            if(!GetGUIThreadInfo(thread,ref gui)||(gui.Flags&0x1e)!=0||gui.MoveSize!=IntPtr.Zero)return false;
            string blocked="secondary window enumeration failed";
            bool safe=true;
            int visited=0,ignoredHelpers=0;
            bool completed=EnumWindows((hwnd,_)=>{
                try
                {
                    if(++visited>4096){safe=false;return false;}
                    if(hwnd==owner||!IsWindowVisible(hwnd))return true;
                    uint otherThread=StripNative.GetWindowThreadProcessId(hwnd,out uint other);
                    if(other!=pid||isOwnPopup(hwnd)||(isDocument?.Invoke(hwnd)??false))return true;
                    // Cloaked and explicitly non-activating surfaces are not interactive views.
                    // Keep the conservative check for every significant activatable window
                    // in the Revit process, including floating documents on another thread.
                    bool cloaked=DwmGetWindowAttribute(hwnd,14,out int cloak,sizeof(int))==0&&cloak!=0;
                    bool noActivate=(GetWindowLong(hwnd,-20)&0x08000000)!=0;
                    if(!StripNative.GetWindowRect(hwnd,out var r))
                    {safe=false;blocked="secondary window bounds unavailable";return false;}
                    if(AdaptiveLayoutPolicy.BlockSecondary(cloaked,noActivate,
                        (long)r.Right-r.Left,(long)r.Bottom-r.Top))
                    {
                        string name=WindowClass(hwnd);
                        bool sameThread=otherThread==thread;
                        // The main Revit owner is already proved foreground/enabled
                        // and the GUI thread is not in a menu or move/size operation.
                        // A helper with focus, capture or active input is still unsafe.
                        bool interacting=RootedIn(foreground,hwnd)||RootedIn(gui.Active,hwnd)||
                            RootedIn(gui.Focus,hwnd)||RootedIn(gui.Capture,hwnd)||
                            RootedIn(gui.MenuOwner,hwnd)||RootedIn(gui.MoveSize,hwnd);
                        string detail="";
                        bool ordinary=AdaptiveLayoutPolicy.WinFormsAuxiliaryClass(name)&&sameThread&&!interacting&&
                            OrdinaryChildTree(hwnd,thread,pid,out detail);
                        if(AdaptiveLayoutPolicy.IgnoreInactiveWinForms(name,sameThread,interacting,ordinary))
                        {ignoredHelpers++;return true;}
                        string rootType=sameThread?(HwndSource.FromHwnd(hwnd)?.RootVisual?.GetType().FullName??"unavailable"):"other thread";
                        safe=false;blocked="secondary activatable window class="+(name??"unavailable")+"; root="+rootType+
                            "; same UI thread="+sameThread+"; active input="+interacting+
                            (string.IsNullOrEmpty(detail)?"":"; "+detail);
                        return false;
                    }
                    return true;
                }
                catch{safe=false;blocked="secondary window inspection failed";return false;}
            },IntPtr.Zero);
            reason=completed&&safe?(ignoredHelpers>0?"validated inactive WinForms auxiliary windows="+ignoredHelpers:""):blocked;
            return completed&&safe;
        }
    }
}
