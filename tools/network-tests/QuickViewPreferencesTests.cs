using System;
using VKiPT.Utilities;

internal static class QuickViewPreferencesTests
{
    internal static void Run(Action<bool,string> check)
    {
        var set=QuickViewPreferences.Parse("");
        check(QuickViewPreferences.Toggle(set,"project-a","view-1"),"quick view favorite saved");
        check(QuickViewPreferences.Contains(set,"project-a","view-1"),"quick view favorite found");
        check(!QuickViewPreferences.Contains(set,"project-b","view-1"),"quick view isolated by project");
        check(QuickViewPreferences.Toggle(set,"project-b","view-1"),"quick view second project");
        var decoded=QuickViewPreferences.Parse(QuickViewPreferences.Store(set));
        check(decoded.Count==2&&decoded.SetEquals(set),"quick view round trip");
        check(QuickViewPreferences.Toggle(decoded,"project-a","view-1")&&!QuickViewPreferences.Contains(decoded,"project-a","view-1"),"quick view unpin");
        check(!QuickViewPreferences.Toggle(decoded,"bad|project","view-2"),"quick view reject malformed identity");
        check(QuickViewPreferences.Parse("v2\nproject-a|view-1").Count==0,"quick view reject unknown version");
    }
}
