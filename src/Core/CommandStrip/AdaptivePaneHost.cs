using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Grid=System.Windows.Controls.Grid;
using Point=System.Windows.Point;

namespace VKiPT.Utilities
{
    // Unsupported internal WPF layout, strictly opt-in. Never move or reparent a native HWND.
    internal sealed class AdaptivePaneHost
    {
        internal const string PaneType="Xceed.Wpf.AvalonDock.Controls.LayoutDocumentPaneControl";
        private const string HostType="UIFramework.MFCMDIFrameHost";
        private readonly Grid grid;
        private readonly FrameworkElement pane,header,background,document;
        private readonly RowDefinition headerRow,documentRow;
        private readonly RowDefinition topRow=new RowDefinition{Height=GridLength.Auto}, bottomRow=new RowDefinition{Height=GridLength.Auto};
        private readonly object originalRow,originalSpan;
        private StripView[] views=Array.Empty<StripView>();
        private bool changedRow,changedSpan;
        private int assignedDocRow,assignedSpan;
        internal FrameworkElement Pane=>pane;
        internal double Width=>pane.ActualWidth;
        internal string OuterLayoutStamp()
        {
            // Outer pane bounds do not include the resize of its content caused by the strip.
            var a=pane.PointToScreen(new Point(0,0));
            var b=pane.PointToScreen(new Point(pane.ActualWidth,pane.ActualHeight));
            return Math.Round(a.X)+","+Math.Round(a.Y)+","+Math.Round(b.X)+","+Math.Round(b.Y);
        }
        private bool HasTop=>views.Any(v=>v.AtTop);
        private bool HasBottom=>views.Any(v=>!v.AtTop);

        private AdaptivePaneHost(Grid grid,FrameworkElement pane,FrameworkElement header,FrameworkElement background,FrameworkElement document)
        {
            this.grid=grid;this.pane=pane;this.header=header;this.background=background;this.document=document;
            headerRow=grid.RowDefinitions[0];documentRow=grid.RowDefinitions[1];
            originalRow=ReadRestorable(document,Grid.RowProperty);
            originalSpan=ReadRestorable(background,Grid.RowSpanProperty);
        }

        internal static FrameworkElement[] FindPanes(FrameworkElement root)=>
            Walk(root).OfType<FrameworkElement>()
                .Where(x=>x.GetType().FullName==PaneType&&x.IsLoaded&&x.IsVisible).ToArray();

        internal static AdaptivePaneHost Inspect(FrameworkElement pane)
        {
            if(pane.ActualWidth<300||pane.ActualHeight<220||
               VisualTreeHelper.GetChildrenCount(pane)!=1 || !(VisualTreeHelper.GetChild(pane,0) is Grid grid)
                ||grid.GetType()!=typeof(Grid)||grid.RowDefinitions.Count!=2||grid.ColumnDefinitions.Count!=0
                ||!grid.RowDefinitions[0].Height.IsAuto||!grid.RowDefinitions[1].Height.IsStar||grid.Children.Count!=3)
                return null;
            var children=grid.Children.OfType<FrameworkElement>().ToArray();
            var header=children.SingleOrDefault(x=>x is Grid&&Grid.GetRow(x)==0&&Grid.GetRowSpan(x)==1);
            var background=children.SingleOrDefault(x=>x is Border&&Grid.GetRow(x)==0&&Grid.GetRowSpan(x)==2);
            var document=children.SingleOrDefault(x=>x is Border&&Grid.GetRow(x)==1&&Grid.GetRowSpan(x)==1);
            if(header==null||background==null||document==null||children.Any(x=>Grid.GetColumn(x)!=0||Grid.GetColumnSpan(x)!=1)
                ||FindValidHost(document)==null)return null;
            return new AdaptivePaneHost(grid,pane,header,background,document);
        }

