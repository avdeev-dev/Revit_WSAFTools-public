using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VKiPT.Utilities;

internal static class Program
{
    static void Check(bool ok,string name)
    { if(!ok)throw new Exception("FAIL "+name);Console.WriteLine("PASS: "+name); }
    static bool Fails(Action run) {try {run();return false;}catch(IOException){return true;}}
    static SettingsWrite W(SettingsSnapshot snap,params string[] lines)=>new SettingsWrite(snap,lines);
    static void Main()
    {
        var temp=Path.Combine(Path.GetTempPath(),"wfas-settings-tests-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string p=Path.Combine(temp,"ribbon_hidden.txt"), i=Path.Combine(temp,"ribbon_hidden_items.txt"),
                tips=Path.Combine(temp,"ui.ini"), legacy=Path.Combine(temp,"legacy-ui.ini");
            File.WriteAllText(legacy,"Tooltips\t0\nOther\tkeep\n");
            var snapshot=new SettingsSnapshot(tips,legacy);
            Check(!RibbonSettingsPolicy.TipsEnabled(snapshot.Lines()),"legacy preference recognized");
            LocalSettingsFiles.Save(new[]{W(snapshot,RibbonSettingsPolicy.UpdateTips(snapshot.Lines(),false))});
            Check(File.Exists(tips)&&!RibbonSettingsPolicy.TipsEnabled(new SettingsSnapshot(tips,legacy).Lines()),"canonical preference migrated");
            Check(File.ReadAllLines(tips).Contains("Other\tkeep")&&File.ReadAllText(legacy).StartsWith("Tooltips\t0"),"unknown ini key and legacy bytes preserved");
            File.WriteAllText(legacy,"Tooltips\t1\n");
            Check(!RibbonSettingsPolicy.TipsEnabled(new SettingsSnapshot(tips,legacy).Lines()),"canonical wins over legacy");
            Check(!RibbonSettingsPolicy.TipsEnabled(new[]{"Tooltips\t0","Tooltips\t1"}),"loader first matching prefix semantics preserved");
            Check(RibbonSettingsPolicy.UpdateTips(new[]{"Tooltips\t0","Other","Tooltips\t1"},false).SequenceEqual(new[]{"Other","Tooltips\t0"}),"duplicate tooltip records normalized");
            Check(!RibbonSettingsPolicy.CompactTabEnabled(Array.Empty<string>()),"compact tab defaults to full name");
            Check(RibbonSettingsPolicy.CompactTabEnabled(new[]{"Other","CompactTab\t1"})&&!RibbonSettingsPolicy.CompactTabEnabled(new[]{"CompactTab\t1","CompactTab\t0"})&&!RibbonSettingsPolicy.CompactTabEnabled(new[]{"CompactTab\t11"}),"compact preference requires one exact enabled record");
            var compact=RibbonSettingsPolicy.UpdateCompactTab(RibbonSettingsPolicy.UpdateTips(new[]{"Tooltips\t0","Other","CompactTab\t0","CompactTab\t1"},true),true);
            Check(compact.SequenceEqual(new[]{"Other","Tooltips\t1","CompactTab\t1"}),"atomic combined tooltip and tab preference preserves unrelated record");
            Check(RibbonSettingsPolicy.UpdateTips(compact,false).Contains("CompactTab\t1"),"tooltip-only update preserves compact preference");
            Check(RibbonCaptionPolicy.SamePanelSignature(new[]{"A","B"},new[]{"B","A"})&&!RibbonCaptionPolicy.SamePanelSignature(new[]{"A","B"},new[]{"B"})&&!RibbonCaptionPolicy.SamePanelSignature(new[]{"A","A"},new[]{"A","A"}),"canonical ribbon signature exact and unambiguous");
            string title=RibbonCaptionPolicy.FullName;int writes=0;
            void SetTitle(string t){title=t;writes++;}
            Check(RibbonCaptionPolicy.Apply(true,()=>title,SetTitle,()=>true)==""&&title==RibbonCaptionPolicy.Drop&&writes==1,"native caption toggle only writes display glyph");
            Check(RibbonCaptionPolicy.Apply(false,()=>title,SetTitle,()=>true)==""&&title==RibbonCaptionPolicy.FullName,"full title restored by setting");
            Check(RibbonCaptionPolicy.Apply(true,()=>title,SetTitle,()=>title==RibbonCaptionPolicy.FullName).Length>0&&title==RibbonCaptionPolicy.FullName,"canonical API lookup failure rolls back compact caption");
            title="Другой плагин";writes=0;Check(RibbonCaptionPolicy.Apply(true,()=>title,SetTitle,()=>true).Length>0&&writes==0,"foreign title never altered");
            title=RibbonCaptionPolicy.FullName;writes=0;Check(RibbonCaptionPolicy.Apply(true,()=>title,SetTitle,()=>false).Length>0&&writes==0,"unverified original panel roster never altered");
            void FaultyTitle(string t){title=t;if(t==RibbonCaptionPolicy.Drop)throw new IOException("injected setter after write");}
            Check(RibbonCaptionPolicy.Apply(true,()=>title,FaultyTitle,()=>true).Length>0&&title==RibbonCaptionPolicy.FullName,"setter fault after write rolls back exact original title");
            var panels=new HashSet<string>(new[]{"Мультилента","Найти выбранное","Поворот элемента по оси","Старая панель"});
            var items=new HashSet<string>(new[]{"VKiPT_MultiStrip","Unknown"});
            RibbonSettingsPolicy.Migrate(panels,items);
            Check(panels.SetEquals(new[]{"Старая панель"})&&!items.Contains("VKiPT_MultiStrip"),"old aliases removed to allow re-enable");
            Check(items.IsSupersetOf(new[]{"VKiPT_Tasks","VKiPT_VisPane","VKiPT_MultiStripSettings","VKiPT_FindSelected","VKiPT_RotateAxis"}),"all old Loader mappings retained");
            var mergedPanels=new HashSet<string>(new[]{"Вид","Виды","Условные обозначения","Листы и виды","Другое"});
            var mergedItems=new HashSet<string>(new[]{"VKiPT_ViewNamingV2","Unknown"});
            RibbonSettingsPolicy.Migrate(mergedPanels,mergedItems,true);
            Check(mergedPanels.SetEquals(new[]{"Листы и виды","Другое"}),"old sheet/view panel preferences mapped once");
            Check(mergedItems.SetEquals(new[]{"VKiPT_SectionMenu","VKiPT_SystemLegend","Unknown"}),"old section/legend visibility preserved independently; rename always available");
            RibbonSettingsPolicy.Migrate(mergedPanels,mergedItems,true);
            Check(mergedItems.SetEquals(new[]{"VKiPT_SectionMenu","VKiPT_SystemLegend","Unknown"}),"merged ribbon migration is idempotent");
            var measurementPanels=new HashSet<string>(new[]{"Измерения — тест","Сети — тест"},StringComparer.Ordinal);
            var measurementItems=new HashSet<string>(new[]{"VKiPT_FindSelected"},StringComparer.Ordinal);
            RibbonSettingsPolicy.MigrateMeasurement(measurementPanels,measurementItems);
            Check(measurementPanels.SetEquals(new[]{"Сети — тест"})&&measurementItems.SetEquals(new[]{"VKiPT_FindSelected","VKiPT_Measurement3D"}),"promoted measurement panel hide migrates only its item; other panels and buttons preserved");
            RibbonSettingsPolicy.MigrateMeasurement(measurementPanels,measurementItems);
            Check(measurementItems.Count==2&&!measurementPanels.Contains("Инструменты"),"promoted measurement migration idempotent and does not hide shared Tools");
            var measurementShown=new HashSet<string>();
            RibbonSettingsPolicy.MigrateMeasurement(new HashSet<string>(),measurementShown);
            Check(measurementShown.Count==0,"promoted measurement defaults visible");

            var updated=RibbonSettingsPolicy.Updated(items,new[]{new KeyValuePair<string,bool>("VKiPT_FindSelected",true),new KeyValuePair<string,bool>("New",false)});
            Check(!updated.Contains("VKiPT_FindSelected")&&updated.Contains("Unknown")&&updated.Contains("New"),"only displayed keys edited");
            File.WriteAllText(p,"old panels");File.WriteAllText(i,"old items");
            byte[] oldP=File.ReadAllBytes(p),oldI=File.ReadAllBytes(i);
            Check(Fails(()=>LocalSettingsFiles.Save(new[]{W(new SettingsSnapshot(p),"new panels"),W(new SettingsSnapshot(i),"new items")},n=>{if(n==1)throw new IOException("injected failure");})),"second write failure surfaced");
            Check(File.ReadAllBytes(p).SequenceEqual(oldP)&&File.ReadAllBytes(i).SequenceEqual(oldI),"second write rollback restores exact bytes");
            Check(!Directory.EnumerateFiles(temp).Any(x=>x.EndsWith(".rollback")||x.EndsWith(".tmp")),"verified rollback cleans own staging");
            string missing=Path.Combine(temp,"missing");
            Check(Fails(()=>LocalSettingsFiles.Save(new[]{W(new SettingsSnapshot(missing),"new"),W(new SettingsSnapshot(i),"new")},n=>{if(n==1)throw new IOException("injected failure");})),"second failure with new first file surfaced");
            Check(!File.Exists(missing)&&File.ReadAllBytes(i).SequenceEqual(oldI),"rollback removes only newly created file");
            using(var gate=new FileStream(Path.Combine(temp,".wfas-settings-write.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                Check(Fails(()=>LocalSettingsFiles.Save(new[]{W(new SettingsSnapshot(p),"while locked")}))&&File.ReadAllBytes(p).SequenceEqual(oldP),"contended settings lock refuses overwrite");
            var stale=new SettingsSnapshot(p);File.WriteAllText(p,"external");
            Check(Fails(()=>LocalSettingsFiles.Save(new[]{W(stale,"new")}))&&File.ReadAllText(p)=="external","stale window rejected without overwrite");
            var staleLegacy=new SettingsSnapshot(missing,legacy);File.WriteAllText(legacy,"new legacy");
            Check(Fails(()=>LocalSettingsFiles.Save(new[]{W(staleLegacy,"stale migration")}))&&!File.Exists(missing),"stale legacy migration rejected");
            LocalSettingsFiles.Save(new[]{W(new SettingsSnapshot(p),"new panels"),W(new SettingsSnapshot(i),"new items")});
            Check(File.ReadAllLines(p).SequenceEqual(new[]{"new panels"})&&File.ReadAllLines(i).SequenceEqual(new[]{"new items"}),"successful batch verified");
            LocalSettingsFiles.Save(new[]{W(new SettingsSnapshot(p))});
            Check(File.ReadAllLines(p).Length==0,"empty hidden list stays canonical");
            var after=new SettingsSnapshot(i);
            Check(Fails(()=>LocalSettingsFiles.Save(new[]{W(after,"newer"),W(new SettingsSnapshot(p),"also newer")},n=>{if(n==1){File.WriteAllText(i,"other session");throw new IOException("external edit");}})),"concurrent modification on rollback reported");
            Check(File.ReadAllText(i)=="other session"&&Directory.EnumerateFiles(temp).Any(x=>x.EndsWith(".rollback")),"foreign changes untouched and recovery copy retained");
            StripPreferencesTests.Run(Check);
        }
        finally {Directory.Delete(temp,true);}
    }
}
