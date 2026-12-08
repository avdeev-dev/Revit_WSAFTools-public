using System;
using System.IO;

namespace WFAS.Update3
{
    public enum StartupMode { Accepted, Trial, Recovered, Deferred }
    // Host-independent startup selection. The Revit adapter supplies its own
    // approved-source/metadata policy and invokes the selected loader in the
    // Revit startup context. This class never loads assemblies itself.
    public sealed class BootstrapCoordinator
    {
        readonly VersionStore store;
        readonly Channel channel;
        readonly bool allowChannelSwitch;
        readonly string bootstrapHash;
        readonly Func<ReleaseIdentity,string,bool> approve;
        public BootstrapCoordinator(VersionStore store,Channel channel,string installedBootstrapHash,
            Func<ReleaseIdentity,string,bool> approve,bool allowChannelSwitch=false)
        {
            this.store=store??throw new ArgumentNullException(nameof(store));
            if(!Enum.IsDefined(typeof(Channel),channel))throw new ArgumentException(nameof(channel));
            if(installedBootstrapHash==null||!System.Text.RegularExpressions.Regex.IsMatch(installedBootstrapHash,@"\A[0-9a-f]{64}\z"))
                throw new ArgumentException("Installed Bootstrap SHA256 required");
            this.channel=channel;this.allowChannelSwitch=allowChannelSwitch;bootstrapHash=installedBootstrapHash;
            this.approve=approve??throw new ArgumentNullException(nameof(approve));
        }
        bool Approved(ReleaseIdentity id,string loader)
        {
            // Channel changes are explicit migration operations, not a
            // reason to silently launch a prerelease in a Stable session.
            return id.Channel==channel&&id.BootstrapHash==bootstrapHash&&approve(id,loader);
        }
        public BootstrapSession Prepare()
        {
            using(var tx=store.Open()){
                var state=tx.ReadState();
                var active=state.Active;
                string activeLoader=null;
                StartupMode mode=StartupMode.Accepted;
                try{
                    activeLoader=tx.VerifiedLoader(active);
                }catch(Exception ex) when(ex is InvalidDataException||ex is FileNotFoundException||ex is DirectoryNotFoundException||ex is BadImageFormatException){
                    // Do not treat temporary access/sharing failures as corruption.
                    // Never guess a version from directory names or switch channels.
                    if(state.Trial!=null||state.Pending!=null||state.Previous==null)throw;
                    var previous=state.Previous;
                    string previousLoader=tx.VerifiedLoader(previous);
                    if(!Approved(previous,previousLoader))throw new InvalidDataException("Recovery version not approved");
                    state=tx.RecoverInvalidActive(previous);
                    active=state.Active;activeLoader=previousLoader;mode=StartupMode.Recovered;
                }
                if(!Approved(active,activeLoader))throw new InvalidDataException("Accepted startup version not approved");
                if(state.Trial!=null){
                    // Prepare and the future hot adapter must pin the trial
                    // under the store transaction before running any code.
                    // An exclusive pin is therefore proof no cooperating
                    // trial host is running. No guessed PID or timeout.
                    if(tx.TryRecoverUnpinnedTrial()){
                        state=tx.ReadState();mode=StartupMode.Recovered;
                    }else mode=StartupMode.Deferred;
                }
                if(state.Pending!=null){
                    var pending=state.Pending;string loader=null;bool permitted=false;
                    try{
                        loader=tx.VerifiedLoader(pending);
                        permitted=state.PendingKind==UpdateKind.ChannelSwitch?allowChannelSwitch&&pending.BootstrapHash==bootstrapHash&&approve(pending,loader):Approved(pending,loader);
                    }catch(InvalidDataException){
                        // A definite integrity failure must not wedge future updates.
                        // Save validates the accepted/previous directories, not the rejected bytes.
                        tx.RejectPending(pending);
                    }catch(BadImageFormatException){tx.RejectPending(pending);}
                    catch(IOException){}catch(UnauthorizedAccessException){}
                    if(permitted){
                        // On a fresh process a staged core-only package can
                        // also start normally; no old code is loaded yet.
                        tx.BeginTrial(pending,state.PendingKind==UpdateKind.ChannelSwitch?pending.Channel:channel,true,false,true,false);
                        var pin=tx.Pin(pending);
                        return new BootstrapSession(store,pending,loader,StartupMode.Trial,pin);
                    }
                    mode=StartupMode.Deferred;
                }
                var acceptedPin=tx.Pin(active);
                return new BootstrapSession(store,active,activeLoader,mode,acceptedPin);
            }
        }
    }
    // Keep this instance rooted for the ENTIRE lifetime of any process that
    // loads the selected assemblies. A failed startup must NOT dispose it
    // while candidate code could remain loaded. Dispose is only valid before
    // any code load or when the host is definitively finished (test hosts).
    public sealed class BootstrapSession : IDisposable
    {
        readonly VersionStore store;
        IDisposable pin;
        bool confirmed,failed;
        public ReleaseIdentity Selected { get; }
        public string LoaderPath { get; }
        public StartupMode Mode { get; }
        public bool Confirmed=>confirmed;
        public bool Failed=>failed;
        internal BootstrapSession(VersionStore store,ReleaseIdentity selected,string loader,StartupMode mode,IDisposable pin)
        {this.store=store;Selected=selected;LoaderPath=loader;Mode=mode;this.pin=pin;}
        public void ConfirmInitialized(ReleaseIdentity exact)
        {
            if(pin==null||failed||confirmed||!Selected.Equals(exact))
                throw new InvalidOperationException("Invalid startup acknowledgement");
            if(Mode==StartupMode.Trial){
                using(var tx=store.Open())tx.Confirm(exact);
            }
            confirmed=true;
        }
        public void ReportFailure()
        {
            if(pin==null||confirmed||failed)throw new InvalidOperationException("Startup not pending");
            // Keep the trial unconfirmed, and retain its pin. Do not execute
            // another Loader in this process after partial initialization.
            failed=true;
        }
        public void Dispose(){pin?.Dispose();pin=null;}
    }
}
