using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using static WFAS.Update3.VersionStoreIo;

namespace WFAS.Update3
{
    public sealed class UnifiedVersionStore
    {
        readonly string root,versions,locks,statePath;
        readonly PackageLayout layout;
        readonly string product;
        readonly int year;
        public UnifiedVersionStore(string localRoot,string product,int year,PackageLayout layout)
        {
            if(string.IsNullOrWhiteSpace(localRoot)||!Path.IsPathRooted(localRoot)||localRoot.StartsWith(@"\\",StringComparison.Ordinal))
                throw new ArgumentException("Local absolute root required");
            if(product!="WFAS_Tools"&&product!="PBCord"&&product!="WFAS_Calculations")throw new ArgumentException(nameof(product));
            if(year<2024||year>2027)throw new ArgumentOutOfRangeException(nameof(year));
            this.product=product;this.year=year;this.layout=layout??throw new ArgumentNullException(nameof(layout));
            root=Path.Combine(Path.GetFullPath(localRoot),"Update3",product,year.ToString(CultureInfo.InvariantCulture));
            versions=Path.Combine(root,"Versions");locks=Path.Combine(root,"Locks");statePath=Path.Combine(root,"state.txt");
            MakeDirectory(root);MakeDirectory(versions);MakeDirectory(locks);
        }
        void Own(UnifiedReleaseDescriptor id)
        {
            if(id==null||id.Product!=product||id.RevitYear!=year)throw new InvalidDataException("Wrong product or year");
        }
        string DirectoryFor(string key)
        {
            if(!UnifiedVersionState.ValidKey(key))throw new ArgumentException("Invalid version key");
            return Path.Combine(versions,key);
        }
        string PinPath(string key)
        {
            if(!UnifiedVersionState.ValidKey(key))throw new ArgumentException("Invalid version key");
            return Path.Combine(locks,key+".lock");
        }
        string FileFor(string dir,string relative)=>Path.Combine(dir,relative.Replace('/',Path.DirectorySeparatorChar));
        const string IdentityName="wfas3.identity";
        void VerifyDirectory(string dir,UnifiedReleaseDescriptor id)
        {
            Own(id);Ordinary(dir);
            var marker=Encoding.ASCII.GetBytes(UnifiedStateCodec.Identity(id)+"\n");
            if(!Read(Path.Combine(dir,IdentityName),2048).SequenceEqual(marker))throw new InvalidDataException("Version identity mismatch");
            var remaining=new HashSet<string>(layout.Files.Concat(new[]{IdentityName}),StringComparer.Ordinal);
            var directories=new HashSet<string>(StringComparer.Ordinal);
            foreach(var f in layout.Files){
                int i=f.LastIndexOf('/');
                while(i>=0){string d=f.Substring(0,i);directories.Add(d);i=d.LastIndexOf('/');}
            }
            void Walk(string folder,string prefix){
                Ordinary(folder);
                foreach(var f in Directory.GetFiles(folder)){
                    Ordinary(f);string rel=prefix+Path.GetFileName(f);
                    if(!remaining.Remove(rel))throw new InvalidDataException("Unexpected stored file");
                }
                foreach(var d in Directory.GetDirectories(folder)){
                    Ordinary(d);string rel=prefix+Path.GetFileName(d);
                    if(!directories.Remove(rel))throw new InvalidDataException("Unexpected stored directory");
                    Walk(d,rel+"/");
                }
            }
            Walk(dir,"");
            if(remaining.Count!=0||directories.Count!=0)throw new InvalidDataException("Incomplete stored version");
            var hashes=new Dictionary<string,string>(StringComparer.Ordinal);long total=0;
            foreach(var p in layout.Files){
                byte[] bytes=Read(FileFor(dir,p),PackageVerifier.MaxEntryBytes);
                total=checked(total+bytes.Length);
                if(total>PackageVerifier.MaxExpandedBytes)throw new InvalidDataException("Stored version size");
                hashes.Add(p,PackageVerifier.Sha256(bytes));
            }
            if(hashes[layout.BootstrapPath]!=id.BootstrapHash||hashes[layout.LoaderPath]!=id.LoaderHash||
                hashes[layout.CorePath]!=id.CoreHash||PackageVerifier.NonHotDigest(layout,hashes)!=id.DependencyHash)
                throw new InvalidDataException("Stored file hash mismatch");
        }
        public Transaction Open()=>new Transaction(this,Lock(Path.Combine(root,"store.lock"),FileShare.None));

