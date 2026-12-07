using System;
using System.IO;
using System.Threading;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Linq;
using WFAS.Update;
static class Program
{
 static void Check(bool ok,string s){if(!ok)throw new Exception(s);Console.WriteLine("PASS "+s);}
 static int Main(string[] a){
  var l=new PackageLayout("bootstrap/VKiPT.Utilities.Bootstrap.dll","version/VKiPT.Utilities.dll","version/VKiPT.Utilities.Core.dll","VKiPT_Utilities.addin");
  int year=int.Parse(a[2]);
  var x=ReleaseDescriptor.Decode(File.ReadAllBytes(Path.Combine(a[0],"seed-release.txt"))).Identity;
  var baseVersion=Version.Parse(a[3]);
  var candidateVersion=Version.Parse(a[4]);
  string stem=ReleaseDescriptor.AssetStem("WFAS_Tools",year,candidateVersion);
  var desc=ReleaseDescriptor.Decode(File.ReadAllBytes(Path.Combine(a[1],stem+"-release.txt")));
  var y=desc.Identity;
  Check(x.Product==y.Product&&x.Product=="WFAS_Tools"&&x.RevitYear==year&&y.RevitYear==year&&x.Version==baseVersion&&y.Version==candidateVersion&&desc.Commit==a[5]&&x.Channel==Channel.Alpha&&y.Channel==Channel.Alpha,"pinned source and candidate identity");
  PackageVerifier.Verify(File.ReadAllBytes(Path.Combine(a[0],"seed.zip")),x,l);
  PackageVerifier.Verify(File.ReadAllBytes(Path.Combine(a[1],stem+".zip")),y,l);
  Check(x.BootstrapHash==y.BootstrapHash&&x.DependencyHash==y.DependencyHash&&x.LoaderHash!=y.LoaderHash&&x.CoreHash!=y.CoreHash,"exact Bootstrap and manifest; changed Loader/Core");
  Check(UpdatePolicy.Evaluate(x,y,Channel.Alpha,true,true)==UpdateKind.NextStart,"full update policy");
  using(var z=ZipFile.OpenRead(Path.Combine(a[1],stem+".zip"))){
    foreach(var name in new[]{l.BootstrapPath,l.LoaderPath,l.CorePath}){
      using(var ms=new MemoryStream()){
        using(var stream=z.GetEntry(name).Open())stream.CopyTo(ms);
        ms.Position=0;
        using(var pe=new PEReader(ms)){
          var reader=pe.GetMetadataReader();
          var refs=reader.AssemblyReferences.Select(h=>reader.GetAssemblyReference(h)).Where(r=>reader.GetString(r.Name)=="RevitAPI"||reader.GetString(r.Name)=="RevitAPIUI").ToArray();
          foreach(var r in refs)Console.WriteLine(name+" -> "+reader.GetString(r.Name)+" "+r.Version);
          if(year==2024&&name!=l.BootstrapPath)
            Check(refs.Length==2&&refs.All(r=>r.Version==new Version(24,3,10,0)),name+" exact Revit API assembly references");
        }
      }
    }
  }
  using(var client=new FolderReleaseClient(Path.GetFullPath("tasks-output/LOCAL_UPDATE"),"WFAS_Tools",year,Channel.Alpha)){
    var offer=client.CheckAsync(x,CancellationToken.None).GetAwaiter().GetResult();
    Check(offer.Descriptor.Identity.Equals(y),"local source discovers exact new version");
    Check(client.DownloadAsync(offer,l,CancellationToken.None).GetAwaiter().GetResult().Identity.Equals(y),"local source verifies new package");
  }
  var staged=new VersionState(x).Stage(y,Channel.Alpha,true,true);
  Check(staged.PendingKind==UpdateKind.NextStart,"pending next start");
  var accepted=staged.BeginTrial(y,Channel.Alpha,true,true,true,false).Confirm(y);
  Check(accepted.Active.Equals(y)&&accepted.Previous.Equals(x),"confirmed version and previous");
  Check(accepted.Rollback(x,true,true,false).Active.Equals(x),"rollback on next start");
  return 0;
 }
}
