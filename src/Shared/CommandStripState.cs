namespace VKiPT.Utilities.Shared
{
    internal struct CommandStripState
    {
        internal readonly bool Tasks;
        internal readonly bool Visibility;

        internal CommandStripState(bool tasks,bool visibility)
        {
            Tasks=tasks;
            Visibility=visibility;
        }

        internal static CommandStripState Parse(string value)
        {
            if(string.IsNullOrWhiteSpace(value))return new CommandStripState(false,false);
            var parts=value.Trim().Split('|');
            if(parts.Length!=3||parts[0]!="v1")return new CommandStripState(false,false);
            return new CommandStripState(parts[1]=="1",parts[2]=="1");
        }

        internal string ToStorage()=>"v1|"+(Tasks?"1":"0")+"|"+(Visibility?"1":"0");
    }
    // Primitive monotonic deadline shared by the Core request and Loader pump.
    internal static class CommandStripIdlePolicy
    {
        internal const string Key="VKiPT.CommandStrip.IdleDeadline";
        internal static long Deadline(long now,long frequency)=>now+frequency*3;
        internal static bool NeedsIdle(long now,long deadline,long frequency)=>
            frequency>0&&deadline>now&&deadline-now<=frequency*4;
    }
}
