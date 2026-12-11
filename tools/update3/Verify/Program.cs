using System;
using System.IO;
using System.Text;
using System.Reflection;
using WFAS.Update3;

internal static class Program
{
    static (string Name, Version Version) Identity(byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), "wfas-update3-" + Guid.NewGuid().ToString("N") + ".dll");
        try
        {
            File.WriteAllBytes(path, bytes);
            var name = AssemblyName.GetAssemblyName(path);
            return (name.Name, name.Version);
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }

    static int Main(string[] args)
    {
        try
        {
            bool export = args.Length == 6 && args[5] == "--export-local-update";
            if (args.Length != 5 && !export) throw new ArgumentException("descriptor archive product year commit");
            var descriptor = UnifiedReleaseDescriptor.Decode(File.ReadAllBytes(args[0]));
            if (descriptor.Product != args[2] || descriptor.RevitYear != int.Parse(args[3]) || descriptor.Commit != args[4])
                throw new InvalidDataException("Descriptor target/source mismatch");

            var layout = new PackageLayout("bootstrap/VKiPT.Utilities.Bootstrap.Update3.dll", "version/VKiPT.Utilities.dll", "version/VKiPT.Utilities.Core.dll", "WFAS_Tools.addin");
            var package = descriptor.Verify(File.ReadAllBytes(args[1]), layout);
            var loader = Identity(package.CopyFile(layout.LoaderPath));
            var core = Identity(package.CopyFile(layout.CorePath));
            var bootstrap = Identity(package.CopyFile(layout.BootstrapPath));
            if (!UnifiedAssemblyIdentity.Matches(descriptor, loader.Name, loader.Version, core.Name, core.Version))
                throw new InvalidDataException("Actual Loader/Core assembly identity mismatch");
            if (bootstrap.Name != "VKiPT.Utilities.Bootstrap.Update3" || bootstrap.Version != new Version(3, 0, 0, 0))
                throw new InvalidDataException("Actual Bootstrap assembly identity mismatch");

            var github = new UnifiedUpdateSource("GitHub");
            var githubRoundTrip = UnifiedUpdateSource.Decode(github.Encode());
            var githubText = Encoding.UTF8.GetString(github.Encode());
            if (githubRoundTrip.Mode != "GitHub" || githubText.Contains("Alpha") || githubText.Contains("Stable"))
                throw new InvalidDataException("Update3 GitHub source settings are not channel-free");
            var folder = new UnifiedUpdateSource("Folder", Path.GetDirectoryName(Path.GetFullPath(args[0])));
            if (UnifiedUpdateSource.Decode(folder.Encode()).Folder != folder.Folder)
                throw new InvalidDataException("Update3 folder source settings did not round-trip");
            try { new UnifiedUpdateSource("Alpha"); throw new InvalidDataException("Legacy channel accepted as source mode"); }
            catch (ArgumentException) { }

            Console.WriteLine("PASS Update3 C# verifier: " + descriptor.Product + " " + descriptor.Version + " Revit " + descriptor.RevitYear);
            Console.WriteLine("PASS built-in assembly identity: Bootstrap " + bootstrap.Version + ", Loader " + loader.Version + ", Core " + core.Version);
            Console.WriteLine("PASS channel-free GitHub and Folder source settings");
            Console.WriteLine("Verified files: " + string.Join(", ", package.Paths));
            if (export) LocalUpdateExport.Create(descriptor, File.ReadAllBytes(args[1]), layout);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Update3 package rejected: " + ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }
}
