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
    // Unsupported internal WPF layout, exact build/structure allowlist. Never move or reparent a native HWND.
    internal sealed class AdaptivePaneHost
    {
        internal const string PaneType="Xceed.Wpf.AvalonDock.Controls.LayoutDocumentPaneControl";
        private const string HostType="UIFramework.MFCMDIFrameHost";
        private readonly Grid grid;
        private readonly FrameworkElement pane,header,background,document;
        private HwndHost nativeHost;
        private IntPtr nativeHandle;
        private readonly RowDefinition headerRow,documentRow;
        private readonly RowDefinition topRow=new RowDefinition{Height=GridLength.Auto}, bottomRow=new RowDefinition{Height=GridLength.Auto};
        private readonly object originalRow,originalSpan;
        private StripView[] views=Array.Empty<StripView>();
        private bool changedRow,changedSpan;
        private int assignedDocRow,assignedSpan;
        internal FrameworkElement Pane=>pane;
        internal bool IsPresented=>views.Length>0&&views.All(v=>v.IsLoaded&&v.IsVisible);
        internal bool IsReady=>IsPresented&&views.All(v=>v.IsDispatchReady);
        internal double Width=>pane.ActualWidth;
        internal string HostStamp=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(nativeHost)+":"+nativeHandle;
        internal string OuterLayoutStamp()
        {
            // Outer pane bounds do not include the resize of its content caused by the strip.
            var a=pane.PointToScreen(new Point(0,0));
            var b=pane.PointToScreen(new Point(pane.ActualWidth,pane.ActualHeight));
            return Math.Round(a.X)+","+Math.Round(a.Y)+","+Math.Round(b.X)+","+Math.Round(b.Y);
        }
        private bool HasTop=>views.Any(v=>v.AtTop);
        private bool HasBottom=>views.Any(v=>!v.AtTop);

        private AdaptivePaneHost(Grid grid,FrameworkElement pane,FrameworkElement header,FrameworkElement background,FrameworkElement document,HwndHost host)
        {
            this.grid=grid;this.pane=pane;this.header=header;this.background=background;this.document=document;
            nativeHost=host;nativeHandle=host.Handle;
            headerRow=grid.RowDefinitions[0];documentRow=grid.RowDefinitions[1];
            originalRow=ReadRestorable(document,Grid.RowProperty);
            originalSpan=ReadRestorable(background,Grid.RowSpanProperty);
        }

        internal static bool TryFindPanes(FrameworkElement root,out FrameworkElement[] panes)
        {
            bool complete=AdaptiveLayoutPolicy.TryCollect<DependencyObject>(root,
                x=>x is FrameworkElement f&&f.GetType().FullName==PaneType&&f.IsLoaded&&f.IsVisible,
                x=>!ReferenceEquals(x,root)&&(x.GetType().FullName==PaneType||Irrelevant(x)),Children,12000,out var nodes);
            panes=nodes.OfType<FrameworkElement>().ToArray();
            return complete;
        }

        // Read only: a floating document may use a different template than
        // the main tab pane. Never add rows to that unknown template.
        internal static bool TryFloatingBounds(FrameworkElement root,IntPtr hwnd,
            IReadOnlyList<StripScreenRect> viewRects,out StripScreenRect bounds)
        {
            bounds=default(StripScreenRect);
            if(root==null||!root.IsLoaded||!root.IsVisible||!root.Dispatcher.CheckAccess()||
               !StripNative.GetWindowRect(hwnd,out var outer))return false;
            var exact=AdaptiveLayoutPolicy.FloatingRootType(root.GetType().FullName);
            if(!TryFindHosts(root,out var hosts))return false;
            if(hosts.Length>1)return false;
            StripScreenRect native=default(StripScreenRect);
            if(hosts.Length==1)
            {
                var h=hosts[0];
                if(h.Handle==IntPtr.Zero||!StripNative.IsWindow(h.Handle)||!AdaptiveNativeGuard.RootedIn(h.Handle,hwnd)||
                   StripNative.GetWindowThreadProcessId(h.Handle,out uint hp)!=StripNative.GetWindowThreadProcessId(hwnd,out uint wp)||hp!=wp||
                   !ReferenceEquals(PresentationSource.FromVisual(root),PresentationSource.FromVisual(h))||
                   !StripNative.GetWindowRect(h.Handle,out var r))return false;
                native=new StripScreenRect(r.Left,r.Top,r.Right,r.Bottom);
            }
            // An unknown WPF root requires a real Revit document host
            // on the same thread. An exact
            // AvalonDock document root can also be independently owned.
            if(!exact&&!native.Valid)return false;
            return AdaptiveLayoutPolicy.TryFloatingBounds(new StripScreenRect(outer.Left,outer.Top,outer.Right,outer.Bottom),
                native,exact,viewRects,out bounds);
        }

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
            if(header==null||background==null||document==null||children.Any(x=>Grid.GetColumn(x)!=0||Grid.GetColumnSpan(x)!=1))return null;
            var host=FindValidHost(document);
            return host==null?null:new AdaptivePaneHost(grid,pane,header,background,document,host);
        }

        internal bool HasOriginalNativeHost(IntPtr owner)
        {
            var current=FindValidHost(document);
            return ReferenceEquals(current,nativeHost)&&current.Handle==nativeHandle&&AdaptiveNativeGuard.RootedIn(nativeHandle,owner);
        }

        // A tab switch or re-docking may replace the native content inside
        // the SAME reserved document row. Only update our reference, never
        // move the new HwndHost or edit its layout.
        internal bool TryRebindNativeHost(IntPtr owner)
        {
            if(!IsIntact())return false;
            var current=FindValidHost(document);
            if(current==null||!AdaptiveNativeGuard.RootedIn(current.Handle,owner)||
               !ReferenceEquals(PresentationSource.FromVisual(pane),PresentationSource.FromVisual(current)))return false;
            uint thread=StripNative.GetWindowThreadProcessId(owner,out uint pid);
            if(thread==0||pid==0||StripNative.GetWindowThreadProcessId(current.Handle,out uint hostPid)!=thread||hostPid!=pid)return false;
            var oldHost=nativeHost;var oldHandle=nativeHandle;
            nativeHost=current;nativeHandle=current.Handle;
            if(TryRectangle(owner,out _))return true;
            nativeHost=oldHost;nativeHandle=oldHandle;return false;
        }

        internal bool TryRectangle(IntPtr owner,out StripScreenRect rect)
        {
            rect=default(StripScreenRect);
            if(!pane.IsLoaded||!pane.IsVisible||pane.ActualWidth<300||pane.ActualHeight<160)return false;
            var host=FindValidHost(document);
            if(!ReferenceEquals(host,nativeHost)||host.Handle!=nativeHandle||!ReferenceEquals(PresentationSource.FromVisual(pane),PresentationSource.FromVisual(host)))return false;
            StripNative.GetWindowThreadProcessId(owner,out var ownerPid);
            StripNative.GetWindowThreadProcessId(host.Handle,out var hostPid);
            if(ownerPid==0||hostPid!=ownerPid||!AdaptiveNativeGuard.RootedIn(host.Handle,owner)||!StripNative.GetWindowRect(host.Handle,out var r)||
                !StripNative.GetWindowRect(owner,out var main))return false;
            rect=new StripScreenRect(r.Left,r.Top,r.Right,r.Bottom);
            return rect.Valid&&r.Left>=main.Left&&r.Top>=main.Top&&r.Right<=main.Right&&r.Bottom<=main.Bottom;
        }

        internal void Prepare(StripView[] contents)
        {
            views=contents??Array.Empty<StripView>();
            if(views.Length<1||views.Length>2||views.Any(v=>v==null)||
               views.Select(v=>v.AtTop).Distinct().Count()!=views.Length)throw new InvalidOperationException("Invalid strip sections.");
            // Build menus and styles before touching the document's grid.
            foreach(var v in views)v.UseHostBackground(header);
            assignedDocRow=HasTop?2:1;
            assignedSpan=2+views.Length;
        }

        internal bool CanAttach(IntPtr owner)
        {
            var current=Inspect(pane);
            return current!=null&&ReferenceEquals(current.grid,grid)&&ReferenceEquals(current.document,document)
                &&ReferenceEquals(current.header,header)&&ReferenceEquals(current.background,background)
                &&ReferenceEquals(current.nativeHost,nativeHost)&&current.nativeHandle==nativeHandle
                &&ReferenceEquals(current.headerRow,headerRow)&&ReferenceEquals(current.documentRow,documentRow)
                &&Equals(document.ReadLocalValue(Grid.RowProperty),originalRow)
                &&Equals(background.ReadLocalValue(Grid.RowSpanProperty),originalSpan)
                &&document.ActualHeight>=views.Sum(v=>v.StripHeight)+160&&TryRectangle(owner,out _);
        }

        internal void Attach()
        {
            if(HasTop)grid.RowDefinitions.Insert(1,topRow);
            if(HasBottom)grid.RowDefinitions.Add(bottomRow);
            changedRow=true;Grid.SetRow(document,assignedDocRow);
            changedSpan=true;Grid.SetRowSpan(background,assignedSpan);
            foreach(var v in views)
            {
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
        private static bool Irrelevant(DependencyObject node)
        {
            // Menus, browser lists and ribbon item templates cannot contain a
            // Revit document pane. Do not traverse them at every idle sample.
            return node is UIElement element&&!element.IsVisible||
                node is StripView||node is HwndHost||node is TreeView||node is ListBox||
                node is DataGrid||node is Menu||node is ToolBar||
                (node.GetType().FullName??"").StartsWith("Autodesk.Windows.Ribbon",StringComparison.Ordinal);
        }
        private static IEnumerable<DependencyObject> Children(DependencyObject node)
        {
            if(!(node is Visual)&&!(node is System.Windows.Media.Media3D.Visual3D))yield break;
            int count=VisualTreeHelper.GetChildrenCount(node);
            for(int i=0;i<count;i++)yield return VisualTreeHelper.GetChild(node,i);
        }
        private static bool TryFindHosts(DependencyObject root,out HwndHost[] hosts)
        {
            bool complete=AdaptiveLayoutPolicy.TryCollect(root,
                x=>x is HwndHost h&&h.IsVisible&&h.GetType().FullName==HostType,
                x=>!ReferenceEquals(x,root)&&Irrelevant(x),Children,6000,out var nodes);
            hosts=nodes.OfType<HwndHost>().ToArray();
            return complete;
        }
        private static HwndHost FindValidHost(DependencyObject root)
        {
            if(!TryFindHosts(root,out var hosts))return null;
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

        internal bool OwnsPopup(IntPtr hwnd)=>hwnd!=IntPtr.Zero&&views.Any(v=>v!=null&&v.OwnsPopup(hwnd));
        internal bool OwnsHeaderInput(DependencyObject source) =>
            source is Visual&&(ReferenceEquals(header,source)||header.IsAncestorOf(source));
        internal void CloseMenus(){foreach(var v in views)v.CloseMenu();}
        internal bool OwnsInput(System.Windows.DependencyObject source)=>views.Any(v=>v!=null&&v.OwnsAdaptiveInput(source));
        internal bool OwnsPointer(int x,int y)=>views.Any(v=>v!=null&&v.OwnsPointer(x,y));
        internal void SetActive(bool active)
        {
            foreach(var v in views)v.SetAdaptiveActive(active);
        }
        internal bool RefreshDensity()
        {
            if(!IsIntact()||views.Length==0)return false;
            double availableHeight=document.ActualHeight+views.Sum(v=>v.StripHeight);
            bool compact=availableHeight<225||AdaptiveLayoutPolicy.Compact(Width,views[0].AdaptiveCompact);
            bool changed=false;
            foreach(var v in views)changed|=v.SetAdaptiveCompact(compact);
            return changed;
        }
        internal void Pulse(){foreach(var v in views)v.Pulse();}

        internal bool Detach()
        {
            bool ok=true;
            // A re-dock can discard the entire old layout tree. In that case
            // remove our controls/rows but never edit a native child Revit
            // already moved elsewhere.
            bool retired=!grid.IsLoaded&&PresentationSource.FromVisual(grid)==null;
            void Attempt(Action action)
            {
                try{action();}catch(Exception ex){ok=false;StripLocal.Log("ADAPTIVE rollback failed: "+ex.GetType().Name);}
            }
            void Restore(DependencyObject target,DependencyProperty property,object old,int expected)
            {
                object current=target.ReadLocalValue(property);
                if(Equals(current,old))return;
                if(!Equals(current,expected)){if(!retired)ok=false;return;}
                if(old==DependencyProperty.UnsetValue)target.ClearValue(property);else target.SetValue(property,old);
            }
            foreach(var v in views)
            {
                if(v==null)continue;
                Attempt(()=>v.Dispose());
                Attempt(()=>{if(grid.Children.Contains(v))grid.Children.Remove(v);});
            }
            // Restore only the original properties we actually changed, then remove only our rows.
            // Never move or try to reconstruct a native child or a replaced Revit grid.
            Attempt(()=>{if(changedRow){if(grid.Children.Contains(document))Restore(document,Grid.RowProperty,originalRow,assignedDocRow);else if(!retired)ok=false;}});
            Attempt(()=>{if(changedSpan){if(grid.Children.Contains(background))Restore(background,Grid.RowSpanProperty,originalSpan,assignedSpan);else if(!retired)ok=false;}});
            Attempt(()=>{if(grid.RowDefinitions.Contains(bottomRow))grid.RowDefinitions.Remove(bottomRow);});
            Attempt(()=>{if(grid.RowDefinitions.Contains(topRow))grid.RowDefinitions.Remove(topRow);});
            views=Array.Empty<StripView>();
            return ok;
        }
    }
}
