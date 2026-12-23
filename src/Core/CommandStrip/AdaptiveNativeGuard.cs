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
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
        internal static bool RootedIn(IntPtr child,IntPtr owner) =>
            child!=IntPtr.Zero&&owner!=IntPtr.Zero&&GetAncestor(child,2)==owner;
        internal static bool PointerPressed() =>
            (GetAsyncKeyState(1)&0x8000)!=0||(GetAsyncKeyState(2)&0x8000)!=0||
            (GetAsyncKeyState(4)&0x8000)!=0||(GetAsyncKeyState(5)&0x8000)!=0||(GetAsyncKeyState(6)&0x8000)!=0;

        internal static bool Safe(IntPtr owner,Func<IntPtr,bool> isOwnPopup)
        {
            if(!StripNative.IsWindow(owner)||!IsWindowVisible(owner)||StripNative.IsIconic(owner))return false;
            var foreground=StripNative.GetForegroundWindow();
            if(foreground!=owner&&!isOwnPopup(foreground))return false;
            StripNative.GetWindowThreadProcessId(owner,out uint pid);
            if(pid==0)return false;
            bool safe=true;
            int visited=0;
            bool completed=EnumWindows((hwnd,_)=>{
                // A floating view can lie entirely inside the main window's screen rectangle.
                // Reject significant secondary Revit-process windows rather than infer their purpose.
                try
                {
                    if(++visited>4096){safe=false;return false;}
                    if(hwnd==owner||!IsWindowVisible(hwnd))return true;
                    StripNative.GetWindowThreadProcessId(hwnd,out uint other);
                    if(other!=pid||isOwnPopup(hwnd))return true;
                    if(!StripNative.GetWindowRect(hwnd,out var r)||
                        ((long)r.Right-r.Left>=64&&(long)r.Bottom-r.Top>=64))
                    {safe=false;return false;}
                    return true;
                }
                catch{safe=false;return false;} // Never propagate managed exceptions through EnumWindows.

            },IntPtr.Zero);
            return completed&&safe;
        }
    }
}
