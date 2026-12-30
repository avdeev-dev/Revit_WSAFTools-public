using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VKiPT.Utilities;

internal static class StripPreferencesTests
{
    static bool Fails(Action run){try{run();return false;}catch(IOException){return true;}catch(InvalidOperationException){return true;}}
    static KeyValuePair<string,bool> Pair(string key,bool enabled)=>new KeyValuePair<string,bool>(key,enabled);
    internal static void Run(Action<bool,string> check)
    {
        string folder=Path.Combine(Path.GetTempPath(),"wfas-strip-settings-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        const string attached="command-strip-attached-v2.txt";
        string PathOf(string name)=>Path.Combine(folder,name);
        StripPreferenceEdit Capture()=>new StripPreferenceEdit(folder,attached);
        try
        {
            var empty=Capture();
            check(empty.DensityIndex==1&&empty.Hover&&empty.FullLists&&empty.Top(true)&&empty.Top(false),"strip previous default preference semantics");
            check(empty.Hidden.SetEquals(new[]{"quick-commands","quick-links","quick-favorites"}),"strip unavailable controls remain hidden");
            // Optional shortcut visibility uses stable IDs and never
            // persists a temporary Work/Test gate as a user preference.
            check(!empty.Hidden.Contains(MeasurementShortcutPolicy.TwoPoints)&&!empty.Hidden.Contains(MeasurementShortcutPolicy.Floor),"measurement shortcuts visible by default in Work");
            check(!MeasurementShortcutPolicy.Visible(true,false,true)&&!MeasurementShortcutPolicy.Visible(false,true,true)&&
                !MeasurementShortcutPolicy.Visible(true,true,false)&&MeasurementShortcutPolicy.Visible(true,true,true),"measurement shortcuts gate strip, Work mode and permissions independently");
            check(!MeasurementShortcutPolicy.CanStart(false,true,false)&&!MeasurementShortcutPolicy.CanStart(true,false,false)&&
                !MeasurementShortcutPolicy.CanStart(true,true,true)&&MeasurementShortcutPolicy.CanStart(true,true,false),"measurement shortcuts reject invalid or busy active view");
            check(!MeasurementShortcutPolicy.ShowClear(false,false)&&MeasurementShortcutPolicy.ShowClear(true,false)&&
                MeasurementShortcutPolicy.ShowClear(false,true)&&MeasurementShortcutPolicy.ShowClear(true,true),"measurement clear appears alongside either or both visible measurement shortcuts only");
            check(MeasurementShortcutPolicy.KnownMode(0)&&MeasurementShortcutPolicy.KnownMode(2)&&
                !MeasurementShortcutPolicy.KnownMode(1)&&!MeasurementShortcutPolicy.KnownMode(-1),"measurement shortcuts public dispatch subset (no native dimension)");
            check(MeasurementShortcutPolicy.Caption(0,false)=="Две точки"&&MeasurementShortcutPolicy.Caption(2,false)=="Высота от пола"&&
                MeasurementShortcutPolicy.Caption(2,true)=="Высота","measurement shortcuts compact and full captions");
            check(!MeasurementShortcutPolicy.ResultNeedsDiagnostic(true,"")&&!MeasurementShortcutPolicy.ResultNeedsDiagnostic(true,"Перспектива: число закреплено на экране."),"quick measurement successful result visible without dialog");
            check(MeasurementShortcutPolicy.ResultNeedsDiagnostic(false,"")&&MeasurementShortcutPolicy.ResultNeedsDiagnostic(true,"Графика недоступна"),"quick measurement failure or unavailable overlay requires concise diagnostic");
            var measurementEdit=Capture();
            measurementEdit.Save(measurementEdit.HiddenChanges(new[]{Pair(MeasurementShortcutPolicy.TwoPoints,false),Pair(MeasurementShortcutPolicy.Floor,true)}));
            check(Capture().Hidden.Contains(MeasurementShortcutPolicy.TwoPoints)&&!Capture().Hidden.Contains(MeasurementShortcutPolicy.Floor),"measurement shortcuts persist independent toggle");
            var measurementRestore=Capture();
            measurementRestore.Save(measurementRestore.HiddenChanges(new[]{Pair(MeasurementShortcutPolicy.TwoPoints,true),Pair(MeasurementShortcutPolicy.Floor,false)}));
            check(!Capture().Hidden.Contains(MeasurementShortcutPolicy.TwoPoints)&&Capture().Hidden.Contains(MeasurementShortcutPolicy.Floor),"measurement shortcuts restore or hide independently after reload");
            File.WriteAllText(PathOf(StripPreferenceEdit.LegacyPositionFile),"bottom");
            File.WriteAllText(PathOf(StripPreferenceEdit.VisibilityPositionFile),"top");
            var positions=Capture();
            check(!positions.Top(true)&&positions.Top(false),"strip older whole position fallback and independent current positions");
            File.WriteAllText(PathOf(StripPreferenceEdit.HiddenFile),"unknown-setting|mine");
            File.WriteAllText(PathOf(StripPreferenceEdit.SearchFile),"1");
            var edited=Capture();
            var updates=edited.HiddenChanges(new[]{Pair("mine",true),Pair("quick-favorites",true),Pair("late",false)});
            check(updates[StripPreferenceEdit.HiddenFile]=="late|unknown-setting"&&updates[StripPreferenceEdit.FavoritesFile]=="1","strip edits only presented keys and synchronizes favorites flag");
            check(!updates[StripPreferenceEdit.HiddenFile].Contains("quick-commands")&&!updates[StripPreferenceEdit.HiddenFile].Contains("quick-links"),"strip forced hidden controls not stored as permanent opt-out");
            updates[StripPreferenceEdit.HoverFile]="0";edited.Save(updates);
            var result=Capture();
            check(!result.Hover&&result.Hidden.Contains("late")&&result.Hidden.Contains("unknown-setting")&&!result.Hidden.Contains("quick-favorites"),"strip atomic hidden favorites and hover settings successful");
            check(File.ReadAllText(PathOf(StripPreferenceEdit.SearchFile))=="1"&&File.ReadAllText(PathOf(StripPreferenceEdit.LegacyPositionFile))=="bottom"&&!File.Exists(PathOf(attached)),"strip fallback flags and native preference not written by unrelated save");
            var raw=StripPreferenceEdit.HiddenChanges("quick-commands|quick-links|other",new[]{Pair("quick-commands",true),Pair("quick-links",true),Pair("other",false)});
            check(raw[StripPreferenceEdit.HiddenFile]=="other|quick-commands|quick-links","strip disabled command preferences preserved verbatim from previous state");
            var old=Capture();File.WriteAllText(PathOf(StripPreferenceEdit.SearchFile),"0");
            check(Fails(()=>old.Save(new Dictionary<string,string>{{StripPreferenceEdit.HoverFile,"1"}}))&&!Capture().Hover,"strip stale read-only flag fails without changing requested settings");
            var readGuard=Capture();var original=File.ReadAllBytes(PathOf(StripPreferenceEdit.HoverFile));
            check(Fails(()=>readGuard.Save(new Dictionary<string,string>{{StripPreferenceEdit.HoverFile,"1"},{StripPreferenceEdit.DensityFile,"Minimal"}},
                n=>{if(n==1)File.WriteAllText(PathOf(StripPreferenceEdit.LegacyPositionFile),"top");})),"strip guard changed mid-write triggers rollback");
            check(File.ReadAllBytes(PathOf(StripPreferenceEdit.HoverFile)).SequenceEqual(original)&&!File.Exists(PathOf(StripPreferenceEdit.DensityFile)),"strip rollback exact bytes and no partial second setting");
            check(File.ReadAllText(PathOf(StripPreferenceEdit.LegacyPositionFile))=="top","strip unrelated concurrent update preserved");
            var staleAttached=Capture();File.WriteAllText(PathOf(attached),"0");
            check(Fails(()=>staleAttached.Save(new Dictionary<string,string>{{attached,"1"}}))&&File.ReadAllText(PathOf(attached))=="0","strip stale attachment preference protected");
            check(Fails(()=>Capture().Save(new Dictionary<string,string>{{"command-strip-attached-fake.guard","1"}}))&&!File.Exists(PathOf("command-strip-attached-fake.guard")),"strip crash recovery marker excluded from settings data");
            var savePositions=Capture();
            savePositions.Save(new Dictionary<string,string>{{StripPreferenceEdit.TaskPositionFile,StripPreferenceEdit.Position(true)},{StripPreferenceEdit.VisibilityPositionFile,StripPreferenceEdit.Position(false)}});
            check(Capture().Top(true)&&!Capture().Top(false),"strip both positions saved together");
            var explicitAttached=Capture();
            explicitAttached.Save(new Dictionary<string,string>{{attached,"1"}});
            check(Capture().Text(attached)=="1","strip explicit preference change persisted without touching recovery guards");
        }
        finally{Directory.Delete(folder,true);}
    }
}
