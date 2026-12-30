using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VKiPT.Utilities
{
    // Stable keys stored in the existing hidden-button preferences. The
    // mode gate is session-only: hiding Work shortcuts in Test
    // must not turn into a permanent opt-out when Work becomes active again.
    internal static class MeasurementShortcutPolicy
    {
        internal const string TwoPoints="measure-two-points", Floor="measure-floor";
        internal const string TwoPointsLabel="Две точки", FloorLabel="Высота от пола";
        internal static bool Visible(bool stripEnabled,bool mainMode,bool permission)
            =>stripEnabled&&mainMode&&permission;
        internal static bool CanStart(bool visible,bool validSurface,bool pending)
            =>visible&&validSurface&&!pending;
        internal static bool KnownMode(int mode)=>mode==0||mode==2;
        internal static bool ShowClear(bool twoPointsVisible,bool floorVisible)=>twoPointsVisible||floorVisible;
        internal static bool OverlayUnavailable(string warning)=>!string.IsNullOrEmpty(warning)&&warning.IndexOf("число закреплено",StringComparison.OrdinalIgnoreCase)<0;
        internal static bool ResultNeedsDiagnostic(bool numeric,string warning)=>!numeric||OverlayUnavailable(warning);
        internal static string Caption(int mode,bool compact)
            =>mode==0?(compact?"2 точки":TwoPointsLabel):(compact?"Высота":FloorLabel);
    }

    // Pure snapshot of user-controlled preferences. Runtime crash markers and
    // activation guards are deliberately outside this editable set.
    internal sealed class StripPreferenceEdit
    {
        internal const string DensityFile="command-strip-density.txt", HoverFile="command-strip-hover-menus.txt",
            ListFile="command-strip-list.txt", HiddenFile="command-strip-hidden.txt",
            FavoritesFile="command-strip-favorites-enabled.txt", SearchFile="command-strip-search-enabled.txt",
            LegacyPositionFile="command-strip-position.txt", TaskPositionFile="command-strip-tasks-position.txt",
            VisibilityPositionFile="command-strip-visibility-position.txt";
        readonly Dictionary<string,SettingsSnapshot> snapshots;
        internal readonly string AttachedFile;

        internal StripPreferenceEdit(string folder,string attachedFile)
        {
            AttachedFile=attachedFile;
            snapshots=new[]{DensityFile,HoverFile,ListFile,HiddenFile,FavoritesFile,SearchFile,LegacyPositionFile,
                TaskPositionFile,VisibilityPositionFile,AttachedFile}.Distinct(StringComparer.Ordinal)
                .ToDictionary(n=>n,n=>new SettingsSnapshot(Path.Combine(folder,n)),StringComparer.Ordinal);
        }
        internal string Text(string name)=>string.Join("\n",snapshots[name].Lines()).Trim();
        internal int DensityIndex=>Text(DensityFile)=="Standard"?0:Text(DensityFile)=="Minimal"?2:1;
        internal bool Hover=>Text(HoverFile)!="0";
        internal bool FullLists=>Text(ListFile)!="compact";
        internal bool Top(bool tasks)
        {
            var value=Text(tasks?TaskPositionFile:VisibilityPositionFile);
            return value=="top"||value!="bottom"&&Text(LegacyPositionFile)!="bottom";
        }
        internal static HashSet<string> EffectiveHidden(string raw,bool favoritesEnabled)
        {
            var hidden=RawHidden(raw);
            // These controls are unavailable in the current version, not a
            // permanent opt-out written back into the user's preferences.
            hidden.Add("quick-commands");hidden.Add("quick-links");
            if(!favoritesEnabled)hidden.Add("quick-favorites");
            return hidden;
        }
        static HashSet<string> RawHidden(string raw)=>new HashSet<string>((raw??"").Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);
        internal HashSet<string> Hidden=>EffectiveHidden(Text(HiddenFile),Text(FavoritesFile)=="1");

        internal static Dictionary<string,string> HiddenChanges(string raw,IEnumerable<KeyValuePair<string,bool>> displayed)
        {
            var hidden=RawHidden(raw);
            var changes=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var pair in displayed)
            {
                if(pair.Key=="quick-commands"||pair.Key=="quick-links")continue;
                if(pair.Value)hidden.Remove(pair.Key);else hidden.Add(pair.Key);
                if(pair.Key=="quick-favorites")changes[FavoritesFile]=pair.Value?"1":"0";
            }
            changes[HiddenFile]=string.Join("|",hidden.OrderBy(x=>x,StringComparer.Ordinal));
            return changes;
        }
        internal Dictionary<string,string> HiddenChanges(IEnumerable<KeyValuePair<string,bool>> displayed)=>HiddenChanges(Text(HiddenFile),displayed);
        internal static string Position(bool top)=>top?"top":"bottom";
        internal static string DensityText(int index)=>index==0?"Standard":index==2?"Minimal":"Compact";
        internal static string Flag(bool value)=>value?"1":"0";

        // Guards read-dependent fallback files without changing their bytes.
        // Lock, stage and verify all written files as one user action.
        internal void Save(Dictionary<string,string> changes,Action<int> beforeCommit=null)
        {
            if(changes.Keys.Any(k=>!snapshots.ContainsKey(k)))throw new InvalidOperationException("Неизвестный параметр мультиленты.");
            LocalSettingsFiles.Save(changes.Select(pair=>new SettingsWrite(snapshots[pair.Key],new[]{pair.Value})),
                beforeCommit,snapshots.Where(pair=>!changes.ContainsKey(pair.Key)).Select(pair=>pair.Value));
        }
    }
}
