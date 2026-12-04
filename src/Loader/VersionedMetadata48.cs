#if REVIT2024
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace VKiPT.Utilities.Loader
{
    // Only this BCL-only bridge crosses the AppDomain boundary. The private
    // PEReader and its dependencies are embedded in the verified Loader and
    // loaded exclusively in a short-lived secondary AppDomain.
    public static class VersionedMetadata48
    {
        static readonly string[] Names={
            "System.Buffers","System.Numerics.Vectors","System.Runtime.CompilerServices.Unsafe",
            "System.Memory","System.Collections.Immutable","System.Reflection.Metadata","WFAS.Tools.Metadata48"};
        public static bool Verify(byte[] active,byte[] candidate,string fingerprint,string hash,
            string activeVersion,string targetVersion,bool rollback)
        {
            var own=typeof(VersionedMetadata48).Assembly;
            if(!Names.All(n=>own.GetManifestResourceNames().Contains("WFAS.Metadata48."+n+".dll",StringComparer.Ordinal)))return false;
            if(active==null||candidate==null||active.Length==0||candidate.Length==0||
               active.Length>64*1024*1024||candidate.Length>64*1024*1024)return false;
            var setup=new AppDomainSetup{
                ApplicationBase=Path.GetDirectoryName(own.Location),
                DisallowBindingRedirects=true,DisallowPublisherPolicy=true,DisallowCodeDownload=true,
                LoaderOptimization=LoaderOptimization.SingleDomain
            };
            var domain=AppDomain.CreateDomain("WFAS.Tools.Metadata48-"+Guid.NewGuid().ToString("N"),null,setup);
            try{
                domain.SetData("WFAS.Metadata48.Input",new object[]{AppDomain.CurrentDomain.Id,active,candidate,fingerprint,hash,activeVersion,targetVersion,rollback});
                domain.DoCallBack(VerifyCallback);
                return domain.GetData("WFAS.Metadata48.Result") is bool ok&&ok;
            }catch(Exception){return false;}
            finally{AppDomain.Unload(domain);}
        }
        static void VerifyCallback()
        {
            var domain=AppDomain.CurrentDomain;
            var args=(object[])domain.GetData("WFAS.Metadata48.Input");
            domain.SetData("WFAS.Metadata48.Result",VerifyIsolated((int)args[0],(byte[])args[1],(byte[])args[2],
                (string)args[3],(string)args[4],(string)args[5],(string)args[6],(bool)args[7]));
        }
        static bool VerifyIsolated(int callerDomain,byte[] active,byte[] candidate,string fingerprint,string hash,
            string activeVersion,string targetVersion,bool rollback)
        {
            if(AppDomain.CurrentDomain.Id==callerDomain)return false;
            var loaded=new Dictionary<string,Assembly>(StringComparer.OrdinalIgnoreCase);
            ResolveEventHandler resolve=(sender,args)=>{
                Assembly found;
                return loaded.TryGetValue(new AssemblyName(args.Name).Name,out found)&&
                    string.Equals(found.FullName,args.Name,StringComparison.OrdinalIgnoreCase)?found:null;
            };
            AppDomain.CurrentDomain.AssemblyResolve+=resolve;
            try{
                var own=typeof(VersionedMetadata48).Assembly;
                foreach(string name in Names){
                    using(var stream=own.GetManifestResourceStream("WFAS.Metadata48."+name+".dll")){
                        if(stream==null||stream.Length<=0||stream.Length>16*1024*1024)return false;
                        using(var memory=new MemoryStream()){
                            stream.CopyTo(memory);
                            var assembly=Assembly.Load(memory.ToArray());
                            if(assembly.GetName().Name!=name)return false;
                            loaded.Add(name,assembly);
                        }
                    }
                }
                var method=loaded["WFAS.Tools.Metadata48"].GetType("WFAS.Tools.Metadata48.Check",true).GetMethod("Verify",BindingFlags.Public|BindingFlags.Static);
                bool valid=(bool)method.Invoke(null,new object[]{active,candidate,fingerprint,hash,activeVersion,targetVersion,rollback});
                // A GAC/host binding must not silently replace the bundled
                // dependency. No helper exception or type crosses the boundary.
                return valid&&AppDomain.CurrentDomain.GetAssemblies().All(a=>{
                    Assembly expected;
                    return !loaded.TryGetValue(a.GetName().Name,out expected)||ReferenceEquals(a,expected);
                });
            }catch(Exception){return false;}
            finally{AppDomain.CurrentDomain.AssemblyResolve-=resolve;}
        }
    }
}
#endif
