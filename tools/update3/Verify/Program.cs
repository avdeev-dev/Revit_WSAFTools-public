using System;
using System.IO;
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
            Console.WriteLine("PASS Update3 C# verifier: "+descriptor.Product+" "+descriptor.Version+" Revit "+descriptor.RevitYear);
            Console.WriteLine("Verified files: "+string.Join(", ",package.Paths));
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine("Update3 package rejected: "+ex.GetType().Name+": "+ex.Message);return 1;}
    }
}
