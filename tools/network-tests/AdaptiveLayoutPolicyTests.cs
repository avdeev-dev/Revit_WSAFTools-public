using System.Linq;
using System;
using VKiPT.Utilities;
using VKiPT.Utilities.Shared;

internal static class AdaptiveLayoutPolicyTests
{
    private sealed class Node
    {
        internal bool Match,Prune;
        internal Node[] Children=Array.Empty<Node>();
    }
    internal static void Run(Action<bool,string> check)
    {
        var wanted=new Node{Match=true};
        var hidden=new Node{Prune=true,Children=Enumerable.Range(0,20000).Select(_=>new Node{Match=true}).ToArray()};
        var root=new Node{Children=new[]{hidden,wanted}};
        check(AdaptiveLayoutPolicy.TryCollect(root,n=>n.Match,n=>n.Prune,n=>n.Children,4,out var found)&&found.SequenceEqual(new[]{wanted}),
            "pane search ignores large irrelevant subtree");
        hidden.Prune=false;
        check(!AdaptiveLayoutPolicy.TryCollect(root,n=>n.Match,n=>n.Prune,n=>n.Children,100,out found)&&found.Length==0,
            "pane budget exhaustion returns incomplete, never partial removal");
        check(AdaptiveLayoutPolicy.UseFallback(false,false)&&AdaptiveLayoutPolicy.UseFallback(false,true)&&
            AdaptiveLayoutPolicy.UseFallback(true,false)&&!AdaptiveLayoutPolicy.UseFallback(true,true),"fault or unfinished native placement retains fallback");
        var oldLog=new[]{
            "2026-12-29T10:25:00 | START command strip; attached=True; Core=4.8.34;",
            "2026-12-29T10:26:05 | ADAPTIVE detach complete: inspection/attachment",
            "2026-12-29T10:26:05 | ADAPTIVE disabled for session: inspection/attachment (InvalidOperationException)",
            "2026-12-29T10:26:05 | STOP",
            "2026-12-29T10:26:05 | ADAPTIVE quarantined; restart required; attached preference disabled"};
        const string oldError="==== 2026-12-29 10:26:05 | v4.8.34 | System.InvalidOperationException: Превышен предел обхода UI. at AdaptivePaneHost.<Walk>";
        check(AdaptiveLayoutPolicy.OldTraversalQuarantine(oldLog,oldError)&&
            !AdaptiveLayoutPolicy.OldTraversalQuarantine(oldLog,oldError.Replace("10:26:05","10:26:04"))&&
            !AdaptiveLayoutPolicy.OldTraversalQuarantine(oldLog.Concat(new[]{"new session"}),oldError),
            "restore attachment preference only after the diagnosed previous clean traversal quarantine");
        check(AdaptiveLayoutPolicy.DefaultAttached("")&&AdaptiveLayoutPolicy.DefaultAttached("1")&&
            !AdaptiveLayoutPolicy.DefaultAttached("0")&&!AdaptiveLayoutPolicy.DefaultAttached("invalid"),"adaptive normal default and explicit recovery opt-out");
        check(AdaptiveLayoutPolicy.TryParseAttachmentMarker("command-strip-attached-123-456.guard",out var pid,out var ticks)&&pid==123&&ticks==456,
            "adaptive recovery marker exact process identity");
        check(!AdaptiveLayoutPolicy.TryParseAttachmentMarker("command-strip-attached-0-456.guard",out _,out _)&&
            !AdaptiveLayoutPolicy.TryParseAttachmentMarker("command-strip-attached-123-0.guard",out _,out _)&&
            !AdaptiveLayoutPolicy.TryParseAttachmentMarker("command-strip-attached-bad.guard",out _,out _),"adaptive malformed recovery markers ignored");
        check(AdaptiveLayoutPolicy.IsStructuralWpfFault("System.Windows.Interop.HwndHost.BuildOrReparentWindow()")&&
            AdaptiveLayoutPolicy.IsStructuralWpfFault("MS.Win32.UnsafeNativeMethods.GetParent(HandleRef)")&&
            AdaptiveLayoutPolicy.IsStructuralWpfFault("System.Windows.FrameworkElement.ChangeLogicalParent")&&
            !AdaptiveLayoutPolicy.IsStructuralWpfFault("VKiPT.Utilities.TagAlignService.Align"),"adaptive critical WPF structural fault classification");
        check(AdaptiveLayoutPolicy.BlockSecondary(false,false,100,100)&&
            !AdaptiveLayoutPolicy.BlockSecondary(true,false,1000,1000)&&
            !AdaptiveLayoutPolicy.BlockSecondary(false,true,1000,1000)&&
            !AdaptiveLayoutPolicy.BlockSecondary(false,false,63,1000),
            "adaptive secondary windows: only significant activatable visible surfaces block");
        const string helper="WindowsForms10.Window.8.app.0.11a364a_r211_ad1";
        check(AdaptiveLayoutPolicy.IgnoreInactiveWinForms(helper,true,false,true),"confirmed inactive ordinary WinForms helper does not block");
        check(!AdaptiveLayoutPolicy.IgnoreInactiveWinForms(helper,false,false,true)&&
            !AdaptiveLayoutPolicy.IgnoreInactiveWinForms(helper,true,true,true)&&
            !AdaptiveLayoutPolicy.IgnoreInactiveWinForms(helper,true,false,false),"auxiliary cross-thread, active input and unknown child tree remain blocked");
        check(!AdaptiveLayoutPolicy.IgnoreInactiveWinForms("HwndWrapper[Revit.exe]",true,false,true)&&
            !AdaptiveLayoutPolicy.IgnoreInactiveWinForms("Afx:00000000",true,false,true)&&
            !AdaptiveLayoutPolicy.IgnoreInactiveWinForms("#32770",true,false,true)&&
            !AdaptiveLayoutPolicy.IgnoreInactiveWinForms(null,true,false,true),"floating WPF, native, modal and unreadable classes remain blocked");
        check(AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("WindowsForms10.EDIT.app.0.123")&&
            AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("WindowsForms10.Window.8.app.0.123")&&
            AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("SysListView32")&&
            AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("ComboBox"),"ordinary auxiliary child class recognition");
        check(!AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("MDIClient")&&
            !AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("WindowsForms10.MDICLIENT.app.0.123")&&
            !AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("HwndWrapper[Revit.exe]")&&
            !AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("Afx:00000000")&&
            !AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("UnknownCustomCanvas")&&
            !AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild("WindowsForms10.Window.CustomCanvas.app.0.123")&&
            !AdaptiveLayoutPolicy.OrdinaryAuxiliaryChild(null),"native document hosts, unknown and unreadable descendants excluded");
        var left=new StripScreenRect(-1200,100,-600,900);
        var right=new StripScreenRect(-600,100,0,900);
        var bottom=new StripScreenRect(0,500,600,900);
        var top=new StripScreenRect(0,100,600,500);
        check(AdaptiveLayoutPolicy.Supported("2024","20241105_1515(x64)")&&
            AdaptiveLayoutPolicy.Supported("2024","24.3.10.22")&&!AdaptiveLayoutPolicy.Supported("2025","24.3.10.22")&&
            !AdaptiveLayoutPolicy.Supported("2024","unknown"),"adaptive exact build allowlist");
        check(AdaptiveLayoutPolicy.TryActive(left,new[]{left},out var i)&&i==0,"adaptive one pane");
        check(AdaptiveLayoutPolicy.TryActive(right,new[]{left,right},out i)&&i==1,"adaptive two panes negative desktop coordinates");
        check(AdaptiveLayoutPolicy.TryActive(bottom,new[]{right,top,bottom},out i)&&i==2,"adaptive three panes");
        check(!AdaptiveLayoutPolicy.TryActive(new StripScreenRect(-1200,100,0,900),new[]{left,right},out i)&&i==-1,"adaptive reject view spanning two panes");
        check(!AdaptiveLayoutPolicy.TryActive(left,new[]{left,left},out _),"adaptive reject overlapping panes");
        check(!AdaptiveLayoutPolicy.TryActive(new StripScreenRect(1000,100,1600,900),new[]{left,right},out _),"adaptive reject floating view");
        check(!AdaptiveLayoutPolicy.ValidLayout(new[]{default(StripScreenRect)})&&
            !AdaptiveLayoutPolicy.ValidLayout(new StripScreenRect[7]),"adaptive bounded valid layout");
        check(!AdaptiveLayoutPolicy.Compact(1000,false)&&AdaptiveLayoutPolicy.Compact(500,false)&&
            !AdaptiveLayoutPolicy.Compact(1000,true)&&AdaptiveLayoutPolicy.Compact(800,true)&&
            !AdaptiveLayoutPolicy.Compact(800,false)&&AdaptiveLayoutPolicy.Compact(700,false),
            "adaptive density restores full labels after pane expands; resize hysteresis");
        check(AdaptiveLayoutPolicy.Compact(double.NaN,true)&&!AdaptiveLayoutPolicy.Compact(0,false)&&
            AdaptiveLayoutPolicy.Compact(739,false)&&!AdaptiveLayoutPolicy.Compact(860,true),
            "adaptive density invalid measurement retains mode and threshold boundaries");
        check(AdaptiveLayoutPolicy.ShouldTrackTabDrag("Xceed.Wpf.AvalonDock.Controls.LayoutDocumentTabItem",true)&&
            !AdaptiveLayoutPolicy.ShouldTrackTabDrag("Xceed.Wpf.AvalonDock.Controls.LayoutDocumentTabItem",false)&&
            !AdaptiveLayoutPolicy.ShouldTrackTabDrag("Xceed.Wpf.AvalonDock.Controls.LayoutAnchorableTabItem",true),
            "only drag of an actual owned document tab is protected");
        check(AdaptiveLayoutPolicy.ShouldProtectSplitter("Xceed.Wpf.AvalonDock.Controls.LayoutGridResizerControl","Xceed.Wpf.AvalonDock.Controls.LayoutDocumentPaneGroupControl",true)&&
            !AdaptiveLayoutPolicy.ShouldProtectSplitter("System.Windows.Controls.GridSplitter","Xceed.Wpf.AvalonDock.Controls.LayoutDocumentPaneGroupControl",true)&&
            !AdaptiveLayoutPolicy.ShouldProtectSplitter("Xceed.Wpf.AvalonDock.Controls.LayoutGridResizerControl","Xceed.Wpf.AvalonDock.Controls.LayoutPanelControl",false)&&
            !AdaptiveLayoutPolicy.IsDrag(100,100,102,102,5)&&AdaptiveLayoutPolicy.IsDrag(100,100,105,100,5),
            "ordinary menus and unrelated splitters never detach rows");
        var cleanDock=new[]{
            "START command strip; attached=True; Core=4.8.29; Revit=2024",
            "ADAPTIVE detach complete: native document host identity changed",
            "ADAPTIVE disabled for session: native document host identity changed",
            "STOP","ADAPTIVE quarantined; restart required; attached preference disabled"};
        check(AdaptiveLayoutPolicy.OldHostQuarantine(cleanDock),"restore attached preference after verified 4.8.29 false quarantine");
        check(!AdaptiveLayoutPolicy.OldHostQuarantine(cleanDock.Concat(new[]{"START command strip; attached=False; Core=4.8.29; Revit=2024"}))&&
            !AdaptiveLayoutPolicy.OldHostQuarantine(cleanDock.Concat(new[]{"ADAPTIVE disabled for session: rollback incomplete"}))&&
            !AdaptiveLayoutPolicy.OldHostQuarantine(cleanDock.Skip(1))&&
            !AdaptiveLayoutPolicy.OldHostQuarantine(cleanDock.Where(s=>!s.Contains("detach complete"))),
            "do not override later opt-out, unrelated faults or incomplete evidence");
        check(AdaptiveLayoutPolicy.HoverEnabled("")&&AdaptiveLayoutPolicy.HoverEnabled("1")&&!AdaptiveLayoutPolicy.HoverEnabled("0"),"hover defaults on, explicit opt out");
        check(CommandStripIdlePolicy.Deadline(1000,1000)==4000&&CommandStripIdlePolicy.NeedsIdle(1000,4000,1000)&&!CommandStripIdlePolicy.NeedsIdle(4000,4000,1000)&&
            !CommandStripIdlePolicy.NeedsIdle(1000,5001,1000),"idle deadline bounded and expired requests stop");
        // Detached desktop windows may occupy negative coordinates or overlap
        // the main window. Only exact foreground evidence resolves overlap.
        var floating=new StripScreenRect(1400,80,2400,920);
        var floatingOuter=new StripScreenRect(1380,30,2420,940);
        check(AdaptiveLayoutPolicy.TryFloatingBounds(floatingOuter,floating,false,new[]{left,floating},out var fit)&&fit.Equals(floating),
            "detached document exact host and view geometry on another monitor");
        check(AdaptiveLayoutPolicy.TryFloatingBounds(floatingOuter,default(StripScreenRect),true,new[]{floating},out _),
            "exact AvalonDock floating document root and actual UIView");
        check(!AdaptiveLayoutPolicy.TryFloatingBounds(floatingOuter,default(StripScreenRect),false,new[]{floating},out _),
            "unknown secondary windows without a native document host remain blocked");
        check(!AdaptiveLayoutPolicy.TryFloatingBounds(floatingOuter,floating,false,new[]{left},out _),
            "native host without matching UIView cannot be treated as detached document");
        check(!AdaptiveLayoutPolicy.TryFloatingBounds(floatingOuter,default(StripScreenRect),true,
            new[]{floating,new StripScreenRect(1405,85,2395,915)},out _),"ambiguous detached view geometry rejected");
        check(AdaptiveLayoutPolicy.TrySurface(floating,new[]{left,floating},new long[]{1,2},1,out var surface)&&surface==1,
            "detached view maps even when ribbon foreground is main");
        check(AdaptiveLayoutPolicy.TrySurface(left,new[]{left,left},new long[]{1,2},2,out surface)&&surface==1&&
            !AdaptiveLayoutPolicy.TrySurface(left,new[]{left,left},new long[]{1,2},0,out _),
            "overlapping desktop surfaces need foreground owner proof");
        check(AdaptiveLayoutPolicy.KeepOnActivation(true,true,10,20,0,1)&&
            AdaptiveLayoutPolicy.KeepOnActivation(true,true,10,10,0,0)&&
            !AdaptiveLayoutPolicy.KeepOnActivation(true,true,10,20,0,0)&&
            !AdaptiveLayoutPolicy.KeepOnActivation(false,true,10,20,0,1)&&
            !AdaptiveLayoutPolicy.KeepOnActivation(true,false,10,20,0,1),
            "only validated same-document already visible surface activation keeps strips");
        check(AdaptiveLayoutPolicy.FloatingRootType("Xceed.Wpf.AvalonDock.Controls.LayoutDocumentFloatingWindowControl")&&
            !AdaptiveLayoutPolicy.FloatingRootType("System.Windows.Window"),"exact detached document root allowlist");
        // A visible row is not proof of readiness; the session uses this
        // bounded policy only after the existing native guard permits recovery.
        check(!AdaptiveLayoutPolicy.CanDispatch(false,false,true,true)&&
            !AdaptiveLayoutPolicy.CanDispatch(false,true,false,true)&&
            !AdaptiveLayoutPolicy.CanDispatch(false,true,true,false)&&
            !AdaptiveLayoutPolicy.CanDispatch(true,true,true,true)&&
            AdaptiveLayoutPolicy.CanDispatch(false,true,true,true),
            "visible inactive strip cannot dispatch; only recovered active visible enabled copy can");
        var context=new AdaptiveContextRecovery();
        check(!context.GraceElapsed(1000)&&!context.GraceElapsed(2799)&&context.GraceElapsed(2800),
            "adaptive context grace is bounded; no rollback before 1800 ms");
        check(context.Recover(false)==AdaptiveContextAction.Wait&&!context.GraceElapsed(10000)&&
            !context.GraceElapsed(11799)&&context.GraceElapsed(11800),
            "unsafe foreground or pointer defers recovery without burning retry");
        check(context.Recover(true)==AdaptiveContextAction.Retry&&!context.GraceElapsed(12000)&&
            context.GraceElapsed(13800)&&context.Recover(true)==AdaptiveContextAction.Fallback,
            "persistent invalid context permits one recovery then session fallback");
        context.Reset();
        check(!context.GraceElapsed(14000)&&context.GraceElapsed(15800)&&context.Recover(true)==AdaptiveContextAction.Retry,
            "validated context restores recovery budget");
        context.Pause();
        check(!context.GraceElapsed(25000)&&!context.GraceElapsed(26799)&&context.GraceElapsed(26800)&&
            context.Recover(true)==AdaptiveContextAction.Fallback,
            "modal pause resets time but does not restore failed recovery budget");
        var gate=new AdaptiveAttachGate();
        check(!gate.Observe("A",0)&&!gate.Observe("A",449)&&gate.Observe("A",450),"initial safe layout needs two time-separated samples");
        check(!gate.Observe("B",500)&&!gate.Observe("B",949)&&gate.Observe("B",950),"changed layout must settle");
        gate.Suspend(1000);
        check(!gate.Observe("B",1499)&&!gate.Observe("B",1500)&&!gate.Observe("B",1949)&&gate.Observe("B",1950),"actual docking gesture resets stability");
        check(!gate.Observe(null,2000)&&!gate.Observe("B",2500),"adaptive invalid sample resets gate");
        gate.AfterViewActivation(3000);
        check(!gate.Observe("C",3099)&&!gate.Observe("C",3100)&&!gate.Observe("C",3249)&&gate.Observe("C",3250),
            "ordinary view activation faster settle, still two separated samples");
        gate.Suspend(3300);
        check(!gate.Observe("C",3799)&&!gate.Observe("C",3800)&&!gate.Observe("C",4249)&&gate.Observe("C",4250),
            "real layout suspension keeps conservative delay");
    }
}