        internal bool TryRectangle(IntPtr owner,out StripScreenRect rect)
        {
            rect=default(StripScreenRect);
            if(!pane.IsLoaded||!pane.IsVisible||pane.ActualWidth<300||pane.ActualHeight<160)return false;
            var host=FindValidHost(document);
            if(host==null||!ReferenceEquals(PresentationSource.FromVisual(pane),PresentationSource.FromVisual(host)))return false;
            StripNative.GetWindowThreadProcessId(owner,out var ownerPid);
            StripNative.GetWindowThreadProcessId(host.Handle,out var hostPid);
            if(ownerPid==0||hostPid!=ownerPid||!AdaptiveNativeGuard.RootedIn(host.Handle,owner)||!StripNative.GetWindowRect(host.Handle,out var r)||
                !StripNative.GetWindowRect(owner,out var main))return false;
            rect=new StripScreenRect(r.Left,r.Top,r.Right,r.Bottom);
            return rect.Valid&&r.Left>=main.Left&&r.Top>=main.Top&&r.Right<=main.Right&&r.Bottom<=main.Bottom;
        }

        internal void Attach(StripView[] contents)
        {
            if(contents==null||contents.Length<1||contents.Length>2||contents.Any(v=>v==null)||
               contents.Select(v=>v.AtTop).Distinct().Count()!=contents.Length)throw new InvalidOperationException("Invalid strip sections.");
            views=contents;
            assignedDocRow=HasTop?2:1;
            assignedSpan=2+views.Length;
            if(HasTop)grid.RowDefinitions.Insert(1,topRow);
            if(HasBottom)grid.RowDefinitions.Add(bottomRow);
            Grid.SetRow(document,assignedDocRow);changedRow=true;
            Grid.SetRowSpan(background,assignedSpan);changedSpan=true;
            foreach(var v in views)
            {
                v.UseHostBackground(header);
                Grid.SetRow(v,v.AtTop?1:assignedDocRow+1);
                grid.Children.Add(v);
            }
        }

        private static object ReadRestorable(DependencyObject target,DependencyProperty property)
        {
            var source=DependencyPropertyHelper.GetValueSource(target,property);
            var local=target.ReadLocalValue(property);
            if(source.IsExpression||source.IsAnimated||source.IsCoerced||
                (local!=DependencyProperty.UnsetValue&&!(local is int)))
                throw new InvalidOperationException("Свойство компоновки имеет динамическое значение.");
            return local;
        }
        private static IEnumerable<DependencyObject> Walk(DependencyObject root)
        {
            var queue=new Queue<DependencyObject>();
            queue.Enqueue(root);
            int visited=0;
            while(queue.Count>0)
            {
                if(++visited>6000)throw new InvalidOperationException("Превышен предел обхода UI.");
                var node=queue.Dequeue();
                yield return node;
                if(!(node is Visual)&&!(node is System.Windows.Media.Media3D.Visual3D))continue;
                int count=VisualTreeHelper.GetChildrenCount(node);
                for(int i=0;i<count;i++)queue.Enqueue(VisualTreeHelper.GetChild(node,i));
            }
        }
        private static HwndHost FindValidHost(DependencyObject root)
        {
            var hosts=Walk(root).OfType<HwndHost>().Where(x=>x.GetType().FullName==HostType&&x.IsVisible).ToArray();
            return hosts.Length==1&&hosts[0].Handle!=IntPtr.Zero&&StripNative.IsWindow(hosts[0].Handle)?hosts[0]:null;
        }

