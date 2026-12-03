using System;
using System.IO;
using System.Security.Cryptography;
using WFAS.HotUpdate;

namespace VKiPT.Utilities
{
    // Diagnostics-only adapter. No UI caller, queue publication or installation.
    internal static class PublicToolsPackageInspector
    {
        static void CheckOrdinaryAncestors(string path)
        {
            for (string p=Path.GetFullPath(path); !string.IsNullOrEmpty(p); p=Path.GetDirectoryName(p))
                if (Directory.Exists(p) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Недопустимый путь проверки пакета.");
        }

        internal static PublicUpdateRoute InspectSignedPackage(string zipPath, PublicRelease release,
            ReleaseChannel selectedChannel, string approvedCommit, RSAParameters trustedPublicKey,
            ReleaseChannel installedChannel, bool revitOpen)
        {
            PublicCompatibilityReport ignored;
            return InspectSignedPackage(zipPath,release,selectedChannel,approvedCommit,trustedPublicKey,installedChannel,revitOpen,out ignored);
        }

        internal static PublicUpdateRoute InspectSignedPackage(string zipPath, PublicRelease release,
            ReleaseChannel selectedChannel, string approvedCommit, RSAParameters trustedPublicKey,
            ReleaseChannel installedChannel, bool revitOpen, out PublicCompatibilityReport evidence)
        {
            return PrepareSignedPackage(zipPath,release,selectedChannel,approvedCommit,trustedPublicKey,installedChannel,revitOpen,out evidence).Route;
        }

        internal static PreparedPublicUpdate PrepareSignedPackage(string zipPath, PublicRelease release,
            ReleaseChannel selectedChannel, string approvedCommit, RSAParameters trustedPublicKey,
            ReleaseChannel installedChannel, bool revitOpen, out PublicCompatibilityReport evidence)
        {
            evidence=null;
            var snapshot=VerifiedUpdateHandoff.ReverifyForHandoff(zipPath,release,PublicProduct.Tools,
                PackageSafety.RevitYear,selectedChannel,approvedCommit,trustedPublicKey);
            ValidateSnapshot(snapshot);
            // Derive the installation root from the actual loaded loader, not a configured path.
            var loaders=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(
                AppDomain.CurrentDomain.GetAssemblies(),a=>!a.IsDynamic&&a.GetName().Name=="VKiPT.Utilities"));
            if(loaders.Length!=1)throw new InvalidDataException("Не удалось однозначно определить загрузчик.");
            string location=loaders[0].Location;
            if(string.IsNullOrEmpty(location)||!string.Equals(Path.GetFileName(location),"VKiPT.Utilities.dll",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Нестандартный путь загрузчика.");
            string dir=Path.GetDirectoryName(location);
            if(!string.Equals(Path.GetFileName(dir),"VKiPT_Utilities",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Нестандартная папка загрузчика.");
            string installRoot=Path.GetDirectoryName(dir);
            evidence=PublicCompatibilityProbe.Compare(snapshot,installRoot);
            // Disk comparison is advisory. Loaded loader bytes, candidate contract,
            // dependency references and review remain unverified. No hot candidate.
            return VerifiedUpdateHandoff.PrepareDiagnostic(snapshot,PublicProduct.Tools,PackageSafety.RevitYear,
                installedChannel,UpdateService.Current,true,revitOpen);
        }

        internal static void ValidateSnapshot(VerifiedPackageSnapshot snapshot)
        {
            if (snapshot==null || snapshot.Product!=PublicProduct.Tools || snapshot.RevitYear!=PackageSafety.RevitYear)
                throw new InvalidDataException("Пакет другого продукта или года Revit.");
            string root=Path.Combine(PluginPaths.AppData,"updates","Revit"+PackageSafety.RevitYear);
            CheckOrdinaryAncestors(root);
            Directory.CreateDirectory(root);
            CheckOrdinaryAncestors(root);
            string work=Path.Combine(root,"inspect_"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                CheckOrdinaryAncestors(work);
                using (var input=snapshot.OpenRead()) PackageSafety.Extract(input,work);
                PackageSafety.VerifyPublicLayout(work,snapshot.Version);
            }
            finally
            {
                // Only the operation-owned inspection directory; no installed files touched.
                try { CheckOrdinaryAncestors(work); Directory.Delete(work,true); } catch { }
            }
        }
    }
}
