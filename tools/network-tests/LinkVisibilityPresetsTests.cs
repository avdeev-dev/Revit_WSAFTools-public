using System;
using System.Collections.Generic;
using System.Linq;
using VKiPT.Utilities;

internal static class LinkVisibilityPresetsTests
{
    internal static void Run(Action<bool,string> check)
    {
        var entries=new List<LinkVisibilityPreset>();
        var group=new LinkVisibilityPreset{Scope="model-A",Name="АР | КР",States=new Dictionary<string,bool>{{"link-1",true},{"link-2",false}}};
        check(LinkVisibilityPresets.TrySave(entries,group),"link preset valid group");
        check(LinkVisibilityPresets.TrySave(entries,new LinkVisibilityPreset{Scope="model-B",Name=group.Name,States=group.States}),"link preset separate projects");
        check(LinkVisibilityPresets.TrySave(entries,new LinkVisibilityPreset{Scope="model-A",Name=group.Name,Profile=true,States=group.States}),"link preset separate profile kind");
        var legacy=LinkVisibilityPresets.Parse("v1\nG|bW9kZWwtQQ==|T2xkIGdyb3Vw|bGluay0x:1");
        check(legacy.Count==1&&legacy[0].Name=="Old group"&&legacy[0].WorksetStates.Count==0,"link preset v1 backward compatibility");
        var decoded=LinkVisibilityPresets.Parse(LinkVisibilityPresets.Store(entries));
        check(decoded.Count==3&&decoded[0].Name==group.Name&&!decoded[0].States["link-2"],"link preset unicode roundtrip and state");
        check(!LinkVisibilityPresets.ExactMembers(decoded[0],new[]{"link-1"}),"link preset reject missing member");
        check(LinkVisibilityPresets.ExactMembers(decoded[0],new[]{"link-1","link-2","new-link"}),"link preset preserve new links");
        check(LinkVisibilityPresets.Parse("v3\nbad").Count==0,"link preset unknown version fails closed");
        check(LinkVisibilityPresets.Parse("v1\nG|bad|bad|broken").Count==0,"link preset corrupt data fails closed");
        check(!LinkVisibilityPresets.TrySave(entries,new LinkVisibilityPreset{Scope="model-A",Name="  "}),"link preset reject empty name");
        check(LinkVisibilityPresets.TrySave(entries,group)&&entries.Count==3,"link preset explicit upsert");
        var expanded=new LinkVisibilityPreset{Scope="model-A",Name="Extended",Profile=true,States=new Dictionary<string,bool>{{"link-1",true},{"C:-2008044",false},{"F:filter-uid",true}}};
        check(LinkVisibilityPresets.TrySave(entries,expanded),"extended profile saved");
        var restored=LinkVisibilityPresets.Parse(LinkVisibilityPresets.Store(entries)).Single(x=>x.Name=="Extended");
        check(restored.States.Count==3&&!restored.States["C:-2008044"]&&restored.States["F:filter-uid"],"extended profile round trip");
        check(!LinkVisibilityPresets.ExactMembers(restored,new[]{"link-1","C:-2008044"}),"extended profile rejects missing attached filter");
        var worksetProfile=new LinkVisibilityPreset{Scope="model-A",Name="Worksets",Profile=true,
            WorksetStates=new Dictionary<string,int>{{"1",0},{"2",1},{"3",2}}};
        check(LinkVisibilityPresets.TrySave(entries,worksetProfile),"workset-only profile saved");
        var worksetRestored=LinkVisibilityPresets.Parse(LinkVisibilityPresets.Store(entries)).Single(x=>x.Name=="Worksets");
        check(worksetRestored.WorksetStates.Count==3&&worksetRestored.WorksetStates["1"]==0&&
            worksetRestored.WorksetStates["2"]==1&&worksetRestored.WorksetStates["3"]==2,"workset tri-state roundtrip");
        check(LinkVisibilityPresets.ExactWorksets(worksetRestored,new[]{"1","2","3","4"}),"new worksets are preserved");
        check(!LinkVisibilityPresets.ExactWorksets(worksetRestored,new[]{"1","2"}),"missing saved workset rejects profile");
        check(!LinkVisibilityPresets.TrySave(entries,new LinkVisibilityPreset{Scope="model-A",Name="Bad group",WorksetStates=new Dictionary<string,int>{{"1",1}}}),"link group cannot capture worksets");
    }
}
