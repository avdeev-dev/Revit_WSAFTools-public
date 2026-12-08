using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using Autodesk.Revit.UI;
#if !REVIT2024
using System.Runtime.Loader;
#endif
using WFAS.Update3;

namespace VKiPT.Utilities.Bootstrap.Update3
{
    // Pilot Revit entry point. Separate from legacy channel-aware Update2 Bootstrap.
    // It seeds and starts only; Update3 download/UI actions are a later integration.
    public sealed class UnifiedBootstrapApp : IExternalApplication
    {
        const string Product = "WFAS_Tools";
        const string CheckKey = "VKiPT.Update2.Check";
        const string ModeKey = "VKiPT.Update2.Versioned";
        const string ExpectedCoreKey = "VKiPT.Update2.ExpectedCoreHash";
        const string IdleKey = "VKiPT.Update2.Idle";
        const string RollbackKey = "VKiPT.Update2.Rollback";
        const string CanHotKey = "VKiPT.Update2.CanHot";
        const string ActivateKey = "VKiPT.Update2.Activate";

        static readonly PackageLayout Layout = new PackageLayout(
            "bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll",
            "version/VKiPT.Utilities.dll",
            "version/VKiPT.Utilities.Core.dll",
            "VKiPT_Utilities.addin");

        UnifiedVersionStore store;
        UnifiedLoaderHost host;
        IExternalApplication loader;
        bool loaderStarted;
        string localRoot, installRoot, seedDescriptor, seedArchive;
        int year;

