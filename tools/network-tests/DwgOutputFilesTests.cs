using System;
using System.IO;
using VKiPT.Utilities;
internal static class DwgOutputFilesTests
{
    internal static void Run(Action<bool,string> check)
    {
        string root=Path.Combine(Path.GetTempPath(),"WFAS_DWG_"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            string stage=Directory.CreateDirectory(Path.Combine(root,"stage")).FullName;
            File.WriteAllText(Path.Combine(stage,"plan.dwg"),"main");
            File.WriteAllText(Path.Combine(stage,"plan-xref.dwg"),"xref");
            File.WriteAllText(Path.Combine(root,"old.pcp"),"old");
            DwgOutputFiles.PublishFlat(stage,root);
            check(File.ReadAllText(Path.Combine(root,"plan.dwg"))=="main"&&File.ReadAllText(Path.Combine(root,"plan-xref.dwg"))=="xref"&&Directory.GetFiles(stage).Length==0,"DWG bundle flat, relative names preserved");
            check(File.ReadAllText(Path.Combine(root,"old.pcp"))=="old","DWG pre-existing sidecars untouched");
            File.WriteAllText(Path.Combine(stage,"PLAN.DWG"),"new");
            File.WriteAllText(Path.Combine(stage,"new-xref.dwg"),"xref");
            bool rejected=false;
            try{DwgOutputFiles.PublishFlat(stage,root);}catch(IOException){rejected=true;}
            check(rejected&&File.ReadAllText(Path.Combine(root,"plan.dwg"))=="main"&&File.Exists(Path.Combine(stage,"new-xref.dwg"))&&!File.Exists(Path.Combine(root,"new-xref.dwg")),"DWG case-insensitive collision leaves whole staged bundle");
            File.Delete(Path.Combine(stage,"PLAN.DWG"));
            Directory.CreateDirectory(Path.Combine(stage,"nested"));
            rejected=false;
            try{DwgOutputFiles.PublishFlat(stage,root);}catch(InvalidOperationException){rejected=true;}
            check(rejected&&File.Exists(Path.Combine(stage,"new-xref.dwg")),"DWG unexpected nested dependencies preserved");
            string recovery=Directory.CreateDirectory(Path.Combine(root,"recovery")).FullName;
            File.WriteAllText(Path.Combine(recovery,"a.dwg"),"a");
            File.WriteAllText(Path.Combine(recovery,"b-xref.dwg"),"b");
            rejected=false;string err=null;
            try
            {
                DwgOutputFiles.PublishFlat(recovery,root,(source,target)=>{
                    if(Path.GetDirectoryName(source)==recovery&&Path.GetFileName(source)=="b-xref.dwg")throw new IOException("simulated interrupted move");
                    File.Move(source,target);
                });
            }
            catch(IOException ex){rejected=true;err=ex.Message;}
            check(rejected&&err.Contains("возвращены")&&File.Exists(Path.Combine(recovery,"a.dwg"))&&File.Exists(Path.Combine(recovery,"b-xref.dwg"))&&!File.Exists(Path.Combine(root,"a.dwg")),"DWG interrupted publication restores previously moved members");
            rejected=false;
            try
            {
                DwgOutputFiles.PublishFlat(recovery,root,(source,target)=>{
                    if(Path.GetDirectoryName(source)==root||Path.GetFileName(source)=="b-xref.dwg")throw new IOException("blocked recovery move");
                    File.Move(source,target);
                });
            }
            catch(IOException ex){rejected=ex.Message.Contains(Path.Combine(root,"a.dwg"));}
            check(rejected&&File.Exists(Path.Combine(root,"a.dwg"))&&File.Exists(Path.Combine(recovery,"b-xref.dwg")),"DWG failed rollback reports exact destination file and preserves recovery bundle");
            string zero=Directory.CreateDirectory(Path.Combine(root,"zero-stage")).FullName;
            File.WriteAllText(Path.Combine(zero,"empty.dwg"),"");rejected=false;
            try{DwgOutputFiles.PublishFlat(zero,root);}catch(InvalidOperationException){rejected=true;}
            check(rejected&&File.Exists(Path.Combine(zero,"empty.dwg"))&&!File.Exists(Path.Combine(root,"empty.dwg")),"DWG empty main or xref member blocks publication");

        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
