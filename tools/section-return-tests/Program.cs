using System;
using System.Linq;
using VKiPT.Utilities;

static class Program
{
    static void Check(bool success,string label)
    {
        if(!success)throw new Exception("FAIL: "+label);
        Console.WriteLine("PASS: "+label);
    }
    static bool Reject(Action test){try{test();return false;}catch(FormatException){return true;}}
    static SectionReturnPolicy.MarkerEvidence Mark(long id,bool examined,bool proven)=>new SectionReturnPolicy.MarkerEvidence{Id=id,Examined=examined,DependsOnSection=proven};
    static void Main()
    {
        string key=SectionReturnPolicy.ProjectKey("central",@"\\Server\Shared\Model.rvt","UID-1");
        Check(key.Length==64&&key==SectionReturnPolicy.ProjectKey("CENTRAL",@"//server/shared/model.rvt","UID-1"),"central project path case/slash normalized");
        Check(key!=SectionReturnPolicy.ProjectKey("file",@"\\Server\Shared\Model.rvt","UID-1"),"local and central namespaces cannot collide");
        Check(key!=SectionReturnPolicy.ProjectKey("central",@"\\Server\Shared\Copy.rvt","UID-1"),"same project UID at a different path cannot silently share settings");
        Check(key!=SectionReturnPolicy.ProjectKey("central",@"\\Server\Shared\Model.rvt","UID-2"),"replaced project at same path does not inherit bindings");
        Check(SectionReturnPolicy.ProjectKey("file","","UID-1")==""&&SectionReturnPolicy.ProjectKey("file","A.rvt","")=="","unsaved or unidentified project cannot create binding");
        var legacy=SectionReturnPolicy.ReadLegacy(new[]{"0\tМой разрез\tРазрез А","3\t\tРазрез Б","9\tx\ty","bad"});
        Check(legacy[0].Caption=="Мой разрез"&&legacy[0].Name=="Разрез А"&&legacy[0].UniqueId=="","legacy name remains unresolved hint and caption preserved");
        Check(legacy.Length==4&&legacy[3].Caption=="Вернуть разрез 4"&&legacy[3].Name=="Разрез Б","legacy invalid rows ignored and default caption preserved");
        legacy[0].UniqueId="actual-view-UID";legacy[0].Caption="Подпись\tс пробелом";legacy[0].Name="Переименование\nразреза";
        var lines=SectionReturnPolicy.WriteScoped(key,legacy);
        var read=SectionReturnPolicy.ReadScoped(key,lines);
        Check(read[0].UniqueId==legacy[0].UniqueId&&read[0].Caption==legacy[0].Caption&&read[0].Name==legacy[0].Name,"versioned scoped file round-trips text and unique identity");
        Check(read[3].UniqueId==""&&read[3].Name==legacy[3].Name,"saving unrelated slots never turns a legacy name into a target");
        Check(Reject(()=>SectionReturnPolicy.ReadScoped(key+"X",lines)),"wrong model file fails closed");
        Check(Reject(()=>SectionReturnPolicy.ReadScoped(key,lines.Take(4))),"incomplete config rejected");
        var duplicate=lines.ToArray();duplicate[4]=duplicate[1];
        Check(Reject(()=>SectionReturnPolicy.ReadScoped(key,duplicate)),"duplicate binding index rejected");
        var malformed=lines.ToArray();malformed[1]="0\t%%%\t\t";
        Check(Reject(()=>SectionReturnPolicy.ReadScoped(key,malformed)),"corrupt base64 rejected");
        Check(SectionReturnPolicy.ResolveMarker(new[]{Mark(202,true,false)})==null,"unique same-name marker without dependency rejected");
        Check(SectionReturnPolicy.ResolveMarker(new[]{Mark(10,true,false),Mark(20,true,true)})==20,"one positively verified marker selected over unrelated reference");
        Check(SectionReturnPolicy.ResolveMarker(new[]{Mark(10,true,true),Mark(20,true,true)})==null,"two verified markers ambiguous");
        Check(SectionReturnPolicy.ResolveMarker(new[]{Mark(10,true,true),Mark(20,false,false)})==null,"unreadable candidate prevents uniqueness proof");
        Check(SectionReturnPolicy.ResolveMarker(Array.Empty<SectionReturnPolicy.MarkerEvidence>())==null,"missing marker rejected");
        Check(SectionReturnPolicy.ResolveMarker(new[]{Mark(3000000001L,true,true)})==3000000001L,"64-bit Revit element IDs preserved");
    }
}
