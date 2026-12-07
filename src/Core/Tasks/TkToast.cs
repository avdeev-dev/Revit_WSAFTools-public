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
        readonly TkApp _app;
        readonly string _path,_key;
        readonly bool _shared,_overdue;
        readonly Border frame;
        readonly TextBlock head,title,info;
        readonly ScrollViewer textScroll;
        readonly List<Tuple<Button,bool>> buttons=new List<Tuple<Button,bool>>();
        const int GWL_EXSTYLE=-20,WS_EX_NOACTIVATE=0x08000000,WS_EX_TOOLWINDOW=0x80;
        const int WM_MOUSEACTIVATE=0x21,MA_NOACTIVATE=3;
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetWindowLong(IntPtr h,int index,int value);
        static string WhenText(int code) =>
            code == 0 ? "Сегодня срок задачи" :
            code == -1 ? "⚠ Срок задачи наступил" :
            code >= 60 ? $"Через {code / 60} ч срок задачи" : $"Через {code} мин срок задачи";


        public TkToast(TkApp app,TaskItem t,string path,bool shared,int code,string key)
        {
            _app=app;_path=path;_shared=shared;_key=key;TaskId=t.Id;_overdue=code==-1;
            Title="Напоминание — Задачи ВКиПТ";
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=true;ShowActivated=false;
            SizeToContent=SizeToContent.Height;Width=390;MaxHeight=Math.Max(180,SystemParameters.WorkArea.Height*0.65);
            WindowStartupLocation=WindowStartupLocation.Manual;Left=SystemParameters.WorkArea.Right-Width-12;Top=Math.Max(SystemParameters.WorkArea.Top+12,SystemParameters.WorkArea.Bottom-240);
            FontFamily=new FontFamily("Segoe UI");FontSize=13;UseLayoutRounding=true;SnapsToDevicePixels=true;
            SourceInitialized+=(o,e)=>{
                var h=new WindowInteropHelper(this).Handle;
                SetWindowLong(h,GWL_EXSTYLE,GetWindowLong(h,GWL_EXSTYLE)|WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW);
                HwndSource.FromHwnd(h)?.AddHook(MouseActivate);
            };
            var body=new DockPanel{LastChildFill=true};
            var actions=new WrapPanel{Margin=new Thickness(0,8,0,0)};
            Button B(string caption,Action action,bool primary=false)
            {
                var b=new Button{Content=caption,MinHeight=30,Padding=new Thickness(10,4,10,4),Margin=new Thickness(2),BorderThickness=new Thickness(1),Cursor=Cursors.Hand};
                b.Click+=(o,e)=>CrashLog.Safe(action,"задачи: напоминание");buttons.Add(Tuple.Create(b,primary));return b;
            }
            actions.Children.Add(B("Открыть",()=>{OpenTask();Close();},true));
            if(t.Link!=null)actions.Children.Add(B("К виду",()=>_app.GoTo(t.Link)));
            actions.Children.Add(B("Выполнено",()=>{Done();Close();}));
            actions.Children.Add(B("Отложить 15 мин",()=>{ReminderLog.Snooze(_key,DateTime.Now.AddMinutes(15));Close();}));
            actions.Children.Add(B("Закрыть",Close));
            DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);
            var labels=new StackPanel();
            head=new TextBlock{Text="⏰ "+WhenText(code),TextWrapping=TextWrapping.Wrap,FontSize=12};
            title=new TextBlock{Text=t.Title,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,5)};
            string where=shared?"Проект «"+Path.GetFileName(path).Replace(".tasks.json","")+"»":"Личная задача";
            info=new TextBlock{Text=$"Срок: {t.DueText()} · {where}"+(t.Link!=null?$"\n{(t.Link.IsSheet?"Лист: ":"Вид: ")}{t.Link.ViewName}":""),TextWrapping=TextWrapping.Wrap,FontSize=12};
            labels.Children.Add(head);labels.Children.Add(title);labels.Children.Add(info);
            textScroll=new ScrollViewer{Content=labels,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(65,MaxHeight-145)};
            body.Children.Add(textScroll);
            frame=new Border{Child=body,Padding=new Thickness(12),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(8)};
            Content=frame;ApplyTheme();
            PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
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
            head.Foreground=hc?ink:_overdue?B(TkSkin.Red):muted;title.Foreground=ink;info.Foreground=muted;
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

        void Done()
        {
            var t = Fresh();
            if (t == null) return;
            t.Done = true; t.DoneAt = TaskItem.Now(); t.Modified = TaskItem.Now();
            try { TaskStore.Save(_path, new[] { t }); _app.TasksChanged(); }
            catch (Exception ex) { CrashLog.Write(ex, "задачи"); MessageBox.Show("Не удалось сохранить задачу:\n" + ex.Message, "Задачи ВКиПТ"); }
        }

    }
}
