using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    // All operations are called on the originating UI thread. A throttled
    // dispatcher pump preserves the legacy responsive cancellation boundary.
    internal sealed class FluentProgressView:IDisposable
    {
        readonly FluentDialog window;
        readonly TextBlock phase,count;
        readonly ProgressBar bar;
        readonly Button cancel;
        readonly Stopwatch total=Stopwatch.StartNew(),tick=Stopwatch.StartNew();
        long last=-1000;
        int maximum=1;
        bool closed,closing;
        internal bool IsDisposed=>closed;
        internal bool CancelRequested{get;private set;}
        internal int Current=>(int)bar.Value;
        internal int Maximum=>maximum;
        internal FluentProgressView(IntPtr owner,string title):this(owner,title,FluentPaletteFactory.Make(FluentTheme.RevitDark())){}
        internal FluentProgressView(IntPtr owner,string title,FluentPalette palette)
        {
            window=new FluentDialog(owner,title,540,248,400,210,palette);
            var body=new DockPanel{LastChildFill=true};
            var actions=new DockPanel{Margin=new Thickness(0,6,0,0)};
            cancel=window.MakeButton("Отмена");cancel.Click+=(o,e)=>RequestCancel();
            DockPanel.SetDock(cancel,Dock.Right);actions.Children.Add(cancel);
            count=window.Text("Подготовка…",12,window.Muted);actions.Children.Add(count);
            DockPanel.SetDock(actions,Dock.Bottom);body.Children.Add(actions);
            var status=new StackPanel();
            phase=window.Text("Подготовка…",15);phase.FontWeight=FontWeights.SemiBold;phase.Margin=new Thickness(0,3,0,10);
            status.Children.Add(phase);
            bar=new ProgressBar{Minimum=0,Maximum=1,Height=9,Foreground=window.Accent,Background=window.Alternate,BorderThickness=new Thickness(0),Margin=new Thickness(0,3,0,8)};
            System.Windows.Automation.AutomationProperties.SetName(bar,"Выполнение операции");status.Children.Add(bar);
            body.Children.Add(window.Panel(window.Scroll(status)));window.SetBody(body);
            window.Closing+=(o,e)=>{if(!closing){e.Cancel=true;RequestCancel();}};
            window.Closed+=(o,e)=>closed=true;
            window.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape){e.Handled=true;RequestCancel();}};
        }
        internal void Show(){window.Show();}
        internal void RequestCancel()
        {
            if(closed||CancelRequested)return;
            CancelRequested=true;cancel.IsEnabled=false;cancel.Content="Отмена…";
            phase.Text="Запрошена отмена…";
        }
        internal void Phase(string text,int totalCount)
        {
            ThrowIfCancelled();maximum=Math.Max(1,totalCount);
            phase.Text=text??"";bar.Value=0;bar.Maximum=maximum;last=-1000;Pump(0);
        }
        internal void Report(int current)
        {
            ThrowIfCancelled();long t=tick.ElapsedMilliseconds;
            if(t-last<100&&current<maximum)return;
            last=t;Pump(current);
        }
        void Pump(int current)
        {
            int v=Math.Max(0,Math.Min(current,maximum));bar.Value=v;var elapsed=total.Elapsed;
            count.Text=$"{v} из {maximum}  ({100.0*v/maximum:0}%)  {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
            window.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));ThrowIfCancelled();
        }
        void ThrowIfCancelled(){if(CancelRequested||closed||closing)throw new OperationCanceledException();}
        public void Dispose(){if(closed||closing)return;closing=true;try{window.Close();}finally{closed=true;}}
    }
}
