using System;
using System.IO;
using System.Linq;
using System.Threading;
using WFAS.Update3;

// CI-only exporter. Never accepts an employee/server destination.
internal static class LocalUpdateExport
{
    internal static void Create(UnifiedReleaseDescriptor descriptor, byte[] archive, PackageLayout layout)
    {
        var verified = descriptor.Verify(archive, layout);
        string parent = Path.GetFullPath(Path.Combine("tasks-output", "UPDATE3_LOCAL_UPDATE", "Revit" + descriptor.RevitYear));
        string root = Path.Combine(parent, "LOCAL_UPDATE");
        VersionStoreIo.MakeDirectory(parent);
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException("Fresh LOCAL_UPDATE candidate output required");
        string stage = Path.Combine(parent, ".stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string target = Path.Combine(stage, descriptor.Product, "Revit" + descriptor.RevitYear);
        string folder = Path.Combine(target, descriptor.Version.ToString(3));
        VersionStoreIo.MakeDirectory(folder);
        string stem = UnifiedReleaseTarget.Stem(descriptor);
        byte[] manifest = descriptor.Encode();
        VersionStoreIo.WriteNew(Path.Combine(folder, stem + ".zip"), archive);
        VersionStoreIo.WriteNew(Path.Combine(folder, stem + "-release.txt"), manifest);
        VersionStoreIo.WriteNew(Path.Combine(target, "latest.txt"), manifest);
        using (var client = new UnifiedFolderReleaseClient(stage, descriptor.Product, descriptor.RevitYear))
        {
            if (client.CheckAsync(descriptor, CancellationToken.None).GetAwaiter().GetResult() != null)
                throw new InvalidDataException("Exact installed release unexpectedly offered");
            var baselineVersion = new Version(0, 0, 1);
            if (descriptor.Version <= baselineVersion)
                throw new InvalidDataException("Candidate version must exceed the test baseline");
            var baseline = new UnifiedReleaseDescriptor(descriptor.Product, descriptor.RevitYear,
                baselineVersion, descriptor.Commit, descriptor.ArchiveHash, descriptor.LoaderHash,
                descriptor.CoreHash, descriptor.DependencyHash, descriptor.BootstrapHash, descriptor.Contract);
            var offer = client.CheckAsync(baseline, CancellationToken.None).GetAwaiter().GetResult();
            if (offer == null || !offer.Descriptor.Equals(descriptor))
                throw new InvalidDataException("Candidate not discovered by Update3");
            var read = client.DownloadAsync(offer, layout, CancellationToken.None).GetAwaiter().GetResult();
            if (!read.Descriptor.Equals(descriptor) || layout.Files.Any(p => !read.CopyFile(p).SequenceEqual(verified.CopyFile(p))))
                throw new InvalidDataException("Candidate readback differs");
        }
        Directory.Move(stage, root); // immutable candidate; no overwriting
        Console.WriteLine("PASS LOCAL_UPDATE candidate discovered and verified by Update3: " + root);
    }
}
