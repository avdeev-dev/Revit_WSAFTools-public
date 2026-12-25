using System;
using System.Runtime.InteropServices;

namespace VKiPT.Utilities
{
    // Read-only Win32 checks. No hooks, HWND reparenting, message interception or native layout repairs.
    internal static class AdaptiveNativeGuard
    {
        private delegate bool EnumProc(IntPtr hwnd, IntPtr state);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumProc callback, IntPtr state);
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
        internal static bool RootedIn(IntPtr child,IntPtr owner) =>
            child!=IntPtr.Zero&&owner!=IntPtr.Zero&&GetAncestor(child,2)==owner;
        internal static bool PointerPressed() =>
            GetCapture()!=IntPtr.Zero||(GetAsyncKeyState(1)&0x8000)!=0||(GetAsyncKeyState(2)&0x8000)!=0||
            (GetAsyncKeyState(4)&0x8000)!=0||(GetAsyncKeyState(5)&0x8000)!=0||(GetAsyncKeyState(6)&0x8000)!=0;

        internal static bool Safe(IntPtr owner,Func<IntPtr,bool> isOwnPopup) => Safe(owner,isOwnPopup,out _);
        internal static bool Safe(IntPtr owner,Func<IntPtr,bool> isOwnPopup,out string reason)
        {
            reason="main window unavailable or disabled";
            if(!StripNative.IsWindow(owner)||!IsWindowVisible(owner)||!IsWindowEnabled(owner)||StripNative.IsIconic(owner))return false;
            var foreground=StripNative.GetForegroundWindow();
            reason="another foreground window";
            if(foreground!=owner&&!isOwnPopup(foreground))return false;
            uint thread=StripNative.GetWindowThreadProcessId(owner,out uint pid);
            reason="main GUI thread unavailable";
            if(pid==0||thread==0)return false;
            var gui=new GUIThreadInfo{Size=(uint)Marshal.SizeOf(typeof(GUIThreadInfo))};
            reason="native menu or move/resize";
            if(!GetGUIThreadInfo(thread,ref gui)||(gui.Flags&0x1e)!=0||gui.MoveSize!=IntPtr.Zero)return false;
            string blocked="secondary window enumeration failed";
            bool safe=true;
            int visited=0;
            bool completed=EnumWindows((hwnd,_)=>{
                try
                {
                    if(++visited>4096){safe=false;return false;}
                    if(hwnd==owner||!IsWindowVisible(hwnd))return true;
                    uint otherThread=StripNative.GetWindowThreadProcessId(hwnd,out uint other);
                    if(other!=pid||isOwnPopup(hwnd))return true;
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
                        var name=new System.Text.StringBuilder(128);
                        GetClassName(hwnd,name,name.Capacity);
                        safe=false;blocked="secondary activatable window class="+name+"; same UI thread="+(otherThread==thread);
                        return false;
                    }
                    return true;
                }
                catch{safe=false;blocked="secondary window inspection failed";return false;}
            },IntPtr.Zero);
            reason=completed&&safe?"":blocked;
            return completed&&safe;
        }
    }
}
