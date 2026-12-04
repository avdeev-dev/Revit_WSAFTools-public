using System;
using WFAS.HotUpdate;
namespace System.Runtime.CompilerServices { internal static class IsExternalInit {} }
namespace WFAS.Tools.Metadata48
{
    public static class Check
    {
        public static bool Verify(byte[] active,byte[] candidate,string fingerprint,string hash,
            string activeVersion,string targetVersion,bool rollback)
        {
            var baseline=HotContractPeGate.InspectCore(active,"WFAS_Tools","2024",fingerprint,null,null);
            if(baseline.Version!=Version.Parse(activeVersion)||!string.Equals(baseline.Digest,hash,StringComparison.OrdinalIgnoreCase))return false;
            var target=Version.Parse(targetVersion);
            if(rollback?target>=baseline.Version:target<=baseline.Version)return false;
            var next=HotContractPeGate.InspectCore(candidate,"WFAS_Tools","2024",fingerprint,baseline,rollback?null:baseline.Version);
            return next.Version==target;
        }
    }
}
