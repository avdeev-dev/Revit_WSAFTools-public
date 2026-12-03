using System;
using System.Collections.Generic;
using VKiPT.Utilities;
internal static class VisLinkNameTests
{
    internal static void Run(Action<bool,string> check)
    {
        string a="89-ОПР-300.00-К00.С00-ВК_SMNX-PR_R24.rvt",b="89-ОПР-300.00-К99.С99-ВК_SMNX-PR_R24.rvt";
        check(VisLinkNames.Automatic(a)=="ВК","automatic discipline");
        check(VisLinkNames.Automatic("Other.rvt (#2)")=="Other (#2)","fallback filename");
        var aliases=new Dictionary<string,string>{{a,"ВК — корпус 1"}};
        check(VisLinkNames.Display(a,aliases)=="ВК — корпус 1"&&VisLinkNames.Display(b,aliases)=="ВК","custom alias");
        aliases.Clear();var labels=VisLinkNames.Labels(new[]{b,a},aliases);
        check(labels[a]=="ВК"&&labels[b]=="ВК · 2","stable disambiguation");
        string encoded=VisLinkNames.Encode(a,"ВК — корпус 1");
        check(VisLinkNames.Decode(encoded,out var key,out var value)&&key==a&&value=="ВК — корпус 1","alias roundtrip");
        check(!VisLinkNames.Decode("AL\t!\t!",out _,out _),"malformed alias ignored");
        bool reject=false;try{VisLinkNames.Clean("line\nnext");}catch(ArgumentException){reject=true;}check(reject,"line break rejected");
        check(VisLinkNames.Clean("  ")=="","empty alias resets");
    }
}
