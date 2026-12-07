using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using WFAS.HotUpdate;
using WFAS.Update;
static class Program
{
 static int count;
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
 static string ContractHash(string value)
 {
    if(string.IsNullOrEmpty(value))return "<missing>";
    using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");
 }
 static readonly PackageLayout Layout=new PackageLayout("bootstrap/VKiPT.Utilities.Bootstrap.dll","version/VKiPT.Utilities.dll","version/VKiPT.Utilities.Core.dll","VKiPT_Utilities.addin");
 static VerifiedPackage Read(string folder,int year,Version v,Channel channel=Channel.Alpha)
 {
    string stem=ReleaseDescriptor.AssetStem("WFAS_Tools",year,v);
    var descriptor=ReleaseDescriptor.Decode(File.ReadAllBytes(Path.Combine(folder,stem+"-release.txt")));
    var id=descriptor.Identity;
    Check(id.Product=="WFAS_Tools"&&id.RevitYear==year&&id.Channel==channel&&id.Version==v,"descriptor target "+v);
    var package=PackageVerifier.Verify(File.ReadAllBytes(Path.Combine(folder,stem+".zip")),id,Layout);
    Check(package.Paths.Count==4,"EXE-free allowlist "+v);
    return package;
 }
 static int Main(string[] args)
 {
    int year=int.Parse(args[1]);var v=Version.Parse(args[2]);var nextVersion=Version.Parse(args[3]);
    var a=Read(args[0],year,v);var b=Read(Path.Combine(args[0],"TEST_PAIR_ONLY"),year,nextVersion);
    var hotBase=Read(Path.Combine(args[0],"HOT_BASELINE"),year,Version.Parse(args[4]));
    var hot1=Read(Path.Combine(args[0],"TEST_HOT_ONLY"),year,Version.Parse(args[5]));
    var hot2=Read(Path.Combine(args[0],"TEST_HOT_ONLY"),year,Version.Parse(args[6]));
    var changedLoader=Read(Path.Combine(args[0],"TEST_LOADER_CHANGED"),year,Version.Parse(args[7]));
    var loaderEvidence=HotContractPeGate.Read(hotBase.CopyFile(Layout.LoaderPath));
    var baseCoreEvidence=HotContractPeGate.Read(hotBase.CopyFile(Layout.CorePath));
    var firstCoreEvidence=HotContractPeGate.Read(hot1.CopyFile(Layout.CorePath));
    var secondCoreEvidence=HotContractPeGate.Read(hot2.CopyFile(Layout.CorePath));
    Console.WriteLine("HotContract SHA Loader="+ContractHash(loaderEvidence.ToolsContract)+" BaseCore="+ContractHash(baseCoreEvidence.ToolsContract)+" Hot1="+ContractHash(firstCoreEvidence.ToolsContract)+" Hot2="+ContractHash(secondCoreEvidence.ToolsContract));
    Console.WriteLine("HotContract Revit Loader="+loaderEvidence.Year+" Core="+baseCoreEvidence.Year+"; contract rows="+(loaderEvidence.ToolsContract?.Split('\n').Length??0));
    HotTests.Run(hotBase,hot1,hot2,changedLoader,Layout);
    Check(a.Identity.BootstrapHash==b.Identity.BootstrapHash,"unchanged Bootstrap");
    Check(a.Identity.LoaderHash!=b.Identity.LoaderHash,"changed real Loader");
    Check(UpdatePolicy.Evaluate(a.Identity,b.Identity,Channel.Alpha,true,true)==UpdateKind.NextStart,"full update classification");
    string root=Path.Combine(Path.GetTempPath(),"wfas-real-"+Guid.NewGuid().ToString("N"));
    try{
      var store=new VersionStore(root,a.Identity.Product,year,Layout);
      using(var tx=store.Open())tx.Initialize(a,true);
      var coordinator=new BootstrapCoordinator(store,Channel.Alpha,a.Identity.BootstrapHash,(i,p)=>
          (i.Equals(a.Identity)||i.Equals(b.Identity))&&AssemblyName.GetAssemblyName(p).Name=="VKiPT.Utilities");
      using(var start=coordinator.Prepare()){
        Check(start.Mode==StartupMode.Accepted&&start.Selected.Equals(a.Identity),"initial real Loader selection");
        using(var tx=store.Open()){
          var c=AssemblyName.GetAssemblyName(tx.VerifiedFile(a.Identity,Layout.CorePath));
          Check(c.Name=="VKiPT.Utilities.Core"&&c.Version==new Version(v.Major,v.Minor,v.Build,0),"initial real Core identity");
          tx.Stage(b,Channel.Alpha,true,false);
          Check(tx.ReadState().Active.Equals(a.Identity)&&tx.ReadState().Pending.Equals(b.Identity),"full update staged without replacing active files");
        }
        start.ConfirmInitialized(a.Identity);
        using(var trial=coordinator.Prepare()){
          Check(trial.Mode==StartupMode.Trial&&trial.Selected.Equals(b.Identity),"next startup selects actual newer Loader");
          Check(AssemblyName.GetAssemblyName(trial.LoaderPath).Version==new Version(nextVersion.Major,nextVersion.Minor,nextVersion.Build,0),"new real Loader version");
          trial.ConfirmInitialized(b.Identity);
        }
      }
      using(var tx=store.Open()){
        Check(tx.ReadState().Active.Equals(b.Identity)&&tx.ReadState().Previous.Equals(a.Identity),"promotion and previous retained");
        Check(tx.Cleanup().Count==0,"cleanup preserves two accepted versions");
        var usage=tx.MeasureStorage();
        long bytes=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Sum(p=>new FileInfo(p).Length);
        Check(usage.Complete&&usage.MeasuredBytes==bytes,"actual package storage includes both versions, state and locks");
        Check(usage.WithinSoftLimit==(bytes<=CleanupPlan.SoftLimitBytes),"actual package storage reports correct quota status");
        tx.Rollback(a.Identity,true,true,false);
        Check(tx.ReadState().Active.Equals(a.Identity),"local rollback state");
      }
      using(var restored=coordinator.Prepare())Check(restored.Selected.Equals(a.Identity),"next startup after rollback selects original");
      using(var tx=store.Open()){
        string activeCore=tx.VerifiedFile(a.Identity,Layout.CorePath);
        File.WriteAllBytes(activeCore,new byte[]{1,2,3});
      }
      using(var recovery=coordinator.Prepare()){
        Check(recovery.Mode==StartupMode.Recovered&&recovery.Selected.Equals(b.Identity),"corrupt real active core restores verified previous");
        recovery.ConfirmInitialized(b.Identity);
      }
      using(var tx=store.Open()){
        var state=tx.ReadState();
        Check(state.Active.Equals(b.Identity)&&state.Previous==null&&state.BlockedKeys.Contains(a.Identity.Key),"corrupt real version quarantined");
      }
      var stable=Read(Path.Combine(args[0],"STABLE_CANDIDATE"),year,v,Channel.Stable);
      Check(stable.Identity.ArchiveHash==a.Identity.ArchiveHash&&stable.Identity.Key!=a.Identity.Key,"same ZIP identity separated by channel");
      var switches=new VersionStore(Path.Combine(root,"switches"),a.Identity.Product,year,Layout);
      using(var tx=switches.Open()){
        tx.Initialize(stable,true);
        tx.StageChannelSwitch(a,true,true);
        Check(tx.ReadState().PendingKind==UpdateKind.ChannelSwitch,"stable seed can explicitly stage alpha");
      }
      using(var trial=new BootstrapCoordinator(switches,Channel.Stable,a.Identity.BootstrapHash,(i,p)=>true,true).Prepare()){
        Check(trial.Mode==StartupMode.Trial&&trial.Selected.Equals(a.Identity),"alpha selected on next startup");
        trial.ConfirmInitialized(a.Identity);
      }
      using(var tx=switches.Open()){
        Check(tx.ReadState().Previous.Equals(stable.Identity),"stable retained for recovery");
        tx.StageChannelSwitch(stable,true,true);
      }
      using(var trial=new BootstrapCoordinator(switches,Channel.Alpha,a.Identity.BootstrapHash,(i,p)=>true,true).Prepare()){
        Check(trial.Selected.Equals(stable.Identity),"return to stable same release number");
        trial.ConfirmInitialized(stable.Identity);
      }
      using(var tx=switches.Open())Check(tx.ReadState().Active.Equals(stable.Identity)&&tx.ReadState().Previous.Equals(a.Identity),"stable accepted and alpha retained");
      Check(!Directory.GetFiles(root,"*.zip",SearchOption.AllDirectories).Any(),"no archive retained");
      Console.WriteLine("PASS "+count+" actual product package/storage/selection assertions; no Revit assembly execution.");
      return 0;
    }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
 }
}
