using VKiPT.Utilities.Shared;
internal static class CommandStripStateTests
{
    internal static void Run(System.Action<bool,string> check)
    {
        var empty=CommandStripState.Parse(null);
        check(!empty.Tasks&&!empty.Visibility,"empty command strip state defaults off");
        var both=new CommandStripState(true,true);
        check(both.ToStorage()=="v1|1|1","both command strips serialize");
        var bothRead=CommandStripState.Parse(both.ToStorage());
        check(bothRead.Tasks&&bothRead.Visibility,"both command strips restore");
        var taskOnly=CommandStripState.Parse("v1|1|0");
        check(taskOnly.Tasks&&!taskOnly.Visibility,"task strip restores independently");
        var visibilityOnly=CommandStripState.Parse("v1|0|1");
        check(!visibilityOnly.Tasks&&visibilityOnly.Visibility,"visibility strip restores independently");
        var invalid=CommandStripState.Parse("v2|1|1");
        check(!invalid.Tasks&&!invalid.Visibility,"unknown state version fails closed");
    }
}