        public sealed class Transaction : IDisposable
        {
            readonly UnifiedVersionStore s;FileStream lease;
            internal Transaction(UnifiedVersionStore store,FileStream handle){s=store;lease=handle;}
            void Check(){if(lease==null)throw new ObjectDisposedException(nameof(Transaction));}
            public void Dispose(){lease?.Dispose();lease=null;}
            public UnifiedVersionState ReadState()
            {
                Check();var state=UnifiedStateCodec.Decode(Read(s.statePath,UnifiedStateCodec.MaxBytes));s.Own(state.Active);return state;
            }
            // State pointer is committed only after all protected directories
            // verify. No automatic fallback to a stale state after corruption.
            void Save(UnifiedVersionState state,bool initial)
            {
                Check();s.Own(state.Active);
                if(initial!=!File.Exists(s.statePath))throw new InvalidOperationException("State existence");
                foreach(var id in new[]{state.Active,state.Previous,state.Pending,state.Trial}.Where(x=>x!=null))
                    s.VerifyDirectory(s.DirectoryFor(id.Key),id);
                var bytes=UnifiedStateCodec.Encode(state);
                string temp=Path.Combine(s.root,"state-"+Guid.NewGuid().ToString("N")+".tmp");
                try{
                    WriteNew(temp,bytes);
                    if(initial)File.Move(temp,s.statePath);
                    else{Ordinary(s.statePath);File.Replace(temp,s.statePath,null);}
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }
            void StageFiles(UnifiedVerifiedPackage package)
            {
                Check();if(package==null)throw new ArgumentNullException(nameof(package));
                var id=package.Descriptor;s.Own(id);
                if(!new HashSet<string>(package.Paths,StringComparer.Ordinal).SetEquals(s.layout.Files))
                    throw new InvalidDataException("Wrong package layout");
                string dest=s.DirectoryFor(id.Key);
                if(Directory.Exists(dest)){s.VerifyDirectory(dest,id);return;}
                string temp=Path.Combine(s.versions,"staging-"+Guid.NewGuid().ToString("N"));
                MakeDirectory(temp);
                // On interruption retain unreferenced staging directory for
                // diagnostics; never delete arbitrary/partially owned paths.
                foreach(var p in package.Paths){
                    string file=s.FileFor(temp,p);MakeDirectory(Path.GetDirectoryName(file));WriteNew(file,package.CopyFile(p));
                }
                WriteNew(Path.Combine(temp,IdentityName),Encoding.ASCII.GetBytes(UnifiedStateCodec.Identity(id)+"\n"));
                s.VerifyDirectory(temp,id);Directory.Move(temp,dest);
            }
            public void Initialize(UnifiedVerifiedPackage package,bool approved)
            {
                Check();if(!approved||File.Exists(s.statePath))throw new InvalidOperationException("Initial migration requires approval and empty state");
                StageFiles(package);Save(new UnifiedVersionState(package.Descriptor),true);
            }
            public UnifiedVersionState Stage(UnifiedVerifiedPackage package,bool approved,bool compatible)
            {
                var next=ReadState().Stage(package.Descriptor,approved,compatible);
                StageFiles(package);Save(next,false);return next;
            }
            public UnifiedVersionState DeferHot(UnifiedReleaseDescriptor exact)
            {
                var next=ReadState().DeferHot(exact);Save(next,false);return next;
            }
            public UnifiedVersionState RejectPending(UnifiedReleaseDescriptor exact)
            {
                var next=ReadState().RejectPending(exact);Save(next,false);return next;
            }
            public UnifiedVersionState DiscardPending()
            {
                var next=ReadState().DiscardPending();Save(next,false);return next;
            }
            public UnifiedVersionState BeginTrial(UnifiedReleaseDescriptor exact,bool approved,bool compatible,bool atNextStart,bool safeIdle)
            {
                var next=ReadState().BeginTrial(exact,approved,compatible,atNextStart,safeIdle);
                Save(next,false);return next;
            }
            public UnifiedVersionState Confirm(UnifiedReleaseDescriptor exact)
            {
                var next=ReadState().Confirm(exact);Save(next,false);return next;
            }
            // Caller must establish that the trial-owning process no longer
            // runs. The exclusive trial version pin also prevents recovery
            // while a participating host still holds it.
            public UnifiedVersionState RecoverInterruptedTrial(bool ownerExited)
            {
                var current=ReadState();if(current.Trial==null)return current;
                if(!ownerExited)throw new InvalidOperationException("Trial owner may be running");
                using(var pin=Lock(s.PinPath(current.Trial.Key),FileShare.None)){
                    var next=current.RecoverInterruptedTrial();Save(next,false);return next;
                }
            }
            // Used by startup under the same store lease as trial pin
            // publication. Only a sharing conflict defers recovery; errors
            // reading/writing state propagate instead of masking corruption.
            internal bool TryRecoverUnpinnedTrial()
            {
                var current=ReadState();if(current.Trial==null)return true;
                FileStream pin;
                try{pin=Lock(s.PinPath(current.Trial.Key),FileShare.None);}
                catch(IOException){return false;}
                using(pin){Save(current.RecoverInterruptedTrial(),false);return true;}
            }
            internal UnifiedVersionState RecoverInvalidActive(UnifiedReleaseDescriptor exactPrevious)
            {
                var current=ReadState();
                var next=current.RecoverInvalidActive(exactPrevious);
                using(var pin=Lock(s.PinPath(current.Active.Key),FileShare.None)){
                    Save(next,false);return next;
                }
            }
            public string VerifiedLoader(UnifiedReleaseDescriptor id)=>VerifiedFile(id,s.layout.LoaderPath);
            public UnifiedVersionState Rollback(UnifiedReleaseDescriptor exact,bool approved,bool atNextStart,bool safeHot)
            {
                var next=ReadState().Rollback(exact,approved,atNextStart,safeHot);Save(next,false);return next;
            }
            // Pins live outside version directories, so cleanup can retain
            // an exclusive pin while deleting. A host may hold several pins
            // if old assemblies remain loaded in its process.
            public IDisposable Pin(UnifiedReleaseDescriptor id)
            {
                Check();s.Own(id);var state=ReadState();
                if(!new[]{state.Active,state.Previous,state.Trial}.Any(x=>x!=null&&x.Equals(id)))
                    throw new InvalidOperationException("Version not accepted or under trial");
                s.VerifyDirectory(s.DirectoryFor(id.Key),id);
                string path=s.PinPath(id.Key);
                if(!File.Exists(path)){using(var created=Lock(path,FileShare.None)){}}
                Ordinary(path);
                return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            }
            public string VerifiedFile(UnifiedReleaseDescriptor id,string relative)
            {
                Check();if(!s.layout.Files.Contains(relative,StringComparer.Ordinal))throw new ArgumentException("Unknown file");
                s.VerifyDirectory(s.DirectoryFor(id.Key),id);return s.FileFor(s.DirectoryFor(id.Key),relative);
            }
            public StorageUsage MeasureStorage()
            {
                Check();
                long bytes=0;bool complete=true;int visited=0;
                var pending=new Stack<KeyValuePair<string,int>>();
                pending.Push(new KeyValuePair<string,int>(s.root,0));
                while(pending.Count!=0){
                    var item=pending.Pop();
                    if(++visited>100000){complete=false;break;}
                    try{
                        Ordinary(item.Key);
                        var attributes=File.GetAttributes(item.Key);
                        if((attributes&FileAttributes.Directory)!=0){
                            if(item.Value>=64){complete=false;continue;}
                            foreach(var entry in Directory.EnumerateFileSystemEntries(item.Key)){
                                if(visited+pending.Count>=100000){complete=false;break;}
                                pending.Push(new KeyValuePair<string,int>(entry,item.Value+1));
                            }
                        }else{
                            bytes=checked(bytes+new FileInfo(item.Key).Length);
                        }
                    }catch(InvalidDataException){complete=false;}
                    catch(IOException){complete=false;}
                    catch(UnauthorizedAccessException){complete=false;}
                    catch(ArgumentException){complete=false;}
                    catch(OverflowException){bytes=long.MaxValue;complete=false;break;}
                }
                return new StorageUsage(bytes,complete);
            }
            public IReadOnlyList<string> Cleanup()
            {
                Check();var state=ReadState();var keep=new HashSet<string>(state.ProtectedKeys(),StringComparer.Ordinal);
                // Validate the entire protected set before deleting anything.
                foreach(var id in new[]{state.Active,state.Previous,state.Pending,state.Trial}.Where(x=>x!=null))
                    s.VerifyDirectory(s.DirectoryFor(id.Key),id);
                var deleted=new List<string>();
                foreach(string dir in Directory.GetDirectories(s.versions)){
                    string key=Path.GetFileName(dir);
                    if(keep.Contains(key)||!UnifiedVersionState.ValidKey(key))continue;
                    try{
                        Ordinary(dir);
                        var identity=UnifiedStateCodec.ParseIdentity(StateCodec.Text(Read(Path.Combine(dir,IdentityName),2048),2048).TrimEnd('\n'));
                        if(identity==null||identity.Key!=key)continue;
                        using(var pin=Lock(s.PinPath(key),FileShare.None)){
                            s.VerifyDirectory(dir,identity);
                            // Only exact allowlisted files and directories were
                            // validated. Do not follow links or recursively
                            // delete unknown items; remove known files first.
                            foreach(var p in s.layout.Files){string file=s.FileFor(dir,p);Ordinary(file);File.Delete(file);}
                            File.Delete(Path.Combine(dir,IdentityName));
                            var folders=s.layout.Files.SelectMany(p=>{
                                var list=new List<string>();int i=p.LastIndexOf('/');
                                while(i>=0){var d=p.Substring(0,i);list.Add(d);i=d.LastIndexOf('/');}return list;
                            }).Distinct(StringComparer.Ordinal).OrderByDescending(p=>p.Length);
                            foreach(var d in folders)Directory.Delete(s.FileFor(dir,d),false);
                            Directory.Delete(dir,false);deleted.Add(key);
                        }
                    }catch(InvalidDataException){}catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
                }
                return deleted.AsReadOnly();
            }
        }
    }
}
