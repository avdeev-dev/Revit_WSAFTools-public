using System;
using VKiPT.Utilities.Shared;
internal static class PipeSpacingOptionsTests
{
    internal static void Run(Action<bool,string> check)
    {
        var defaults=PipeSpacingOptionsCodec.Defaults;
        check(defaults.GapMillimeters==200&&defaults.MoveConnected&&defaults.MoveGroups&&
              !defaults.MoveWholeRun&&defaults.ChooseFixedPipe,"safe pipe spacing defaults");
        var saved=new PipeSpacingOptions(275,true,false,true,false);
        var decoded=PipeSpacingOptionsCodec.Decode(PipeSpacingOptionsCodec.Encode(saved));
        check(Math.Abs(decoded.GapMillimeters-275)<1e-9&&decoded.MoveConnected&&!decoded.MoveGroups&&
              decoded.MoveWholeRun&&!decoded.ChooseFixedPipe,"pipe spacing settings roundtrip");
        var noConnected=new PipeSpacingOptions(150,false,true,true,true);
        var normalized=PipeSpacingOptionsCodec.Decode(PipeSpacingOptionsCodec.Encode(noConnected));
        check(!normalized.MoveConnected&&!normalized.MoveWholeRun,"whole-run option requires connected movement");
        var invalid=PipeSpacingOptionsCodec.Decode("v1|NaN|1|1|0|1");
        check(invalid.GapMillimeters==200&&invalid.ChooseFixedPipe,"invalid pipe spacing settings fall back to defaults");
        check(PipeSpacingOptionsCodec.Decode("v2|250|1|1|0|0").ChooseFixedPipe,
              "unknown pipe spacing settings version fails closed");
    }
}
