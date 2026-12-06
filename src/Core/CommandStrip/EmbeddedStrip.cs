using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.UI;
using Grid=System.Windows.Controls.Grid;
using Point=System.Windows.Point;

namespace VKiPT.Utilities
{
    // Experimental, exact-layout-gated. No Revit internals invoked, no existing
    // visual removed/reparented, no native window moved or subclassed.
    internal sealed class EmbeddedStrip : IDisposable
    {
        private const string PaneType="Xceed.Wpf.AvalonDock.Controls.LayoutDocumentPaneControl";
        private const string HostType="UIFramework.MFCMDIFrameHost";
        private readonly Grid grid;
        private readonly FrameworkElement pane, header, background, document;
        private readonly RowDefinition headerRow, documentRow;
        private readonly RowDefinition topRow=new RowDefinition{Height=GridLength.Auto}, bottomRow=new RowDefinition{Height=GridLength.Auto};
        private readonly object originalRow, originalSpan;
        private readonly StripView[] views;
        private readonly Stopwatch settle=Stopwatch.StartNew();
        private bool disposed, changedRow, changedSpan;
        private readonly Dictionary<StripView,string> lastGeometry=new Dictionary<StripView,string>();
        private int assignedDocRow, assignedSpan;
        private bool HasTop=>views.Any(v=>v.AtTop);
        private bool HasBottom=>views.Any(v=>!v.AtTop);

        private EmbeddedStrip(Grid grid,FrameworkElement pane,FrameworkElement header,
            FrameworkElement background,FrameworkElement document,StripView[] contents)
        {
            this.grid=grid;this.pane=pane;this.header=header;this.background=background;this.document=document;
            headerRow=grid.RowDefinitions[0];documentRow=grid.RowDefinitions[1];
            originalRow=ReadRestorable(document,Grid.RowProperty);
            originalSpan=ReadRestorable(background,Grid.RowSpanProperty);
            views=contents;
            foreach(var v in views)v.LayoutChanged+=()=>settle.Restart();
        }

