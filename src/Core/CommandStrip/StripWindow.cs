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
        internal void Suspend()
        {
            if(closed)return;
            view.CloseMenu();
            if(IsVisible)Hide();
            lastPlacement="";
        }
        internal void Place(int l,int t,int r,int b)
        {
            if(closed)return;
            int width=r-l,height=b-t;
            if(width<280||height<160||!StripNative.IsWindow(owner)){Suspend();return;}
            view.Pulse();
            var h=new WindowInteropHelper(this).EnsureHandle();
            uint dpi=StripNative.GetDpiForWindow(owner);
            if(dpi==0)dpi=96;
            int margin=Math.Max(8,(int)Math.Round(12*dpi/96.0));
            int targetWidth=width-2*margin;
            int targetHeight=(int)Math.Ceiling(view.StripHeight*dpi/96.0);
            int x=l+margin,y=view.AtTop?t+margin:b-targetHeight-margin;
            string placement=x+","+y+","+targetWidth+","+targetHeight+" dpi="+dpi;
            if(lastPlacement!=placement||!IsVisible)
            {
                view.CloseMenu();
                if(!IsVisible)Show();
                if(!StripNative.SetWindowPos(h,IntPtr.Zero,x,y,targetWidth,targetHeight,StripNative.NoActivateNoZOrder))
                    throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                lastPlacement=placement;
                StripLocal.Log("Position "+placement);
            }
        }
    }
}
