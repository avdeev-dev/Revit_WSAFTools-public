using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using WFAS.Update3;
internal static class Program
{
    static (string Name, Version Version) Identity(byte[] bytes)
    {
        using(var stream=new MemoryStream(bytes,false))
        using(var pe=new PEReader(stream))
        {
            if(!pe.HasMetadata)throw new InvalidDataException("Missing managed PE metadata.");
            var md=pe.GetMetadataReader();
            if(!md.IsAssembly)throw new InvalidDataException("Expected managed assembly.");
            var definition=md.GetAssemblyDefinition();
            return (md.GetString(definition.Name),definition.Version);
        }
    }
    static void RequireMetadata48(byte[] bytes,string helper)
    {
        using(var stream=new MemoryStream(bytes,false))
        using(var pe=new PEReader(stream))
        {
            var md=pe.GetMetadataReader();
            var names=md.ManifestResources.Select(h=>md.GetManifestResource(h))
                .Where(r=>r.Implementation.IsNil).Select(r=>md.GetString(r.Name)).ToArray();
            var required=new[]{"System.Buffers","System.Numerics.Vectors","System.Runtime.CompilerServices.Unsafe",
                "System.Memory","System.Collections.Immutable","System.Reflection.Metadata",helper};
            foreach(var name in required)
                if(names.Count(n=>n=="WFAS.Metadata48."+name+".dll")!=1)
                    throw new InvalidDataException("Missing/duplicate embedded hot-metadata dependency: "+name);
            Console.WriteLine("PASS embedded net48 hot metadata closure: "+required.Length+" resources");
        }
    }
    static int Main(string[] args)
    {
        try
        {
            if(args.Length!=5)throw new ArgumentException("descriptor archive product year commit");
            var descriptor=UnifiedReleaseDescriptor.Decode(File.ReadAllBytes(args[0]));
            if(descriptor.Product!=args[2]||descriptor.RevitYear!=int.Parse(args[3])||descriptor.Commit!=args[4])
                throw new InvalidDataException("Descriptor target/source mismatch");
            var layout=new PackageLayout("bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll",
                "version/VKiPT.Utilities.dll","version/VKiPT.Utilities.Core.dll","VKiPT_Utilities.addin");
            var package=descriptor.Verify(File.ReadAllBytes(args[1]),layout);
            var loader=Identity(package.CopyFile(layout.LoaderPath));
            if(descriptor.RevitYear==2024)
                RequireMetadata48(package.CopyFile(layout.LoaderPath),"WFAS.Tools.Metadata48");
            var core=Identity(package.CopyFile(layout.CorePath));
            var bootstrap=Identity(package.CopyFile(layout.BootstrapPath));
            if(!UnifiedAssemblyIdentity.Matches(descriptor,loader.Name,loader.Version,core.Name,core.Version))
                throw new InvalidDataException("Actual Loader/Core PE identity mismatch");
            if(bootstrap.Name!="VKiPT.Utilities.Bootstrap.Update3"||bootstrap.Version!=new Version(3,0,0,0))
                throw new InvalidDataException("Actual Bootstrap PE identity mismatch");
            Console.WriteLine("PASS exact PE identities: Bootstrap "+bootstrap.Version+", Loader "+loader.Version+", Core "+core.Version);
            var github=new UnifiedUpdateSource("GitHub");
            var githubRoundTrip=UnifiedUpdateSource.Decode(github.Encode());
            if(githubRoundTrip.Mode!="GitHub"||Encoding.UTF8.GetString(github.Encode()).Contains("Alpha")||Encoding.UTF8.GetString(github.Encode()).Contains("Stable"))
                throw new InvalidDataException("Update3 GitHub source settings are not channel-free");
            var folder=new UnifiedUpdateSource("Folder",Path.GetDirectoryName(Path.GetFullPath(args[0])));
            if(UnifiedUpdateSource.Decode(folder.Encode()).Folder!=folder.Folder)
                throw new InvalidDataException("Update3 folder source settings did not round-trip");
            try{new UnifiedUpdateSource("Alpha");throw new InvalidDataException("Legacy channel accepted as source mode");}
            catch(ArgumentException){}
            Console.WriteLine("PASS Update3 C# verifier: "+descriptor.Product+" "+descriptor.Version+" Revit "+descriptor.RevitYear);
            Console.WriteLine("Verified files: "+string.Join(", ",package.Paths));
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine("Update3 package rejected: "+ex.GetType().Name+": "+ex.Message);return 1;}
    }
}
