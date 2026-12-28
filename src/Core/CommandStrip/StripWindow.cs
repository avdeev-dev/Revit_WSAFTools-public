using System;
using System.Windows;
using System.Windows.Interop;

namespace VKiPT.Utilities
{
    internal sealed class StripWindow : Window
    {
        private readonly IntPtr owner;
        private readonly StripView view;
        private string lastPlacement="";
        private bool closed;
        internal StripWindow(IntPtr owner,StripView content,bool closeOnRequest=true)
        {
            this.owner=owner;
            Title="ВКиПТ — командная строка";
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            ShowInTaskbar=false;
            ShowActivated=false;
            Topmost=false;
            WindowStartupLocation=WindowStartupLocation.Manual;
            view=content;
            Background=view.Background;
            Content=view;
            Width=780;Height=view.StripHeight;
            if(closeOnRequest)view.CloseRequested+=Close;
            view.LayoutChanged+=()=>lastPlacement="";
            Closed+=(s,e)=>{closed=true;view.Dispose();};
        }
        internal bool IsClosed=>closed;
        internal bool OwnsWindow(IntPtr hwnd)=>!closed&&hwnd!=IntPtr.Zero&&
            (new WindowInteropHelper(this).Handle==hwnd||view.OwnsPopup(hwnd));
        internal void CloseMenus(){if(!closed)view.CloseMenu();}
        internal void Suspend()
        {
            if(closed||(!IsVisible&&lastPlacement.Length==0))return;
            try{view.CloseMenu();}
            finally
            {
                try{if(IsVisible)Hide();}
                finally{lastPlacement="";}
            }
        }
        internal void Place(int l,int t,int r,int b,uint dpi)
        {
            if(closed)return;
            int width=r-l,height=b-t;
            if(width<280||height<160||!StripNative.IsWindow(owner)){Suspend();return;}
            view.Pulse();
            var h=new WindowInteropHelper(this).EnsureHandle();
            if(dpi==0)dpi=96;
            int margin=Math.Max(8,(int)Math.Round(12*dpi/96.0));
            int targetWidth=width-2*margin;
            int targetHeight=(int)Math.Ceiling(view.StripHeight*dpi/96.0);
            int x=l+margin,y=view.AtTop?t+margin:b-targetHeight-margin;
            string placement=x+","+y+","+targetWidth+","+targetHeight+" dpi="+dpi;
            if(lastPlacement!=placement||!IsVisible)
            {
                view.CloseMenu();
                if(!IsVisible)
                {
                    PositionOwnWindow(h,x,y,targetWidth,targetHeight);
                    Show();
                }
                PositionOwnWindow(h,x,y,targetWidth,targetHeight);
                lastPlacement=placement;
                StripLocal.Log("Position "+placement);
            }
        }
        // Never move, enable, reparent or subclass a document-view HWND.
        // SetWindowPos is restricted to this WPF window, in the owner's process.
        private void PositionOwnWindow(IntPtr h,int x,int y,int width,int height)
        {
            if(h==IntPtr.Zero||h==owner||h!=new WindowInteropHelper(this).Handle
                ||!StripNative.IsWindow(h)||!StripNative.IsWindow(owner))
                throw new InvalidOperationException("Command strip window handle unavailable.");
            StripNative.GetWindowThreadProcessId(h,out var windowPid);
            StripNative.GetWindowThreadProcessId(owner,out var ownerPid);
            if(windowPid==0||windowPid!=ownerPid)
                throw new InvalidOperationException("Command strip window owner changed.");
            if(!StripNative.SetWindowPos(h,IntPtr.Zero,x,y,width,height,StripNative.NoActivateNoZOrder))
                throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
    }
}
