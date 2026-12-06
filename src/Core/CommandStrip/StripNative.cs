using System;
using System.Runtime.InteropServices;
namespace VKiPT.Utilities
{
    internal static class StripNative
    {
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr h,out RECT rect);
        [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left,Top,Right,Bottom; }
        internal const uint NoActivateNoZOrder=0x0010|0x0004|0x0200;
    }
}