using System;
using System.Collections.Generic;

namespace VKiPT.Utilities
{
    // Geometry only; independent of Revit/WPF. Rectangles are screen pixels.
    internal static class AdaptiveLayoutPolicy
    {
        // A bounded scan is an observation, not an attachment failure. Never
        // publish a partial set of panes: it could imply a false pane removal.
        internal static bool TryCollect<T>(T root,Func<T,bool> match,Func<T,bool> prune,
            Func<T,IEnumerable<T>> children,int budget,out T[] result) where T:class
        {
            result=Array.Empty<T>();
            if(root==null||budget<1)return false;
            var queue=new Queue<T>();
            var found=new List<T>();
            queue.Enqueue(root);
            int visited=0;
            while(queue.Count>0)
            {
                if(++visited>budget)return false;
                var node=queue.Dequeue();
                if(match(node))found.Add(node);
                if(prune(node))continue;
                foreach(var child in children(node))
                {
                    if(child==null)continue;
                    if(queue.Count>=budget-visited)return false;
                    queue.Enqueue(child);
                }
            }
            result=found.ToArray();
            return true;
        }

        internal static bool UseFallback(bool nativeHealthy,bool nativePresented)=>!nativeHealthy||!nativePresented;
        internal static bool CanDispatch(bool closed,bool active,bool enabled,bool visible)=>!closed&&active&&enabled&&visible;
        internal static bool DefaultAttached(string stored)=>string.IsNullOrEmpty(stored)||stored=="1";
        internal static bool TryParseAttachmentMarker(string name,out int pid,out long ticks)
        {
            pid=0;ticks=0;
            if(string.IsNullOrEmpty(name)||!name.StartsWith("command-strip-attached-",StringComparison.Ordinal)||
                !name.EndsWith(".guard",StringComparison.Ordinal))return false;
            var parts=name.Substring(0,name.Length-6).Split('-');
            return parts.Length==5&&int.TryParse(parts[3],out pid)&&pid>0&&long.TryParse(parts[4],out ticks)&&ticks>0;
        }
        internal static bool IsStructuralWpfFault(string text)=>
            !string.IsNullOrEmpty(text)&&(text.Contains("HwndHost.")||
            text.Contains("UnsafeNativeMethods.GetParent")||text.Contains("ChangeLogicalParent")||
            text.Contains("AddVisualChild")||text.Contains("RemoveVisualChild")||text.Contains("ItemContainerGenerator"));

        internal static bool Supported(string version,string build) =>
            version=="2024" && (build=="20241105_1515(x64)" || build=="24.3.10.22");

        internal static bool BlockSecondary(bool cloaked,bool noActivate,long width,long height) =>
            !cloaked&&!noActivate&&width>=64&&height>=64;