        static byte[] Read(string path,int max)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
            {
                if(!File.Exists(p)&&!Directory.Exists(p))throw new FileNotFoundException("Missing path",p);
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Reparse point is not allowed");
            }
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(f.Length<=0||f.Length>max)throw new InvalidDataException("File size");
                var b=new byte[(int)f.Length];int pos=0;
                while(pos<b.Length){int n=f.Read(b,pos,b.Length-pos);if(n==0)throw new EndOfStreamException();pos+=n;}
                if(f.ReadByte()!=-1)throw new InvalidDataException("File changed while reading");
                return b;
            }
        }

        static string Hash(byte[] bytes)=>PackageVerifier.Sha256(bytes);
        static Version ProductAssemblyVersion(Version v)=>new Version(v.Major,v.Minor,v.Build,0);

        bool Approve(UnifiedReleaseDescriptor id,string loaderPath)
        {
            if(id==null||id.Product!=Product||id.RevitYear!=year)return false;
            if(Hash(Read(Assembly.GetExecutingAssembly().Location,PackageVerifier.MaxEntryBytes))!=id.BootstrapHash)return false;
            var loaderName=AssemblyName.GetAssemblyName(loaderPath);
            if(loaderName.Name!="VKiPT.Utilities"||loaderName.Version!=ProductAssemblyVersion(id.Version))return false;
            string versionRoot=Path.GetDirectoryName(Path.GetDirectoryName(loaderPath));
            string corePath=Path.Combine(versionRoot,Layout.CorePath.Replace('/',Path.DirectorySeparatorChar));
            var coreName=AssemblyName.GetAssemblyName(corePath);
            return coreName.Name=="VKiPT.Utilities.Core"&&coreName.Version==ProductAssemblyVersion(id.Version);
        }

        void InitializeSeed(string bootstrapHash)
        {
            string statePath=Path.Combine(localRoot,"Update3",Product,year.ToString(),"state.txt");
            if(File.Exists(statePath))return;
            if(!File.Exists(seedDescriptor)||!File.Exists(seedArchive))
                throw new FileNotFoundException("Update 3 initial seed is missing");
            var descriptor=UnifiedReleaseDescriptor.Decode(Read(seedDescriptor,4096));
            if(descriptor.Product!=Product||descriptor.RevitYear!=year||descriptor.BootstrapHash!=bootstrapHash)
                throw new InvalidDataException("Initial seed does not match installed Bootstrap");
            var package=descriptor.Verify(Read(seedArchive,PackageVerifier.MaxArchiveBytes),Layout);
            using(var tx=store.Open())tx.Initialize(package,true);
        }

        void CleanupSeed(UnifiedReleaseDescriptor active)
        {
            if(!File.Exists(seedDescriptor)&&!File.Exists(seedArchive))return;
            if(!File.Exists(seedDescriptor)||!File.Exists(seedArchive))return;
            try
            {
                var seed=UnifiedReleaseDescriptor.Decode(Read(seedDescriptor,4096));
                if(!seed.Equals(active))return;
                File.Delete(seedArchive);
                File.Delete(seedDescriptor);
            }
            catch(Exception ex){Trace.WriteLine("WFAS Update3 seed cleanup deferred: "+ex.Message);}
        }

        static Assembly LoadExact(string path)
        {
            if(AppDomain.CurrentDomain.GetAssemblies().Any(x=>!x.IsDynamic&&x.GetName().Name=="VKiPT.Utilities"))
                throw new InvalidOperationException("Another WFAS_Tools Loader is already loaded in this Revit process");
#if REVIT2024
            var loaded=Assembly.LoadFrom(path);
#else
            var context=AssemblyLoadContext.GetLoadContext(typeof(UnifiedBootstrapApp).Assembly);
            if(context==null)throw new InvalidOperationException("No assembly load context");
            var loaded=context.LoadFromAssemblyPath(Path.GetFullPath(path));
#endif
            if(loaded.GetName().Name!="VKiPT.Utilities"||
                !string.Equals(Path.GetFullPath(loaded.Location),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Loaded Loader is not the selected exact file");
            return loaded;
        }

        static void ShowUpdate3Pending()
        {
            TaskDialog.Show("WFAS Tools","Update 3.0 Bootstrap pilot is active. The channel-free update window and download actions are not connected yet.");
        }
        static string RollbackPending()=>"Update 3.0 rollback UI is not connected yet.";

        public Result OnStartup(UIControlledApplication app)
        {
            try
            {
                if(host!=null)throw new InvalidOperationException("Update 3 Bootstrap already started");
                if(!int.TryParse(app.ControlledApplication.VersionNumber,out year)||year<2024||year>2027)
                    throw new InvalidDataException("Unsupported Revit year");
                var own=Assembly.GetExecutingAssembly();
                var yearMetadata=own.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x=>x.Key=="RevitVersion").Value;
                if(yearMetadata!=year.ToString())throw new InvalidDataException("Bootstrap built for a different Revit year");
                installRoot=Path.GetDirectoryName(own.Location);
                seedDescriptor=Path.Combine(installRoot,"seed-release.txt");
                seedArchive=Path.Combine(installRoot,"seed.zip");
                localRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WFAS");
                store=new UnifiedVersionStore(localRoot,Product,year,Layout);
                string bootstrapHash=Hash(Read(own.Location,PackageVerifier.MaxEntryBytes));
                InitializeSeed(bootstrapHash);

                host=new UnifiedLoaderHost(new UnifiedBootstrapCoordinator(store,bootstrapHash,Approve));
                AppDomain.CurrentDomain.SetData(ModeKey,true);
                AppDomain.CurrentDomain.SetData(CheckKey,(Action)ShowUpdate3Pending);
                AppDomain.CurrentDomain.SetData(IdleKey,(Action)(()=>{}));
                AppDomain.CurrentDomain.SetData(RollbackKey,(Func<string>)RollbackPending);

                host.Start((loaderPath,descriptor)=>
                {
                    AppDomain.CurrentDomain.SetData(ExpectedCoreKey,descriptor.CoreHash);
                    var assembly=LoadExact(loaderPath);
                    var type=assembly.GetType("VKiPT.Utilities.Loader.App",true);
                    if(!typeof(IExternalApplication).IsAssignableFrom(type))
                        throw new InvalidDataException("Selected Loader is not a Revit IExternalApplication");
                    loader=(IExternalApplication)Activator.CreateInstance(type);
                    var get=assembly.GetType("VKiPT.Utilities.Loader.CoreLoader",true)
                        .GetMethod("Get",BindingFlags.Public|BindingFlags.Static);
                    var active=get?.Invoke(null,null) as Assembly;
                    if(active==null||active.GetName().Name!="VKiPT.Utilities.Core"||
                        active.GetName().Version!=ProductAssemblyVersion(descriptor.Version))
                        throw new InvalidDataException("Selected Core identity was not confirmed");
                    if(loader.OnStartup(app)!=Result.Succeeded)
                        throw new InvalidOperationException("Product Loader startup failed");
                    loaderStarted=true;
                });
                CleanupSeed(host.Selected);
                return Result.Succeeded;
            }
            catch(Exception ex)
            {
                Trace.WriteLine("WFAS Update3 Bootstrap startup failed: "+ex);
                try{TaskDialog.Show("WFAS Tools — Update 3",ex.Message);}catch{}
                // Do not release a trial pin or load a fallback in this process.
                return Result.Failed;
            }
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            if(loaderStarted&&loader!=null)
            {
                var result=loader.OnShutdown(app);
                if(result!=Result.Succeeded)return result;
                loaderStarted=false;
                host?.OnShutdown();
                host=null;
            }
            // If startup was partial, retain the pin until process exit.
            AppDomain.CurrentDomain.SetData(CheckKey,null);
            AppDomain.CurrentDomain.SetData(IdleKey,null);
            AppDomain.CurrentDomain.SetData(RollbackKey,null);
            AppDomain.CurrentDomain.SetData(CanHotKey,null);
            AppDomain.CurrentDomain.SetData(ActivateKey,null);
            AppDomain.CurrentDomain.SetData(ExpectedCoreKey,null);
            AppDomain.CurrentDomain.SetData(ModeKey,null);
            return Result.Succeeded;
        }
    }
}
