using System;
using System.IO;
using System.Linq;
using WFAS.Update;
using WFAS.HotUpdate;
static class Program {
 static void Check(bool ok,string s){if(!ok)throw new Exception(s);Console.WriteLine("PASS "+s);}
 static int Main(string[] a){
  var layout=new PackageLayout(a[6],a[7],a[8],a[9]);
  var old=ReleaseDescriptor.Decode(File.ReadAllBytes(Path.Combine(a[0],"seed-release.txt")));
  var stem=ReleaseDescriptor.AssetStem(a[2],int.Parse(a[3]),Version.Parse(a[5]));
  var next=ReleaseDescriptor.Decode(File.ReadAllBytes(Path.Combine(a[1],stem+"-release.txt")));
  var x=old.Identity;var y=next.Identity;
  Check(x.Product==a[2]&&y.Product==a[2]&&x.RevitYear==int.Parse(a[3])&&y.RevitYear==x.RevitYear&&x.Version==Version.Parse(a[4])&&y.Version==Version.Parse(a[5])&&next.Commit==a[10]&&x.Channel==Channel.Alpha&&y.Channel==Channel.Alpha,"exact release identity");
  var p=PackageVerifier.Verify(File.ReadAllBytes(Path.Combine(a[0],"seed.zip")),x,layout);
  var q=PackageVerifier.Verify(File.ReadAllBytes(Path.Combine(a[1],stem+".zip")),y,layout);
  Check(p.Paths.Count==4&&q.Paths.Count==4,"DLL-only package");
  Check(x.BootstrapHash==y.BootstrapHash&&x.LoaderHash==y.LoaderHash&&x.DependencyHash==y.DependencyHash&&x.CoreHash!=y.CoreHash,"only Core changed");
  var oldBytes=p.CopyFile(layout.CorePath);var newBytes=q.CopyFile(layout.CorePath);
  var fingerprint=x.Product=="WFAS_Tools"?HotContractPeGate.Read(oldBytes).ToolsContract:null;
  var baseline=HotContractPeGate.InspectCore(oldBytes,x.Product,a[3],fingerprint,null,null);
  var candidate=HotContractPeGate.InspectCore(newBytes,x.Product,a[3],fingerprint,baseline,baseline.Version);
  Check(candidate.Version.ToString(3)==y.Version.ToString(3)&&baseline.Version.ToString(3)==x.Version.ToString(3),"actual PE contract and references");
  Check(HotContractPeGate.InspectCore(oldBytes,x.Product,a[3],fingerprint,candidate,null).Version==baseline.Version,"actual rollback PE");
  Check(UpdatePolicy.Evaluate(x,y,Channel.Alpha,true,true)==UpdateKind.Hot,"hot policy");
  return 0;
 }
}
