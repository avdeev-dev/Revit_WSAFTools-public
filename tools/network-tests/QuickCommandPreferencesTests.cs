using System;
using System.Linq;
using VKiPT.Utilities;

internal static class QuickCommandPreferencesTests
{
    internal static void Run(Action<bool,string> check)
    {
        check(QuickCommandPreferences.HiddenButtons("",false).Contains("quick-commands"),"command search hidden by default");
        check(!QuickCommandPreferences.HiddenButtons("mine",true).Contains("quick-commands"),"explicit command search opt-in");
        check(QuickCommandPreferences.HiddenButtons("mine|quick-commands",true).Contains("quick-commands"),"explicit hidden search stays hidden");
        check(!QuickCommandPreferences.HiddenButtons("",false).Contains("quick-favorites"),"favorites remain visible by default");
        var ids=QuickCommandPreferences.Parse("VKiPT_Section\r\nVKiPT_AutoTag\nVKiPT_Section\nforeign\nVKiPT_bad|id",64);
        check(ids.SequenceEqual(new[]{"VKiPT_Section","VKiPT_AutoTag"}),"quick commands deduplicate and reject malformed names");
        check(QuickCommandPreferences.Parse(QuickCommandPreferences.Store(ids),64).SequenceEqual(ids),"quick commands preserve favorite order");
        check(QuickCommandPreferences.Toggle(ids,"VKiPT_Section",64).SequenceEqual(new[]{"VKiPT_AutoTag"}),"quick commands unpin");
        check(QuickCommandPreferences.Toggle(ids,"VKiPT_AutoDim",2).SequenceEqual(ids),"quick commands bound favorites");
        check(QuickCommandPreferences.Remember(ids,"VKiPT_AutoTag",2).SequenceEqual(new[]{"VKiPT_AutoTag","VKiPT_Section"}),"quick commands move recent to front");
        check(QuickCommandPreferences.Remember(ids,"VKiPT_AutoDim",2).SequenceEqual(new[]{"VKiPT_AutoDim","VKiPT_Section"}),"quick commands bound recents");
        check(QuickCommandPreferences.Matches("МАРКИ вид","Марки","Оформление","На виде"),"quick commands multiword case-insensitive search");
        check(!QuickCommandPreferences.Matches("марки уклон","Марки","Оформление","На виде"),"quick commands require all search terms");
        check(QuickCommandPreferences.Matches("  ",""),"quick commands blank search matches");
    }
}
