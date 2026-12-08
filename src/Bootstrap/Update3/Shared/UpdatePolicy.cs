using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace WFAS.Update3
{
    public enum Channel { Alpha, Stable }
    public enum UpdateKind { None, Reject, Hot, NextStart, MigrationRequired, ChannelSwitch }
    // Identity alone is not proof of provenance. The package validator and
    // publisher policy must establish authenticity and verify the exact bytes.
    public sealed class ReleaseIdentity : IEquatable<ReleaseIdentity>
    {
        public string Product { get; }
        public int RevitYear { get; }
        public Version Version { get; }
        public Channel Channel { get; }
        public string ArchiveHash { get; }
        public string LoaderHash { get; }
        public string CoreHash { get; }
        public string DependencyHash { get; }
        public string BootstrapHash { get; }
        public int Contract { get; }
        public ReleaseIdentity(string product,int year,Version version,Channel channel,
            string archiveHash,string loaderHash,string coreHash,string dependencyHash,string bootstrapHash,int contract)
        {
            if(product!="WFAS_Tools"&&product!="PBCord"&&product!="WFAS_Calculations")throw new ArgumentException(nameof(product));
            if(year<2024||year>2027)throw new ArgumentOutOfRangeException(nameof(year));
            if(version==null||version.Build<0||version.Revision!=-1||version==new Version(0,0,0))throw new ArgumentException(nameof(version));
            if(!Enum.IsDefined(typeof(Channel),channel)||contract<1)throw new ArgumentException("channel or contract");
            Product=product;RevitYear=year;Version=version;Channel=channel;Contract=contract;
            ArchiveHash=RequireHash(archiveHash);LoaderHash=RequireHash(loaderHash);CoreHash=RequireHash(coreHash);
            DependencyHash=RequireHash(dependencyHash);BootstrapHash=RequireHash(bootstrapHash);
        }
        static string RequireHash(string value)
        {
            if(value==null||!Regex.IsMatch(value,@"\A[0-9a-fA-F]{64}\z"))throw new ArgumentException("SHA256");
            return value.ToLowerInvariant();
        }
        public bool SameProduct(ReleaseIdentity other)=>other!=null&&Product==other.Product&&RevitYear==other.RevitYear;
        public bool Equals(ReleaseIdentity other)=>SameProduct(other)&&Version==other.Version&&Channel==other.Channel&&
            ArchiveHash==other.ArchiveHash&&LoaderHash==other.LoaderHash&&CoreHash==other.CoreHash&&
            DependencyHash==other.DependencyHash&&BootstrapHash==other.BootstrapHash&&Contract==other.Contract;
        public override bool Equals(object other)=>Equals(other as ReleaseIdentity);
        public override int GetHashCode()=>StringComparer.Ordinal.GetHashCode(Key);
        // Keep Alpha legacy keys; qualify Stable to distinguish identical archive bytes across channels.
        public string Key=>Version.ToString(3)+"-"+ArchiveHash+(Channel==Channel.Stable?"-stable":"");
    }
    public static class UpdatePolicy
    {
        // verified includes identity, package and channel provenance; metadata
        // compatibility must be established without executing candidate code.
        public static UpdateKind Evaluate(ReleaseIdentity active,ReleaseIdentity candidate,Channel allowedChannel,
            bool verified, bool hotMetadataCompatible)
        {
            if(active==null||candidate==null||!active.SameProduct(candidate)||!verified||
                !Enum.IsDefined(typeof(Channel),allowedChannel)||candidate.Channel!=allowedChannel||active.Channel!=allowedChannel)return UpdateKind.Reject;
            if(candidate.Version==active.Version)return candidate.Equals(active)?UpdateKind.None:UpdateKind.Reject;
            if(candidate.Version<active.Version)return UpdateKind.Reject;
            if(candidate.BootstrapHash!=active.BootstrapHash)return UpdateKind.MigrationRequired;
            if((active.Product=="WFAS_Calculations"&&active.Contract!=2)||candidate.Contract!=active.Contract||
                candidate.LoaderHash!=active.LoaderHash||candidate.DependencyHash!=active.DependencyHash||
                candidate.CoreHash==active.CoreHash||!hotMetadataCompatible)return UpdateKind.NextStart;
            return UpdateKind.Hot;
        }
    }
    // Pure state transitions: callers must persist atomically under a process
    // lease and verify actual files before activation. Never unload Revit code
    // on the basis of a state transition alone.
    public sealed class VersionState
    {
        public ReleaseIdentity Active { get; }
        public ReleaseIdentity Previous { get; }
        public ReleaseIdentity Pending { get; }
        public ReleaseIdentity Trial { get; }
        public UpdateKind PendingKind { get; }
        public IReadOnlyList<string> BlockedKeys { get; }
        internal bool MixedChannels=>new[]{Previous,Pending,Trial}.Any(x=>x!=null&&x.Channel!=Active.Channel);
        public VersionState(ReleaseIdentity active,ReleaseIdentity previous=null,ReleaseIdentity pending=null,
            ReleaseIdentity trial=null,UpdateKind pendingKind=UpdateKind.None,IEnumerable<string> blockedKeys=null,bool allowMixedChannels=false)
        {
            Active=active??throw new ArgumentNullException(nameof(active));
            var all=new[]{previous,pending,trial}.Where(x=>x!=null).ToArray();
            if(all.Any(x=>!active.SameProduct(x)||x.BootstrapHash!=active.BootstrapHash||(!allowMixedChannels&&x.Channel!=active.Channel)))throw new ArgumentException("Cross-product, channel or bootstrap state");
            if(pending!=null&&trial!=null)throw new ArgumentException("Only one pending or trial");
            if((pending==null)==(pendingKind!=UpdateKind.None)||
                (pending!=null&&pendingKind!=UpdateKind.Hot&&pendingKind!=UpdateKind.NextStart&&pendingKind!=UpdateKind.ChannelSwitch))
                throw new ArgumentException("Invalid pending mode");
            if(pending!=null&&((pending.Channel!=active.Channel)!=(pendingKind==UpdateKind.ChannelSwitch)))throw new ArgumentException("Explicit channel switch required");
            if(pending!=null&&pendingKind!=UpdateKind.ChannelSwitch&&(pending.Version<=active.Version||UpdatePolicy.Evaluate(active,pending,pending.Channel,true,true)==UpdateKind.Reject||
                (pendingKind==UpdateKind.Hot&&UpdatePolicy.Evaluate(active,pending,pending.Channel,true,true)!=UpdateKind.Hot)))
                throw new ArgumentException("Invalid pending identity or mode");
            if(trial!=null&&trial.Channel==active.Channel&&trial.Version<=active.Version)throw new ArgumentException("Invalid trial identity");
            var keys=new[]{active,previous,pending,trial}.Where(x=>x!=null).Select(x=>x.Key).ToArray();
            if(keys.Distinct(StringComparer.Ordinal).Count()!=keys.Length)throw new ArgumentException("Duplicate protected version");
            var blocked=(blockedKeys??Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
            if(blocked.Any(x=>!StoredVersion.ValidKey(x)||keys.Contains(x,StringComparer.Ordinal)))
                throw new ArgumentException("Invalid blocked state");
            Previous=previous;Pending=pending;Trial=trial;PendingKind=pendingKind;
            BlockedKeys=Array.AsReadOnly(blocked);
        }
        public VersionState Stage(ReleaseIdentity candidate,Channel channel,bool verified,bool hotMetadataCompatible)
        {
            if(Trial!=null)throw new InvalidOperationException("Trial in progress");
            var kind=UpdatePolicy.Evaluate(Active,candidate,channel,verified,hotMetadataCompatible);
            if(kind!=UpdateKind.Hot&&kind!=UpdateKind.NextStart)throw new InvalidOperationException("Candidate not eligible");
            if(Previous!=null&&candidate.Channel==Previous.Channel&&candidate.Version==Previous.Version)throw new InvalidOperationException("Previously accepted version: use explicit rollback, not update");
            if(BlockedKeys.Contains(candidate.Key,StringComparer.Ordinal))throw new InvalidOperationException("Blocked candidate");
            if(Pending!=null){if(Pending.Equals(candidate)&&PendingKind==kind)return this;throw new InvalidOperationException("Pending already staged");}
            return new VersionState(Active,Previous,candidate,null,kind,BlockedKeys,MixedChannels);
        }
        // Explicitly approved different-channel package; fresh startup only.
        public VersionState StageChannelSwitch(ReleaseIdentity candidate,bool verified,bool explicitlyApproved)
        {
            if(!verified||!explicitlyApproved||candidate==null||!Active.SameProduct(candidate)||
                candidate.Channel==Active.Channel||candidate.BootstrapHash!=Active.BootstrapHash||
                candidate.Key==Active.Key||Trial!=null||Pending!=null||BlockedKeys.Contains(candidate.Key,StringComparer.Ordinal))
                throw new InvalidOperationException("Channel switch not eligible");
            var previous=Previous!=null&&Previous.Key==candidate.Key?null:Previous;
            return new VersionState(Active,previous,candidate,null,UpdateKind.ChannelSwitch,BlockedKeys,true);
        }
        // A hot revalidation failure must not retry on every Idling event.
        // The exact already staged package remains eligible for next startup.
        public VersionState DeferHot(ReleaseIdentity exact)
        {
            if(Trial!=null||Pending==null||!Pending.Equals(exact)||PendingKind!=UpdateKind.Hot)
                throw new InvalidOperationException("No exact hot pending package");
            return new VersionState(Active,Previous,Pending,null,UpdateKind.NextStart,BlockedKeys,MixedChannels);
        }
        public VersionState RejectPending(ReleaseIdentity exact)
        {
            if(Trial!=null||Pending==null||!Pending.Equals(exact))throw new InvalidOperationException("No exact pending package");
            return new VersionState(Active,Previous,blockedKeys:BlockedKeys.Concat(new[]{Pending.Key}),allowMixedChannels:MixedChannels);
        }
        public VersionState DiscardPending()
        {
            if(Trial!=null)throw new InvalidOperationException("Trial in progress");
            return new VersionState(Active,Previous,blockedKeys:BlockedKeys,allowMixedChannels:MixedChannels);
        }
        public VersionState BeginTrial(ReleaseIdentity reverified,Channel allowedChannel,bool verified,bool metadataCompatible,
            bool atNextStart,bool safeIdle)
        {
            if(Pending==null||!Pending.Equals(reverified)||Trial!=null)throw new InvalidOperationException("No exact pending package");
            if(PendingKind==UpdateKind.ChannelSwitch){
                if(!atNextStart||!verified||allowedChannel!=reverified.Channel)
                    throw new InvalidOperationException("Channel switch requires verified fresh startup");
                return new VersionState(Active,Previous,trial:Pending,blockedKeys:BlockedKeys,allowMixedChannels:true);
            }
            var kind=UpdatePolicy.Evaluate(Active,reverified,allowedChannel,verified,metadataCompatible);
            if(kind!=UpdateKind.Hot&&kind!=UpdateKind.NextStart)throw new InvalidOperationException("Revalidation failed");
            if(!atNextStart&&(!safeIdle||PendingKind!=UpdateKind.Hot||kind!=UpdateKind.Hot))
                throw new InvalidOperationException("Wait for safe idle or next startup");
            return new VersionState(Active,Previous,trial:Pending,blockedKeys:BlockedKeys,allowMixedChannels:MixedChannels);
        }
        public VersionState Confirm(ReleaseIdentity initialized)
        {
            if(Trial==null||!Trial.Equals(initialized))throw new InvalidOperationException("No exact trial acknowledgement");
            return new VersionState(Trial,Active,blockedKeys:BlockedKeys,allowMixedChannels:MixedChannels);
        }
        public VersionState RecoverInterruptedTrial()
        {
            if(Trial==null)return this;
            return new VersionState(Active,Previous,blockedKeys:BlockedKeys.Concat(new[]{Trial.Key}),allowMixedChannels:MixedChannels);
        }
        // Rollback means a previously accepted version, not a downloaded downgrade.
        // The adapter must independently verify files and require safe idle/start.
        public VersionState Rollback(ReleaseIdentity reverifiedPrevious,bool verified,bool atNextStart,bool safeHotRollback)
        {
            if(!verified||Trial!=null||Pending!=null||Previous==null||!Previous.Equals(reverifiedPrevious)||
                (!atNextStart&&(!safeHotRollback||(Active.Product=="WFAS_Calculations"&&Active.Contract!=2)||
                    Active.Channel!=Previous.Channel||Active.LoaderHash!=Previous.LoaderHash||Active.DependencyHash!=Previous.DependencyHash||Active.Contract!=Previous.Contract)))
                throw new InvalidOperationException("Rollback not eligible");
            return new VersionState(Previous,Active,blockedKeys:BlockedKeys,allowMixedChannels:MixedChannels);
        }
        // Recovery after a definite on-disk failure of an accepted version.
        // Caller verifies the exact previous files/approval and holds exclusive
        // ownership of the failed version. Never retain bad bytes as rollback.
        internal VersionState RecoverInvalidActive(ReleaseIdentity exactPrevious)
        {
            if(Trial!=null||Pending!=null||Previous==null||Previous.Channel!=Active.Channel||!Previous.Equals(exactPrevious))
                throw new InvalidOperationException("No safe accepted recovery target");
            return new VersionState(Previous,blockedKeys:BlockedKeys.Concat(new[]{Active.Key}));
        }
        public IEnumerable<string> ProtectedKeys()
        {
            return new[]{Active,Previous,Pending,Trial}.Where(x=>x!=null).Select(x=>x.Key);
        }
    }
    public sealed class StoredVersion
    {
        public string Key { get; }
        public long Bytes { get; }
        public bool OwnedAndValidated { get; }
        public bool InUse { get; }
        internal static bool ValidKey(string key)=>key!=null&&Regex.IsMatch(key,@"\A[0-9]+\.[0-9]+\.[0-9]+-[0-9a-f]{64}(-stable)?\z");
        public StoredVersion(string key,long bytes,bool ownedAndValidated,bool inUse)
        {
            if(!ValidKey(key)||bytes<0)throw new ArgumentException("Invalid owned version record");
            Key=key;Bytes=bytes;OwnedAndValidated=ownedAndValidated;InUse=inUse;
        }
    }
    public sealed class CleanupPlan
    {
        public const long SoftLimitBytes=50L*1024*1024;
        public IReadOnlyList<string> DeleteKeys { get; }
        public long RetainedBytes { get; }
        public bool OverSoftLimit=>RetainedBytes>SoftLimitBytes;
        internal CleanupPlan(string[] keys,long retained){DeleteKeys=Array.AsReadOnly(keys);RetainedBytes=retained;}
    }
    public static class StoragePolicy
    {
        // Planning only. Real deletion requires a lease, managed root and
        // ownership checks, no reparse points, renewed process/file-use checks.
        public static CleanupPlan Plan(VersionState state,IEnumerable<StoredVersion> records,bool exclusiveLease)
        {
            if(state==null||records==null)throw new ArgumentNullException();
            var items=records.ToArray();
            if(items.Any(x=>x==null)||items.Select(x=>x.Key).Distinct(StringComparer.Ordinal).Count()!=items.Length)
                throw new ArgumentException("Ambiguous inventory");
            var protect=new HashSet<string>(state.ProtectedKeys(),StringComparer.Ordinal);
            bool safe=exclusiveLease&&protect.All(k=>items.Any(x=>x.Key==k&&x.OwnedAndValidated));
            var remove=items.Where(x=>safe&&x.OwnedAndValidated&&!x.InUse&&!protect.Contains(x.Key)).Select(x=>x.Key).ToArray();
            var set=new HashSet<string>(remove,StringComparer.Ordinal);
            long total=0;foreach(var x in items.Where(x=>!set.Contains(x.Key)))total=checked(total+x.Bytes);
            return new CleanupPlan(remove,total);
        }
    }
}
