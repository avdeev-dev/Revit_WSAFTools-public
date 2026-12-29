using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace VKiPT.Utilities
{
    // A normal transient WPF notification, never a dockable pane or AppBar.
    // WS_EX_NOACTIVATE plus WM_MOUSEACTIVATE prevent mouse actions stealing
    // Revit's focus; the buttons still receive clicks.
    internal sealed class TkToast:Window
    {
        public readonly string TaskId;
        internal bool Matches(string path,string id)=>TaskId==id&&string.Equals(_path,path,StringComparison.OrdinalIgnoreCase);
        readonly TkApp _app;
        readonly string _path,_key,_headline;
        readonly bool _shared,_overdue;
        readonly Border frame;
        readonly TextBlock head,title,info,waitingLabel;
        readonly ScrollViewer textScroll;
        readonly WrapPanel actions;
        readonly List<Tuple<Button,bool>> buttons=new List<Tuple<Button,bool>>();
        const int GWL_EXSTYLE=-20,WS_EX_NOACTIVATE=0x08000000,WS_EX_TOOLWINDOW=0x80;
        const int WM_MOUSEACTIVATE=0x21,MA_NOACTIVATE=3;
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowLong(IntPtr h,int index,int value);
        [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
        const uint SWP_NOSIZE=0x0001,SWP_NOZORDER=0x0004,SWP_NOACTIVATE=0x0010;
        static string WhenText(int code) =>
            code == 0 ? "Сегодня срок задачи" :
            code == -1 ? "⚠ Срок задачи наступил" :
            code >= 60 ? $"Через {code / 60} ч срок задачи" : $"Через {code} мин срок задачи";


        public TkToast(TkApp app,TaskItem t,string path,bool shared,int code,string key)
        {
            _app=app;_path=path;_shared=shared;_key=key;TaskId=t.Id;_overdue=code==-1;
            Title="Напоминание — Задачи ВКиПТ";
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=true;ShowActivated=false;
            SizeToContent=SizeToContent.Height;Width=390;
            WindowStartupLocation=WindowStartupLocation.Manual;
            FontFamily=new FontFamily("Segoe UI");FontSize=13;UseLayoutRounding=true;SnapsToDevicePixels=true;
            SourceInitialized+=(o,e)=>{
                var h=new WindowInteropHelper(this).Handle;
                SetWindowLong(h,GWL_EXSTYLE,GetWindowLong(h,GWL_EXSTYLE)|WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW);
                HwndSource.FromHwnd(h)?.AddHook(MouseActivate);

            };
            var body=new DockPanel{LastChildFill=true};
            actions=new WrapPanel{Margin=new Thickness(0,8,0,0)};
            Button B(string caption,Action action,bool primary=false)
            {
                var b=new Button{Content=caption,MinHeight=30,Padding=new Thickness(10,4,10,4),Margin=new Thickness(2),BorderThickness=new Thickness(1),Cursor=Cursors.Hand};
                b.Click+=(o,e)=>CrashLog.Safe(action,"задачи: напоминание");buttons.Add(Tuple.Create(b,primary));return b;
            }
            actions.Children.Add(B("Открыть",()=>{OpenTask();Close();},true));
            if(t.Link!=null)actions.Children.Add(B("К виду",()=>_app.GoTo(t.Link)));
            actions.Children.Add(B("Выполнено",()=>{if(Done()){_app.RemovePendingTaskReminders(_path,TaskId);Close();}}));
            actions.Children.Add(B("Отложить 15 мин",()=>{ReminderLog.Snooze(_key,DateTime.Now.AddMinutes(15));Close();}));
            actions.Children.Add(B("Закрыть",Close));
            DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);
            var labels=new StackPanel();
            _headline="⏰ "+WhenText(code);
            head=new TextBlock{Text=_headline,TextWrapping=TextWrapping.Wrap,FontSize=12};
            title=new TextBlock{Text=t.Title,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,5)};
            string where=shared?"Проект «"+Path.GetFileName(path).Replace(".tasks.json","")+"»":"Личная задача";
            info=new TextBlock{Text=$"Срок: {t.DueText()} · {where}"+(t.Link!=null?$"\n{(t.Link.IsSheet?"Лист: ":"Вид: ")}{t.Link.ViewName}":""),TextWrapping=TextWrapping.Wrap,FontSize=12};
            waitingLabel=new TextBlock{Height=18,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,Visibility=Visibility.Hidden};
            labels.Children.Add(head);labels.Children.Add(waitingLabel);labels.Children.Add(title);labels.Children.Add(info);
            textScroll=new ScrollViewer{Content=labels,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            body.Children.Add(textScroll);
            frame=new Border{Child=body,Padding=new Thickness(12),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(8)};
            Content=frame;ApplyTheme();AdaptToWorkArea(System.Windows.Forms.Screen.FromHandle(_app.Owner.Handle).WorkingArea);
            PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        }
        internal double OwnerScale=>ScaleFor(_app.Owner.Handle);
        internal static double ScaleFor(IntPtr owner)
        {
            try{uint dpi=GetDpiForWindow(owner);if(dpi>0)return dpi/96.0;}
            catch(EntryPointNotFoundException){} // legacy Windows fallback
            var source=HwndSource.FromHwnd(owner);
            return source?.CompositionTarget?.TransformToDevice.M11??1.0;
        }
        internal void SetWaitingCount(int waiting)
        {
            waitingLabel.Text=waiting>0?$"Ещё напоминаний: {waiting}":"";
            waitingLabel.Visibility=waiting>0?Visibility.Visible:Visibility.Hidden;
        }
        internal void AdaptToWorkArea(System.Drawing.Rectangle area)
        {
            double scale=OwnerScale;
            double margin=2*Math.Ceiling(12*scale);
            // Allow two physical pixels for HWND/WPF rounding at fractional DPI.
            double width=Math.Max(1,(area.Width-margin-2)/scale),height=Math.Max(1,(area.Height-margin-2)/scale);
            Width=Math.Min(390,width);
            MaxHeight=Math.Min(height,Math.Max(180,height*0.65));
            // Measure actual wrapped action buttons instead of assuming they occupy
            // a fixed height. The long title/details then scroll above those buttons.
            actions.Measure(new Size(Math.Max(1,Width-28),double.PositiveInfinity));
            textScroll.MaxHeight=Math.Max(0,MaxHeight-28-actions.DesiredSize.Height);
        }
        internal void ReservationSize(out int width,out int height)
        {
            // Round outward to native pixels. MaxHeight is the upper WPF bound
            // even if the notification gets taller when its waiting count changes.
            double scale=OwnerScale;
            width=(int)Math.Ceiling(Width*scale-1e-6)+2;height=(int)Math.Ceiling(MaxHeight*scale-1e-6)+2;
        }
        private bool PhysicalSize(out int width,out int height)
        {
            width=height=0;
            if(!TkWin.GetWindowRect(new WindowInteropHelper(this).Handle,out var rect))return false;
            width=rect.Right-rect.Left;height=rect.Bottom-rect.Top;
            return width>0&&height>0;
        }
        private bool MovePhysical(int x,int y)=>SetWindowPos(new WindowInteropHelper(this).Handle,IntPtr.Zero,x,y,0,0,SWP_NOSIZE|SWP_NOZORDER|SWP_NOACTIVATE);
        internal bool DisplayIn(System.Drawing.Rectangle slot)
        {
            // EnsureHandle creates a hidden native window; do not expose an
            // undisplayed notification until we have reserved an on-screen slot.
            var handle=new WindowInteropHelper(this).EnsureHandle();
            if(IsVisible)
            {
                var current=System.Windows.Forms.Screen.FromHandle(handle);
                var target=System.Windows.Forms.Screen.FromRectangle(slot);
                if(!string.Equals(current.DeviceName,target.DeviceName,StringComparison.Ordinal))Hide();
            }
            if(!IsVisible)
            {
                // The HWND can briefly receive a default position while Show()
                // applies WPF's initial placement; keep it invisible until verified.
                Opacity=0;
                if(!MovePhysical(slot.Left,slot.Top))return false;
                Show();
            }
            UpdateLayout();
            if(!PhysicalSize(out int width,out int height)||width>slot.Width||height>slot.Height||
                !MovePhysical(slot.Right-width,slot.Bottom-height))
            {Hide();return false;}
            Opacity=1;return IsVisible;
        }
        IntPtr MouseActivate(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)
        {
            if(message!=WM_MOUSEACTIVATE)return IntPtr.Zero;
            handled=true;return new IntPtr(MA_NOACTIVATE);
        }
        internal void ApplyTheme()
        {
            var p=FluentPaletteFactory.Make(TkSkin.Dark);bool hc=SystemParameters.HighContrast;
            Brush B(System.Drawing.Color c)=>StripFluentStyle.BrushOf(c);
            var card=hc?SystemColors.WindowBrush:B(p.Card);var ink=hc?SystemColors.WindowTextBrush:B(p.Text);
            var muted=hc?ink:B(p.Text2);var accent=hc?SystemColors.HighlightBrush:B(p.Accent);var onAccent=hc?SystemColors.HighlightTextBrush:B(p.OnAccent);
            var border=hc?ink:B(p.CtlBorder);
            Background=card;Foreground=ink;frame.Background=card;frame.BorderBrush=hc?ink:_overdue?B(TkSkin.Red):accent;
            head.Foreground=hc?ink:_overdue?B(TkSkin.Red):muted;title.Foreground=ink;info.Foreground=muted;waitingLabel.Foreground=muted;
            foreach(var pair in buttons)
            {
                var b=pair.Item1;bool primary=pair.Item2;b.Background=primary?accent:card;b.Foreground=primary?onAccent:ink;b.BorderBrush=primary?accent:border;
                b.Template=StripFluentStyle.ButtonTemplate(accent);
            }
            FluentScroll.Apply(textScroll,card,border,accent);
        }
        TaskItem Fresh() => TaskStore.Load(_path).FirstOrDefault(x => x.Id == TaskId);

        void OpenTask()
        {
            var t = Fresh();
            if (t != null) _app.OpenEditor(_path, _shared, t, null);
        }

        bool Done()
        {
            try
            {
                var t=Fresh();
                if(t==null)throw new InvalidOperationException("Задача удалена или недоступна. Закройте напоминание либо повторите действие позже.");
                if(!t.Done)TaskStore.EditExisting(_path,TaskId,t.Modified,_shared,_app.User,true,DateTime.Today);
                _app.TasksChanged();return true;
            }
            catch (Exception ex) { CrashLog.Write(ex, "задачи"); MessageBox.Show("Не удалось сохранить задачу:\n" + ex.Message, "Задачи ВКиПТ");return false; }
        }

    }
}
