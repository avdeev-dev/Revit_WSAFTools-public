using System;
using System.IO;
using System.Text;
using WFAS.Update3;
internal static class Program
{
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
