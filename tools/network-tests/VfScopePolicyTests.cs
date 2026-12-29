using System;
using System.Linq;
using VKiPT.Utilities;

internal static class VfScopePolicyTests
{
    static VfViewScopeFact V(long id,long template=-1,long primary=-1,bool isTemplate=false,params long[] filters)=>
        new VfViewScopeFact{Id=id,TemplateId=template,PrimaryId=primary,IsTemplate=isTemplate,FilterIds=filters};

    internal static void Run(Action<bool,string> check)
    {
        var views=new[]{V(1,10,-1,false,100),V(2,10,-1,false,100,101),V(3,-1,1,false),V(4,-1,-1,false,101),V(10,-1,-1,true,100)};
        var a=VfScopePolicy.ExternalEffects(views,new[]{1L},new[]{100L});
        check(a.Any(x=>x.Kind==VfScopeConflictKind.SharedFilter&&x.ViewId==2&&x.RelatedId==100),"filter scope blocks existing definition used by unselected ordinary view");
        check(a.Any(x=>x.Kind==VfScopeConflictKind.SharedFilter&&x.ViewId==10),"filter scope includes unselected template filter use");
        check(a.Any(x=>x.Kind==VfScopeConflictKind.DependentView&&x.ViewId==3),"filter scope blocks primary with excluded dependent view");
        check(VfScopePolicy.ExternalEffects(views,new[]{3L},Array.Empty<long>()).Any(x=>x.Kind==VfScopeConflictKind.DependentView&&x.ViewId==1),"filter scope blocks dependent with excluded primary");
        check(VfScopePolicy.ExternalEffects(views,new[]{10L},Array.Empty<long>()).Count(x=>x.Kind==VfScopeConflictKind.Template)==2,"filter scope blocks selected template with excluded assigned views");
        check(VfScopePolicy.ExternalEffects(views,new[]{1L,3L},Array.Empty<long>()).Count==0,"filter scope permits explicit complete primary/dependent group");
        check(VfScopePolicy.ExternalEffects(views,new[]{1L,2L,3L,10L},new[]{100L}).Count==0,"filter scope permits all users of definition and leaves unrelated filter alone");
        check(VfScopePolicy.ExternalEffects(views,new[]{1L,2L,3L,10L},new[]{100L,101L}).Any(x=>x.ViewId==4&&x.RelatedId==101),"filter scope checks inverse/rest definition too");
        check(VfScopePolicy.ExternalEffects(views,new[]{4L},Array.Empty<long>()).Count==0,"filter scope unrelated active view allowed for new definition");
        bool invalid=false;try{VfScopePolicy.ExternalEffects(views,new[]{999L},Array.Empty<long>());}catch(InvalidOperationException){invalid=true;}
        check(invalid,"filter scope stale target rejected");
        invalid=false;try{VfScopePolicy.ExternalEffects(views,Array.Empty<long>(),Array.Empty<long>());}catch(InvalidOperationException){invalid=true;}
        check(invalid,"filter scope empty selection rejected");
    }
}
