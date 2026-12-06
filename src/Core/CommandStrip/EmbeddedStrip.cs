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
        private readonly RowDefinition stripRow=new RowDefinition{Height=GridLength.Auto};
        private readonly object originalRow, originalSpan;
        private readonly StripView view;
        private readonly Stopwatch settle=Stopwatch.StartNew();
        private bool disposed, changedRow, changedSpan, addedRow, addedView;
        private string lastGeometry="";
        private bool placedTop;
        private int assignedDocRow;
        internal bool CloseRequested {get;private set;}

        private EmbeddedStrip(Grid grid,FrameworkElement pane,FrameworkElement header,
            FrameworkElement background,FrameworkElement document,StripView content)
        {
            this.grid=grid;this.pane=pane;this.header=header;this.background=background;this.document=document;
            headerRow=grid.RowDefinitions[0];documentRow=grid.RowDefinitions[1];
            originalRow=ReadRestorable(document,Grid.RowProperty);
            originalSpan=ReadRestorable(background,Grid.RowSpanProperty);
            view=content;
            view.CloseRequested+=()=>CloseRequested=true;
            view.LayoutChanged+=()=>settle.Restart();
        }

        internal static EmbeddedStrip Attach(UIApplication ui, StripView content)
        {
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
            var session=new EmbeddedStrip(grid,pane,header,background,document,content);
            try
            {
                // Only change two attached layout properties, retaining their original
                // local values (including UnsetValue for template-provided values).
                session.placedTop=content.AtTop;
                grid.RowDefinitions.Insert(session.placedTop?1:2,session.stripRow);
                session.addedRow=true;
                session.assignedDocRow=session.placedTop?2:1;
                Grid.SetRow(document,session.assignedDocRow);
                session.changedRow=true;
                Grid.SetRowSpan(background,3);
                session.changedSpan=true;
                Grid.SetRow(session.view,session.placedTop?1:2);
                grid.Children.Add(session.view);
                session.addedView=true;
                session.settle.Restart();
                StripLocal.Log("EMBED attach: verified two-row document pane; row inserted; top="+session.placedTop+"; density="+session.view.StripHeight);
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
                && grid.RowDefinitions.Count==3&&ReferenceEquals(grid.RowDefinitions[0],headerRow)
                && ReferenceEquals(grid.RowDefinitions[placedTop?1:2],stripRow)&&ReferenceEquals(grid.RowDefinitions[placedTop?2:1],documentRow)
                && grid.Children.Count==4&&grid.Children.Contains(view)&&grid.Children.Contains(header)
                && grid.Children.Contains(background)&&grid.Children.Contains(document)
                && Grid.GetRow(view)==(placedTop?1:2)&&Grid.GetRow(document)==assignedDocRow&&Grid.GetRowSpan(background)==3
                && Grid.GetRow(header)==0&&Grid.GetRowSpan(header)==1;
        }
        internal bool Check(UIApplication ui)
        {
            if(disposed||CloseRequested)return false;
            if(StripNative.IsIconic(ui.MainWindowHandle)){view.CloseMenu();settle.Restart();return true;}
            if(ui.ActiveUIDocument==null||!IsIntact())
            {StripLocal.Log("EMBED detach requested: no document or layout changed");return false;}
            if(placedTop!=view.AtTop)
            {
                // In Idling only, no visual removal, native reparenting or forced layout.
                grid.RowDefinitions.Remove(stripRow);
                grid.RowDefinitions.Insert(view.AtTop?1:2,stripRow);
                int row=view.AtTop?2:1;
                Grid.SetRow(document,row);
                assignedDocRow=row;
                Grid.SetRow(view,view.AtTop?1:2);
                placedTop=view.AtTop;
                settle.Restart();
                StripLocal.Log("EMBED reposition top="+placedTop);
                return true;
            }
            view.Pulse();
            if(settle.ElapsedMilliseconds<800)return true;
            var host=FindValidHost(document);
            if(host==null||!view.IsLoaded||!view.IsVisible||view.ActualHeight<view.StripHeight-1)
            {StripLocal.Log("EMBED validation failed: host or strip size");return false;}
            // Browser selection need not correspond to an open graphical view.
            // Validate the actual visible native host, not ActiveView identity.
            var hwnd=host.Handle;
            StripNative.GetWindowThreadProcessId(hwnd,out var hostPid);
            StripNative.GetWindowThreadProcessId(ui.MainWindowHandle,out var mainPid);
            if(hostPid==0||hostPid!=mainPid||!StripNative.GetWindowRect(hwnd,out var native)
                ||native.Right<=native.Left||native.Bottom<=native.Top)
            {StripLocal.Log("EMBED validation failed: native host rectangle unavailable");return false;}
            var a=view.PointToScreen(new Point(0,0));
            var b=view.PointToScreen(new Point(view.ActualWidth,view.ActualHeight));
            var tabs=header.PointToScreen(new Point(0,header.ActualHeight));
            var documentTop=document.PointToScreen(new Point(0,0));
            var hostTop=host.PointToScreen(new Point(0,0));
            string geometry=$"strip={a.X:0},{a.Y:0},{b.X:0},{b.Y:0} host=0x{hwnd.ToInt64():X} native={native.Left},{native.Top},{native.Right},{native.Bottom} tabsBottom={tabs.Y:0} documentTop={documentTop.Y:0} hostTop={hostTop.Y:0}";
            if(geometry!=lastGeometry){StripLocal.Log("EMBED geometry "+geometry);lastGeometry=geometry;}
            var documentBottom=document.PointToScreen(new Point(0,document.ActualHeight));
            var hostBottom=host.PointToScreen(new Point(0,host.ActualHeight));
            bool separated=placedTop
                ?StripGeometryGuard.IsSeparated(a.X,a.Y,b.X,b.Y,tabs.Y,documentTop.Y,hostTop.Y,native.Left,native.Top,native.Right,native.Bottom)
                :StripGeometryGuard.IsSeparatedBottom(a.X,a.Y,b.X,b.Y,tabs.Y,documentBottom.Y,hostBottom.Y,native.Left,native.Top,native.Right,native.Bottom);
            if(!separated)
            {StripLocal.Log("EMBED validation failed: strip overlaps native host or tabs");return false;}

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
            Attempt("dispose view",()=>view.Dispose());
            Attempt("remove view",()=>{if(addedView&&grid.Children.Contains(view))grid.Children.Remove(view);});
            Attempt("remove row",()=>{if(addedRow&&grid.RowDefinitions.Contains(stripRow))grid.RowDefinitions.Remove(stripRow);});
            Attempt("restore document row",()=>{if(changedRow&&grid.Children.Contains(document))Restore(document,Grid.RowProperty,originalRow,assignedDocRow);});
            Attempt("restore background span",()=>{if(changedSpan&&grid.Children.Contains(background))Restore(background,Grid.RowSpanProperty,originalSpan,3);});
            StripLocal.Log("EMBED detached; rollback attempted");
        }
        private static void Attempt(string label,Action action)
        {try{action();}catch(Exception ex){StripLocal.Log("EMBED rollback "+label+" failed: "+ex);}}
    }
}
