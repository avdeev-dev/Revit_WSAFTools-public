using System;
using System.IO;
using System.Linq;
using VKiPT.Utilities;
internal static class QuickTaskSmoke
{
    static int checks;
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS quick task "+name);}
    static bool Reject(Action action){try{action();return false;}catch(InvalidOperationException){return true;}catch(System.Runtime.Serialization.SerializationException){return true;}}
    internal static void Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"wfas-quick-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"tasks.json");
        try
        {
            var today=new DateTime(2026,12,6);
            var t=new TaskItem{Id="task1",Title="original",Notes="notes",Assignee="engineer",Author="author",Due="2026-12-01",DueTime="15:30",Modified="2026-12-01T10:00:00.000"};
            var other=new TaskItem{Id="other",Title="other",Modified=t.Modified};
            TaskStore.Save(file,new[]{t,other});
            var later=TaskStore.EditExisting(file,t.Id,t.Modified,true,"ENGINEER",false,today);
            Check(later.Due=="2026-12-07"&&later.DueTime=="15:30"&&!later.Done,"postpone overdue preserves time");
            Check(later.Title=="original"&&later.Notes=="notes"&&TaskStore.Load(file).Count==2,"preserves fields and other tasks");
            Check(Reject(()=>TaskStore.EditExisting(file,t.Id,t.Modified,true,"engineer",true,today)),"rejects stale snapshot");
            Check(Reject(()=>TaskStore.EditExisting(file,t.Id,later.Modified,true,"other",true,today)),"rejects changed assignment");
            Check(Reject(()=>TaskStore.EditExisting(file,"missing",later.Modified,false,"engineer",true,today)),"does not recreate missing");
            var future=TaskStore.EditExisting(file,t.Id,later.Modified,true,"engineer",false,today);
            Check(future.Due=="2026-12-08","postpone future date by one day");
            var done=TaskStore.EditExisting(file,t.Id,future.Modified,true,"engineer",true,today);
            Check(done.Done&&!string.IsNullOrEmpty(done.DoneAt)&&TaskStore.Load(file).Single(x=>x.Id==t.Id).Done,"complete persists");
            Check(Reject(()=>TaskStore.EditExisting(file,t.Id,done.Modified,true,"engineer",false,today)),"rejects completed task");
            File.WriteAllText(file,"not json");
            Check(Reject(()=>TaskStore.EditExisting(file,t.Id,done.Modified,false,"engineer",true,today))&&File.ReadAllText(file)=="not json","corrupt input not rewritten");
            Console.WriteLine("PASS "+checks+" quick task assertions; temporary files only");
        }
        finally{Directory.Delete(dir,true);}
    }
}