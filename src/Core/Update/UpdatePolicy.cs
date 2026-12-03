using System;
using System.IO;
using System.Security.Cryptography;
namespace WFAS.HotUpdate
{
    public enum UpdateDecision { Reject, RestartRequired, WaitForIdle, Eligible }
    public static class UpdatePolicy
    {
        public static UpdateDecision Evaluate(bool identityMatches,bool hashMatches,bool newerVersion,bool contractMatches,bool loaderUnchanged,bool reviewedCoreOnly,bool idle)
        {
            if(!identityMatches||!hashMatches||!newerVersion) return UpdateDecision.Reject;
            if(!contractMatches||!loaderUnchanged||!reviewedCoreOnly) return UpdateDecision.RestartRequired;
            return idle?UpdateDecision.Eligible:UpdateDecision.WaitForIdle;
        }
        public static string Sha256(Stream stream)
        {
            if(stream==null) throw new ArgumentNullException(nameof(stream));
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
    }
}