        internal static EmbeddedStrip Attach(UIApplication ui, StripView content)=>Attach(ui,new[]{content});
        internal static EmbeddedStrip Attach(UIApplication ui, StripView[] contents)
        {
            if(contents==null||contents.Length<1||contents.Length>2||contents.Any(v=>v==null)||contents.Select(v=>v.AtTop).Distinct().Count()!=contents.Length)
                throw new ArgumentException("Ожидалась одна лента на каждую сторону.",nameof(contents));
            if(ui.Application.VersionNumber!="2024" || ui.Application.VersionBuild!="20241105_1515(x64)")
            {
                // Some Revit API builds return the numeric build instead of timestamp.
                // Fail closed on unknown build; only the inspected 24.3.10.22 build is allowed.
                if(ui.Application.VersionNumber!="2024" || ui.Application.VersionBuild!="24.3.10.22")
                    throw new InvalidOperationException("Встроенный эксперимент доступен только на проверяемой сборке Revit 2024.3.1.");
            }
            if(ui.ActiveUIDocument==null)throw new InvalidOperationException("Откройте тестовый проект.");
            var root=HwndSource.FromHwnd(ui.MainWindowHandle)?.RootVisual as FrameworkElement;
            if(root==null || root.GetType().FullName!="UIFramework.MainWindow" || !root.Dispatcher.CheckAccess())
                throw new InvalidOperationException("Главное WPF-окно не найдено.");
            var candidates=Walk(root).OfType<FrameworkElement>()
                .Where(x=>x.GetType().FullName==PaneType&&x.IsLoaded&&x.IsVisible&&x.ActualWidth>300&&x.ActualHeight>200).ToArray();
            if(candidates.Length!=1)throw new InvalidOperationException("Нужна одна видимая группа вкладок видов.");
            var pane=candidates[0];
            if(VisualTreeHelper.GetChildrenCount(pane)!=1 || !(VisualTreeHelper.GetChild(pane,0) is Grid grid)
                || grid.GetType()!=typeof(Grid)||grid.RowDefinitions.Count!=2||grid.ColumnDefinitions.Count!=0
                || !grid.RowDefinitions[0].Height.IsAuto||!grid.RowDefinitions[1].Height.IsStar||grid.Children.Count!=3)
                throw new InvalidOperationException("Компоновка отличается от диагностического снимка.");
            var children=grid.Children.OfType<FrameworkElement>().ToArray();
            var header=children.SingleOrDefault(x=>x is Grid&&Grid.GetRow(x)==0&&Grid.GetRowSpan(x)==1);
            var background=children.SingleOrDefault(x=>x is Border&&Grid.GetRow(x)==0&&Grid.GetRowSpan(x)==2);
            var document=children.SingleOrDefault(x=>x is Border&&Grid.GetRow(x)==1&&Grid.GetRowSpan(x)==1);
            if(header==null||background==null||document==null||children.Any(x=>Grid.GetColumn(x)!=0||Grid.GetColumnSpan(x)!=1)
                || FindValidHost(document)==null)
                throw new InvalidOperationException("Контейнер документа или действительный MFC HWND не найден.");
            var session=new EmbeddedStrip(grid,pane,header,background,document,contents);
            try
            {
                // One owner controls both inserted rows. Never attach a second
                // independent host to an already modified Revit grid.
                if(session.HasTop)grid.RowDefinitions.Insert(1,session.topRow);
                if(session.HasBottom)grid.RowDefinitions.Add(session.bottomRow);
                session.assignedDocRow=session.HasTop?2:1;
                session.assignedSpan=2+contents.Length;
                Grid.SetRow(document,session.assignedDocRow);
                session.changedRow=true;
                Grid.SetRowSpan(background,session.assignedSpan);
                session.changedSpan=true;
                foreach(var v in contents)
                {
                    v.UseHostBackground(header);
                    Grid.SetRow(v,v.AtTop?1:session.assignedDocRow+1);
                    grid.Children.Add(v);
                }
                session.settle.Restart();
                StripLocal.Log("EMBED attach: verified two-row document pane; top="+session.HasTop+"; bottom="+session.HasBottom);
                return session;
            }
            catch {session.Dispose();throw;}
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
        private bool IsIntact()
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
        internal bool Check(UIApplication ui)
        {
            if(disposed)return false;
            if(StripNative.IsIconic(ui.MainWindowHandle))
            {
                foreach(var v in views)v.CloseMenu();
                settle.Restart();
                return true;
            }
            if(ui.ActiveUIDocument==null||!IsIntact())
            {StripLocal.Log("EMBED detach requested: no document or layout changed");return false;}
            foreach(var v in views){v.UseHostBackground(header);v.Pulse();}
            if(settle.ElapsedMilliseconds<800)return true;
            var host=FindValidHost(document);
            if(host==null||views.Any(v=>!v.IsLoaded||!v.IsVisible||v.ActualHeight<v.StripHeight-1))
            {StripLocal.Log("EMBED validation failed: host or strip size");return false;}
            var hwnd=host.Handle;
            StripNative.GetWindowThreadProcessId(hwnd,out var hostPid);
            StripNative.GetWindowThreadProcessId(ui.MainWindowHandle,out var mainPid);
            if(hostPid==0||hostPid!=mainPid||!StripNative.GetWindowRect(hwnd,out var native)
                ||native.Right<=native.Left||native.Bottom<=native.Top)
            {StripLocal.Log("EMBED validation failed: native host rectangle unavailable");return false;}
            var tabs=header.PointToScreen(new Point(0,header.ActualHeight));
            var documentTop=document.PointToScreen(new Point(0,0));
            var hostTop=host.PointToScreen(new Point(0,0));
            var documentBottom=document.PointToScreen(new Point(0,document.ActualHeight));
            var hostBottom=host.PointToScreen(new Point(0,host.ActualHeight));
            foreach(var v in views)
            {
                var a=v.PointToScreen(new Point(0,0));
                var b=v.PointToScreen(new Point(v.ActualWidth,v.ActualHeight));
                string geometry=$"strip={a.X:0},{a.Y:0},{b.X:0},{b.Y:0} host=0x{hwnd.ToInt64():X} native={native.Left},{native.Top},{native.Right},{native.Bottom}";
                if(!lastGeometry.TryGetValue(v,out var previous)||previous!=geometry)
                {StripLocal.Log("EMBED geometry "+geometry);lastGeometry[v]=geometry;}
                bool separated=v.AtTop
                    ?StripGeometryGuard.IsSeparated(a.X,a.Y,b.X,b.Y,tabs.Y,documentTop.Y,hostTop.Y,native.Left,native.Top,native.Right,native.Bottom)
                    :StripGeometryGuard.IsSeparatedBottom(a.X,a.Y,b.X,b.Y,tabs.Y,documentBottom.Y,hostBottom.Y,native.Left,native.Top,native.Right,native.Bottom);
                if(!separated)
                {StripLocal.Log("EMBED validation failed: strip overlaps native host or tabs");return false;}
            }
            return true;
        }

        private static void Restore(DependencyObject target,DependencyProperty property,object old,int expected)
        {
            if(!Equals(target.ReadLocalValue(property),expected))
            {StripLocal.Log("EMBED restore skipped: property changed externally "+property.Name);return;}
            if(old==DependencyProperty.UnsetValue)target.ClearValue(property);
            else target.SetValue(property,old);
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            // Each undo is independent so failure in one cannot prevent the others.
            foreach(var v in views)
            {
                Attempt("dispose view",()=>v.Dispose());
                Attempt("remove view",()=>{if(grid.Children.Contains(v))grid.Children.Remove(v);});
            }
            Attempt("remove bottom row",()=>{if(grid.RowDefinitions.Contains(bottomRow))grid.RowDefinitions.Remove(bottomRow);});
            Attempt("remove top row",()=>{if(grid.RowDefinitions.Contains(topRow))grid.RowDefinitions.Remove(topRow);});
            Attempt("restore document row",()=>{if(changedRow&&grid.Children.Contains(document))Restore(document,Grid.RowProperty,originalRow,assignedDocRow);});
            Attempt("restore background span",()=>{if(changedSpan&&grid.Children.Contains(background))Restore(background,Grid.RowSpanProperty,originalSpan,assignedSpan);});
            StripLocal.Log("EMBED detached; rollback attempted");
        }
        private static void Attempt(string label,Action action)
        {try{action();}catch(Exception ex){StripLocal.Log("EMBED rollback "+label+" failed: "+ex);}}
    }
}
