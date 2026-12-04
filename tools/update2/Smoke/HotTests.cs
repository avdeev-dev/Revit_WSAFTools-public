using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using WFAS.Update;
using WFAS.Update.Metadata;
static class HotTests
{
    static int count;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);count++;Console.WriteLine("PASS "+label);}
    static void Reject(Action action,string label){try{action();}catch(InvalidDataException){Check(true,label);return;}catch(InvalidOperationException){Check(true,label);return;}throw new Exception(label);}
    public static void Run(VerifiedPackage a,VerifiedPackage b,VerifiedPackage c,VerifiedPackage full,PackageLayout l)
    {
        var loader=a.CopyFile(l.LoaderPath);var ab=a.CopyFile(l.CorePath);var bb=b.CopyFile(l.CorePath);var cb=c.CopyFile(l.CorePath);
        Check(a.Identity.LoaderHash==b.Identity.LoaderHash&&b.Identity.LoaderHash==c.Identity.LoaderHash,"exact same real loader across hot pair");
        Check(a.Identity.BootstrapHash==b.Identity.BootstrapHash&&b.Identity.BootstrapHash==c.Identity.BootstrapHash,"exact same Bootstrap across hot pair");
        Check(a.Identity.DependencyHash==b.Identity.DependencyHash&&b.Identity.DependencyHash==c.Identity.DependencyHash,"non-core identities unchanged");
        var first=MetadataCompatibility.VerifyUpgrade(a.Identity,b.Identity,loader,ab,bb);
        var second=MetadataCompatibility.VerifyUpgrade(b.Identity,c.Identity,loader,bb,cb);
        Check(first.CopyCandidate().SequenceEqual(bb)&&second.CopyCandidate().SequenceEqual(cb),"two sequential real PE approvals");
        Reject(()=>MetadataCompatibility.VerifyUpgrade(b.Identity,c.Identity,loader,ab,cb),"second update cannot use stale disk baseline");
        Reject(()=>MetadataCompatibility.VerifyUpgrade(c.Identity,full.Identity,loader,cb,full.CopyFile(l.CorePath)),"changed loader rejected as hot");
        var back=MetadataCompatibility.VerifyRollback(c.Identity,b.Identity,loader,cb,bb);
        Check(back.IsRollback&&back.CopyCandidate().SequenceEqual(bb),"real PE rollback approval");
        string root=Path.Combine(Path.GetTempPath(),"wfas-hot-pair-"+Guid.NewGuid().ToString("N"));
        var pins=new List<IDisposable>();
        try{
            var store=new VersionStore(root,a.Identity.Product,a.Identity.RevitYear,l);
            using(var tx=store.Open()){
                tx.Initialize(a,true);pins.Add(tx.Pin(a.Identity));
                tx.Stage(b,Channel.Alpha,true,true);
                Check(tx.ReadState().PendingKind==UpdateKind.Hot,"real package classified hot");
                Reject(()=>tx.BeginTrial(b.Identity,Channel.Alpha,true,true,false,false),"unsafe context cannot begin");
                tx.BeginTrial(b.Identity,Channel.Alpha,true,true,false,true);pins.Add(tx.Pin(b.Identity));
                Check(tx.ReadState().Active.Equals(a.Identity),"first trial preserves old accepted pointer");
                tx.Confirm(b.Identity);
                tx.Stage(c,Channel.Alpha,true,true);tx.BeginTrial(c.Identity,Channel.Alpha,true,true,false,true);
                pins.Add(tx.Pin(c.Identity));
                Check(tx.ReadState().Active.Equals(b.Identity),"second trial uses actual accepted baseline");
                tx.Confirm(c.Identity);
                Check(tx.ReadState().Active.Equals(c.Identity)&&tx.ReadState().Previous.Equals(b.Identity),"sequential hot commits");
                Check(tx.Cleanup().Count==0,"old session pin prevents deletion");
                tx.Rollback(b.Identity,true,false,true);
                Check(tx.ReadState().Active.Equals(b.Identity)&&tx.ReadState().Previous.Equals(c.Identity),"hot rollback pointer");
                Check(tx.Cleanup().Count==0,"all session pins retained");
            }
            foreach(var pin in pins)pin.Dispose();pins.Clear();
            using(var tx=store.Open()){
                Check(tx.Cleanup().SequenceEqual(new[]{a.Identity.Key}),"obsolete version deleted after session ends");
                Check(tx.ReadState().Active.Equals(b.Identity)&&tx.ReadState().Previous.Equals(c.Identity),"two accepted versions retained");
            }
            // Independently verify fallback after a hot revalidation failure.
            string fallback=Path.Combine(root,"fallback");
            var other=new VersionStore(fallback,a.Identity.Product,a.Identity.RevitYear,l);
            using(var tx=other.Open()){
                tx.Initialize(a,true);tx.Stage(b,Channel.Alpha,true,true);tx.DeferHot(b.Identity);
                Check(tx.ReadState().PendingKind==UpdateKind.NextStart,"failed idle revalidation persists next-start fallback");
                Reject(()=>tx.BeginTrial(b.Identity,Channel.Alpha,true,true,false,true),"deferred candidate cannot hot activate");
                tx.BeginTrial(b.Identity,Channel.Alpha,true,false,true,false);tx.Confirm(b.Identity);
                Check(tx.ReadState().Active.Equals(b.Identity),"deferred exact package activates at startup");
            }
        }finally{foreach(var pin in pins)pin.Dispose();if(Directory.Exists(root))Directory.Delete(root,true);}
        Console.WriteLine("PASS "+count+" real DLL hot metadata/storage assertions; no live Revit activation.");
    }
}
