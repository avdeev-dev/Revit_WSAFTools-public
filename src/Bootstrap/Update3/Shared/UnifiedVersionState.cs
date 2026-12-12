using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace WFAS.Update3
{
    // Pure transitions. Files must be independently verified by the transaction
    // and the host must prove the correct startup/idle context.
    public sealed class UnifiedVersionState
    {
        public UnifiedReleaseDescriptor Active { get; }
        public UnifiedReleaseDescriptor Previous { get; }
        public UnifiedReleaseDescriptor Pending { get; }
        public UnifiedReleaseDescriptor Trial { get; }
        public UpdateKind PendingKind { get; }
        public IReadOnlyList<string> BlockedKeys { get; }
        public UnifiedVersionState(UnifiedReleaseDescriptor active,UnifiedReleaseDescriptor previous=null,
            UnifiedReleaseDescriptor pending=null,UnifiedReleaseDescriptor trial=null,
            UpdateKind pendingKind=UpdateKind.None,IEnumerable<string> blockedKeys=null)
        {
            Active=active??throw new ArgumentNullException(nameof(active));
            var all=new[]{active,previous,pending,trial}.Where(x=>x!=null).ToArray();
            if(all.Any(x=>!active.SameProduct(x)||x.BootstrapHash!=active.BootstrapHash)||
                all.Select(x=>x.Version).Distinct().Count()!=all.Length)
                throw new ArgumentException("Wrong target, bootstrap or duplicate version");
            if(pending!=null&&trial!=null)throw new ArgumentException("Only one pending or trial");
            if(pending==null?pendingKind!=UpdateKind.None:
                pendingKind!=UpdateKind.Hot&&pendingKind!=UpdateKind.NextStart)
                throw new ArgumentException("Invalid pending mode");
            if(pending!=null){
                var k=UnifiedUpdatePolicy.Evaluate(active,pending,true,true);
                if((k!=UpdateKind.Hot&&k!=UpdateKind.NextStart)||(pendingKind==UpdateKind.Hot&&k!=UpdateKind.Hot))
                    throw new ArgumentException("Invalid pending update");
            }
            if(trial!=null&&trial.Version<=active.Version)throw new ArgumentException("Invalid trial version");
            var blocked=(blockedKeys??Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
            if(blocked.Any(k=>!ValidKey(k)||all.Any(d=>k.StartsWith(d.Version.ToString(3)+"-",StringComparison.Ordinal))))
                throw new ArgumentException("Invalid blocked identity");
            Previous=previous;Pending=pending;Trial=trial;PendingKind=pendingKind;
            BlockedKeys=Array.AsReadOnly(blocked);
        }
        internal static bool ValidKey(string key)=>key!=null&&Regex.IsMatch(key,@"\A[0-9]+\.[0-9]+\.[0-9]+-[0-9a-f]{64}\z");
        public UnifiedVersionState Stage(UnifiedReleaseDescriptor candidate,bool verified,bool compatible)
        {
            if(Trial!=null)throw new InvalidOperationException("Trial in progress");
            var kind=UnifiedUpdatePolicy.Evaluate(Active,candidate,verified,compatible);
            if(kind!=UpdateKind.Hot&&kind!=UpdateKind.NextStart)throw new InvalidOperationException("Candidate not eligible");
            // After a deliberate rollback Previous may be newer than Active.
            // Permit re-installation of that exact verified release, but never
            // substitute another archive/commit under the same version.
            bool retryPrevious=Previous!=null&&Previous.Version==candidate.Version;
            if(retryPrevious&&!Previous.Equals(candidate))
                throw new InvalidOperationException("Previous version identity mismatch");
            if(BlockedKeys.Any(k=>k.StartsWith(candidate.Version.ToString(3)+"-",StringComparison.Ordinal)))
                throw new InvalidOperationException("Failed version blocked");
            if(Pending!=null){
                if(Pending.Equals(candidate)&&PendingKind==kind)return this;
                throw new InvalidOperationException("Pending already staged");
            }
            // Pending (then Trial) owns this target until confirmation; the
            // accepted Active remains intact and becomes the rollback target.
            return new UnifiedVersionState(Active,retryPrevious?null:Previous,candidate,null,kind,BlockedKeys);
        }
        public UnifiedVersionState DeferHot(UnifiedReleaseDescriptor exact)
        {
            if(Trial!=null||Pending==null||!Pending.Equals(exact)||PendingKind!=UpdateKind.Hot)
                throw new InvalidOperationException("No exact hot pending");
            return new UnifiedVersionState(Active,Previous,Pending,null,UpdateKind.NextStart,BlockedKeys);
        }
        public UnifiedVersionState RejectPending(UnifiedReleaseDescriptor exact)
        {
            if(Trial!=null||Pending==null||!Pending.Equals(exact))throw new InvalidOperationException("No exact pending");
            return new UnifiedVersionState(Active,Previous,blockedKeys:BlockedKeys.Concat(new[]{Pending.Key}));
        }
        public UnifiedVersionState DiscardPending()
        {
            if(Trial!=null)throw new InvalidOperationException("Trial in progress");
            return new UnifiedVersionState(Active,Previous,blockedKeys:BlockedKeys);
        }
        public UnifiedVersionState BeginTrial(UnifiedReleaseDescriptor exact,bool verified,bool compatible,bool atNextStart,bool safeIdle)
        {
            if(Pending==null||!Pending.Equals(exact)||Trial!=null)throw new InvalidOperationException("No exact pending");
            var k=UnifiedUpdatePolicy.Evaluate(Active,exact,verified,compatible);
            if(k!=UpdateKind.Hot&&k!=UpdateKind.NextStart)throw new InvalidOperationException("Revalidation failed");
            if(!atNextStart&&(!safeIdle||PendingKind!=UpdateKind.Hot||k!=UpdateKind.Hot))
                throw new InvalidOperationException("Wait for safe idle or next startup");
            return new UnifiedVersionState(Active,Previous,trial:Pending,blockedKeys:BlockedKeys);
        }
        public UnifiedVersionState Confirm(UnifiedReleaseDescriptor exact)
        {
            if(Trial==null||!Trial.Equals(exact))throw new InvalidOperationException("No exact trial acknowledgement");
            return new UnifiedVersionState(Trial,Active,blockedKeys:BlockedKeys);
        }
        public UnifiedVersionState RecoverInterruptedTrial()
            =>Trial==null?this:new UnifiedVersionState(Active,Previous,blockedKeys:BlockedKeys.Concat(new[]{Trial.Key}));
        public UnifiedVersionState Rollback(UnifiedReleaseDescriptor exact,bool verified,bool atNextStart,bool safeHot)
        {
            if(!verified||Trial!=null||Pending!=null||Previous==null||!Previous.Equals(exact)||
                (!atNextStart&&(!safeHot||(Active.Product=="WFAS_Calculations"&&Active.Contract!=2)||
                Active.LoaderHash!=Previous.LoaderHash||Active.DependencyHash!=Previous.DependencyHash||Active.Contract!=Previous.Contract)))
                throw new InvalidOperationException("Rollback not eligible");
            return new UnifiedVersionState(Previous,Active,blockedKeys:BlockedKeys);
        }
        internal UnifiedVersionState RecoverInvalidActive(UnifiedReleaseDescriptor exact)
        {
            if(Trial!=null||Pending!=null||Previous==null||!Previous.Equals(exact))
                throw new InvalidOperationException("No safe accepted recovery target");
            return new UnifiedVersionState(Previous,blockedKeys:BlockedKeys.Concat(new[]{Active.Key}));
        }
        public IEnumerable<string> ProtectedKeys()
            =>new[]{Active,Previous,Pending,Trial}.Where(x=>x!=null).Select(x=>x.Key);
    }

    public static class UnifiedStateCodec
    {
        public const int MaxBytes=128*1024;
        public const string Schema="WFAS-UPDATE-3-STATE-1";
        internal static string Identity(UnifiedReleaseDescriptor d)
        {
            if(d==null)return "-";
            var rows=Encoding.ASCII.GetString(d.Encode()).Split('\n');
            return rows[2]+"|"+rows[3];
        }
        internal static UnifiedReleaseDescriptor ParseIdentity(string line)
        {
            if(line=="-")return null;
            var p=line.Split('|');
            if(p.Length!=10)throw new InvalidDataException("Unified stored identity");
            var d=UnifiedReleaseDescriptor.Decode(Encoding.ASCII.GetBytes(UnifiedReleaseDescriptor.Schema+"\nv"+p[3]+"\n"+p[0]+"\n"+string.Join("|",p.Skip(1))+"\n"));
            if(Identity(d)!=line)throw new InvalidDataException("Noncanonical stored identity");
            return d;
        }
        public static byte[] Encode(UnifiedVersionState state)
        {
            if(state==null)throw new ArgumentNullException(nameof(state));
            var rows=new[]{Schema,Identity(state.Active),Identity(state.Previous),Identity(state.Pending),
                Identity(state.Trial),state.PendingKind.ToString()}.Concat(state.BlockedKeys.OrderBy(x=>x,StringComparer.Ordinal));
            var bytes=Encoding.ASCII.GetBytes(string.Join("\n",rows)+"\n");
            if(bytes.Length>MaxBytes)throw new InvalidDataException("State size");
            return bytes;
        }
        public static UnifiedVersionState Decode(byte[] bytes)
        {
            var rows=StateCodec.Text(bytes,MaxBytes).Split('\n');
            if(rows.Length<7||rows[0]!=Schema||!Enum.TryParse(rows[5],false,out UpdateKind mode))
                throw new InvalidDataException("Unified state schema");
            var state=new UnifiedVersionState(ParseIdentity(rows[1]),ParseIdentity(rows[2]),ParseIdentity(rows[3]),
                ParseIdentity(rows[4]),mode,rows.Skip(6).Take(rows.Length-7));
            if(!Encode(state).SequenceEqual(bytes))throw new InvalidDataException("Noncanonical unified state");
            return state;
        }
    }
}