        // A generic WinForms top-level HWND is not enough on its own. Only an
        // inactive same-thread auxiliary whose entire native child tree consists
        // of ordinary controls is allowed. Other window families remain blocked.
        internal static bool WinFormsAuxiliaryClass(string name) =>
            !string.IsNullOrEmpty(name)&&name.StartsWith("WindowsForms10.Window.8.app.",StringComparison.OrdinalIgnoreCase);
        internal static bool OrdinaryAuxiliaryChild(string name)
        {
            if(string.IsNullOrEmpty(name))return false;
            const string prefix="WindowsForms10.";
            if(name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
            {
                name=name.Substring(prefix.Length);
                int suffix=name.IndexOf(".app.",StringComparison.OrdinalIgnoreCase);
                if(suffix>=0)name=name.Substring(0,suffix);
                if(name.StartsWith("Window.",StringComparison.OrdinalIgnoreCase))
                    return uint.TryParse(name.Substring("Window.".Length),System.Globalization.NumberStyles.AllowHexSpecifier,
                        System.Globalization.CultureInfo.InvariantCulture,out _);
            }
            switch(name.ToUpperInvariant())
            {
                case "BUTTON":case "EDIT":case "STATIC":case "COMBOBOX":case "COMBOLBOX":
                case "LISTBOX":case "SCROLLBAR":case "SYSLISTVIEW32":case "SYSTREEVIEW32":
                case "SYSTABCONTROL32":case "SYSHEADER32":case "SYSDATETIMEPICK32":
                case "SYSMONTHCAL32":case "SYSLINK":case "COMBOBOXEX32":
                case "TOOLBARWINDOW32":case "REBARWINDOW32":case "TOOLTIPS_CLASS32":
                case "RICHEDIT":case "RICHEDIT20A":case "RICHEDIT20W":case "RICHEDIT50W":
                case "MSCTLS_PROGRESS32":case "MSCTLS_TRACKBAR32":case "MSCTLS_UPDOWN32":
                case "MSCTLS_STATUSBAR32":case "MSCTLS_HOTKEY32":return true;
                default:return false;
            }
        }
        internal static bool IgnoreInactiveWinForms(string name,bool sameUiThread,bool hasGuiInteraction,bool ordinaryChildTree) =>
            WinFormsAuxiliaryClass(name)&&sameUiThread&&!hasGuiInteraction&&ordinaryChildTree;

        // A document-header hit is tested by reference to the inspected host.
        // Never classify all descendants of a document pane as docking input.
        internal static bool IsSplitter(string name) =>
            name=="Xceed.Wpf.AvalonDock.Controls.LayoutGridResizerControl";
        internal static bool ShouldTrackTabDrag(string name,bool ownedHeader) =>
            ownedHeader&&name=="Xceed.Wpf.AvalonDock.Controls.LayoutDocumentTabItem";
        internal static bool ShouldProtectSplitter(string name,string parent,bool ownsPane) =>
            ownsPane&&IsSplitter(name)&&
            (parent=="Xceed.Wpf.AvalonDock.Controls.LayoutDocumentPaneGroupControl"||
             parent=="Xceed.Wpf.AvalonDock.Controls.LayoutPanelControl");
        internal static bool IsDrag(int startX,int startY,int x,int y,int threshold) =>
            Math.Abs((long)x-startX)>=Math.Max(1,threshold)||Math.Abs((long)y-startY)>=Math.Max(1,threshold);
        internal static bool OldHostQuarantine(IEnumerable<string> lines)
        {
            // Recover only the last, precisely diagnosed 4.8.29 session.
            // A newer start or any different fault supersedes the evidence.
            int step=0;
            bool eligible=false;
            foreach(var l in lines)
            {
                if(l.Contains("START command strip;"))
                {eligible=l.Contains("START command strip; attached=True; Core=4.8.29;");step=0;continue;}
                if(!eligible)continue;
                if(l.Contains("ADAPTIVE detach complete:"))
                    step=l.EndsWith("ADAPTIVE detach complete: native document host identity changed",StringComparison.Ordinal)?1:0;
                else if(l.Contains("ADAPTIVE disabled for session:"))
                {
                    if(step==1&&l.EndsWith("ADAPTIVE disabled for session: native document host identity changed",StringComparison.Ordinal))step=2;
                    else{eligible=false;step=0;}
                }
                else if(l.Contains("ADAPTIVE quarantined;")&&step==2)step=3;
                else if(l.Contains("ADAPTIVE previous process ended with an outstanding attachment")||
                        l.Contains("ADAPTIVE rollback failed")||l.Contains("ADAPTIVE restored preference")){eligible=false;step=0;}
            }
            return eligible&&step==3;
        }
        internal static bool OldTraversalQuarantine(IEnumerable<string> lines,string errors)
        {
            bool eligible=false,detached=false;
            string failureSecond=null,last="";
            foreach(var l in lines)
            {
                if(string.IsNullOrWhiteSpace(l))continue;
                last=l;
                if(l.Contains("START command strip;"))
                {
                    eligible=l.Contains("attached=True; Core=4.8.34;")||l.Contains("attached=True; Core=4.8.35;");
                    detached=false;failureSecond=null;
                }
                else if(eligible&&l.Contains("ADAPTIVE detach complete:"))
                    detached=l.EndsWith("ADAPTIVE detach complete: inspection/attachment",StringComparison.Ordinal);
                else if(eligible&&detached&&l.EndsWith("ADAPTIVE disabled for session: inspection/attachment (InvalidOperationException)",StringComparison.Ordinal)&&l.Length>=19)
                    failureSecond=l.Substring(0,19).Replace('T',' ');
                else if(l.Contains("rollback failed")||l.Contains("outstanding attachment")||l.Contains("restored preference"))
                    eligible=false;
            }
            if(!eligible||failureSecond==null||!last.EndsWith("ADAPTIVE quarantined; restart required; attached preference disabled",StringComparison.Ordinal))return false;
            if(string.IsNullOrEmpty(errors))return false;
            // Require the very same exception second, not an old unrelated error.
            var sections=errors.Split(new[]{"==== "},StringSplitOptions.RemoveEmptyEntries);
            foreach(var block in sections)
                if(block.StartsWith(failureSecond,StringComparison.Ordinal)&&block.Contains("Превышен предел обхода UI.")&&block.Contains("AdaptivePaneHost.<Walk>"))return true;
            return false;
        }
        internal static bool HoverEnabled(string stored)=>stored!="0";

        internal static bool ValidLayout(IReadOnlyList<StripScreenRect> panes)
        {
            if(panes==null||panes.Count<1||panes.Count>6)return false;
            for(int i=0;i<panes.Count;i++)
            {
                if(!panes[i].Valid)return false;
                for(int j=0;j<i;j++)if(Overlap(panes[i],panes[j])>0)return false;
            }
            return true;
        }

        internal static bool TryActive(StripScreenRect active,IReadOnlyList<StripScreenRect> panes,out int index)
        {
            index=-1;
            if(!active.Valid||!ValidLayout(panes))return false;
            for(int i=0;i<panes.Count;i++)
            {
                double area=Overlap(active,panes[i]);
                if(area<Area(active)*0.80 || area<Area(panes[i])*0.80)continue;
                if(index>=0){index=-1;return false;}
                index=i;
            }
            return index>=0;
        }

        // Window geometry is screen-pixel data. Detached documents are
        // admitted only after separate process/thread/ownership/host proof.
        internal static bool FloatingRootType(string name) =>
            name=="Xceed.Wpf.AvalonDock.Controls.LayoutDocumentFloatingWindowControl";
        internal static bool Contains(StripScreenRect outer,StripScreenRect inner,int tolerance=0) =>
            outer.Valid&&inner.Valid&&(long)inner.Left>=outer.Left-(long)tolerance&&
            (long)inner.Top>=outer.Top-(long)tolerance&&(long)inner.Right<=outer.Right+(long)tolerance&&
            (long)inner.Bottom<=outer.Bottom+(long)tolerance;
        internal static bool SameViewArea(StripScreenRect a,StripScreenRect b) =>
            a.Valid&&b.Valid&&Overlap(a,b)>=Area(a)*0.80&&Overlap(a,b)>=Area(b)*0.80;
        internal static bool TryFloatingBounds(StripScreenRect window,StripScreenRect nativeHost,bool exactRoot,
            IReadOnlyList<StripScreenRect> views,out StripScreenRect bounds)
        {
            bounds=default(StripScreenRect);
            if(!window.Valid||views==null||views.Count==0||(!nativeHost.Valid&&!exactRoot))return false;
            foreach(var r in views)
            {
                if(!Contains(window,r,6)||r.Width<280||r.Height<160)continue;
                if(nativeHost.Valid ? !SameViewArea(nativeHost,r) : Area(r)<Area(window)*0.65)continue;
                if(bounds.Valid&&!bounds.Equals(r)){bounds=default(StripScreenRect);return false;}
                bounds=r;
            }
            return bounds.Valid;
        }
        // Select a visible surface by geometry; overlapping windows are
        // disambiguated only by a proven foreground document HWND.
        internal static bool TrySurface(StripScreenRect active,IReadOnlyList<StripScreenRect> rects,
            IReadOnlyList<long> owners,long foreground,out int index)
        {
            index=-1;
            if(rects==null||owners==null||rects.Count!=owners.Count||rects.Count>12)return false;
            int count=0,preferred=-1,preferredCount=0;
            for(int i=0;i<rects.Count;i++)
            {
                if(!SameViewArea(active,rects[i]))continue;
                count++;index=i;
                if(owners[i]==foreground){preferred=i;preferredCount++;}
            }
            if(count==1)return true;
            if(preferredCount==1&&foreground!=0){index=preferred;return true;}
            index=-1;return false;
        }
        internal static bool KeepOnActivation(bool sameDocument,bool validated,long oldId,long targetId,int oldSurface,int targetSurface) =>
            sameDocument&&validated&&oldSurface>=0&&targetSurface>=0&&(oldId==targetId||oldSurface!=targetSurface);
        // Decide per document surface in device-independent units. Never lock
        // a wide window into compact mode just because another view is open.
        // Hysteresis prevents resize/rounding jitter near the width boundary.
        internal static bool Compact(double width,bool wasCompact) =>
            double.IsNaN(width)||double.IsInfinity(width)||width<=0
                ?wasCompact:width<(wasCompact?860:740);
        private static double Area(StripScreenRect r)=>(double)r.Width*r.Height;
        private static double Overlap(StripScreenRect a,StripScreenRect b)=>
            (double)Math.Max(0L,(long)Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left))*
            Math.Max(0L,(long)Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top));
    }

    // A context transition is not evidence of a structural fault. Retain the
    // disabled native rows briefly, then allow one clean recovery attempt.
    // Time spent with unsafe input/foreground is never a rollback mandate.
    internal enum AdaptiveContextAction { Wait, Retry, Fallback }
    internal sealed class AdaptiveContextRecovery
    {
        private const long GraceMs=1800;
        private long since=-1;
        private int retries;
        internal void Pause()=>since=-1;
        internal void Reset(){Pause();retries=0;}
        internal bool GraceElapsed(long now)
        {
            if(since<0||now<since){since=now;return false;}
            return now-since>=GraceMs;
        }
        internal AdaptiveContextAction Recover(bool safe)
        {
            Pause();
            if(!safe)return AdaptiveContextAction.Wait;
            return retries++==0?AdaptiveContextAction.Retry:AdaptiveContextAction.Fallback;
        }
    }

    internal sealed class AdaptiveAttachGate
    {
        private string previous;
        private long since,notBefore;
        private bool fast;
        internal void Suspend(long now){previous=null;fast=false;notBefore=now+500;}
        internal void AfterViewActivation(long now){previous=null;fast=true;notBefore=now+100;}
        internal bool Observe(string sample,long now)
        {
            if(string.IsNullOrEmpty(sample)){Suspend(now);return false;}
            if(now<notBefore)return false;
            if(!string.Equals(sample,previous,StringComparison.Ordinal))
            {previous=sample;since=now;return false;}
            return now-since>=(fast?150:450);
        }
    }
}