        internal bool IsIntact()
        {
            return grid.IsLoaded&&grid.IsVisible&&ReferenceEquals(VisualTreeHelper.GetParent(grid),pane)
                && grid.RowDefinitions.Count==assignedSpan&&ReferenceEquals(grid.RowDefinitions[0],headerRow)
                && ReferenceEquals(grid.RowDefinitions[assignedDocRow],documentRow)
                && (!HasTop||ReferenceEquals(grid.RowDefinitions[1],topRow))
                && (!HasBottom||ReferenceEquals(grid.RowDefinitions[assignedDocRow+1],bottomRow))
                && grid.Children.Count==3+views.Length&&grid.Children.Contains(header)
                && grid.Children.Contains(background)&&grid.Children.Contains(document)
                && views.All(v=>grid.Children.Contains(v)&&Grid.GetRow(v)==(v.AtTop?1:assignedDocRow+1))
                && Grid.GetRow(document)==assignedDocRow&&Grid.GetRowSpan(background)==assignedSpan
                && Grid.GetRow(header)==0&&Grid.GetRowSpan(header)==1;
        }

        internal bool GeometrySeparated(IntPtr owner)
        {
            var host=FindValidHost(document);
            if(host==null||!TryRectangle(owner,out var native))return false;
            var tabs=header.PointToScreen(new Point(0,header.ActualHeight));
            var docTop=document.PointToScreen(new Point(0,0));
            var docBottom=document.PointToScreen(new Point(0,document.ActualHeight));
            var hostTop=host.PointToScreen(new Point(0,0));
            var hostBottom=host.PointToScreen(new Point(0,host.ActualHeight));
            foreach(var v in views)
            {
                if(!v.IsLoaded||!v.IsVisible||v.ActualHeight<v.StripHeight-1)return false;
                var a=v.PointToScreen(new Point(0,0));var b=v.PointToScreen(new Point(v.ActualWidth,v.ActualHeight));
                bool separated=v.AtTop
                    ?StripGeometryGuard.IsSeparated(a.X,a.Y,b.X,b.Y,tabs.Y,docTop.Y,hostTop.Y,native.Left,native.Top,native.Right,native.Bottom)
                    :StripGeometryGuard.IsSeparatedBottom(a.X,a.Y,b.X,b.Y,tabs.Y,docBottom.Y,hostBottom.Y,native.Left,native.Top,native.Right,native.Bottom);
                if(!separated)return false;
            }
            return true;
        }

        internal bool OwnsPopup(IntPtr hwnd)=>hwnd!=IntPtr.Zero&&views.Any(v=>v.OwnsPopup(hwnd));
        internal bool OwnsInput(System.Windows.DependencyObject source)=>views.Any(v=>v.OwnsAdaptiveInput(source));
        internal void SetActive(bool active)
        {
            foreach(var v in views)v.SetAdaptiveActive(active);
        }
        internal void Pulse(){foreach(var v in views)v.Pulse();}

        internal bool Detach()
        {
            bool ok=true;
            void Attempt(Action action)
            {
                try{action();}catch(Exception ex){ok=false;StripLocal.Log("ADAPTIVE rollback failed: "+ex.GetType().Name);}
            }
            void Restore(DependencyObject target,DependencyProperty property,object old,int expected)
            {
                if(!Equals(target.ReadLocalValue(property),expected)){ok=false;return;}
                if(old==DependencyProperty.UnsetValue)target.ClearValue(property);else target.SetValue(property,old);
            }
            foreach(var v in views)
            {
                Attempt(()=>v.Dispose());
                Attempt(()=>{if(grid.Children.Contains(v))grid.Children.Remove(v);});
            }
            // Only remove rows we own, never Revit's rows; restore only our own values.
            Attempt(()=>{if(grid.RowDefinitions.Contains(bottomRow))grid.RowDefinitions.Remove(bottomRow);});
            Attempt(()=>{if(grid.RowDefinitions.Contains(topRow))grid.RowDefinitions.Remove(topRow);});
            Attempt(()=>{if(changedRow&&grid.Children.Contains(document))Restore(document,Grid.RowProperty,originalRow,assignedDocRow);});
            Attempt(()=>{if(changedSpan&&grid.Children.Contains(background))Restore(background,Grid.RowSpanProperty,originalSpan,assignedSpan);});
            views=Array.Empty<StripView>();
            return ok;
        }
    }
}
