using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace WFAS.HotUpdate
{
    public enum CompatibilityFileState { Unknown, Identical, Changed, Missing, NotApplicable }

    // Disk evidence, not loaded-module identity or installation authorization.
    // No candidate code is loaded. Missing/unreadable files never count as equal.
    public sealed class PublicCompatibilityReport
    {
        internal PublicCompatibilityReport(CompatibilityFileState loader, CompatibilityFileState addin,
            CompatibilityFileState core, bool extraDllsObserved, CompatibilityFileState worker)
        {
            Loader=loader; Addin=addin; Core=core; ExtraDllsObserved=extraDllsObserved; Worker=worker;
        }
        public CompatibilityFileState Loader { get; }
        public CompatibilityFileState Addin { get; }
        public CompatibilityFileState Core { get; }
        public bool ExtraDllsObserved { get; }
        public CompatibilityFileState Worker { get; }
        public bool RestartRequiredByFileEvidence =>
            Loader==CompatibilityFileState.Changed || Loader==CompatibilityFileState.Missing ||
            Addin==CompatibilityFileState.Changed || Addin==CompatibilityFileState.Missing || ExtraDllsObserved ||
            Worker==CompatibilityFileState.Changed || Worker==CompatibilityFileState.Missing;
        // These cannot be inferred from file equality on disk. Future metadata
        // and session adapters must supply independent evidence.
        public bool CandidateContractVerified => false;
        public bool DependencyGraphVerified => false;
        public bool LoadedLoaderVerified => false;
        public bool HotActivationAuthorized => false;
    }

    public static class PublicCompatibilityProbe
    {
        const long MaxDll=64L*1024*1024;
        const long MaxAddin=16384;

        static bool Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
            {
                try
                {
                    if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)return false;
                }
                catch(FileNotFoundException){ }
                catch(DirectoryNotFoundException){ }
            }
            return true;
        }

        // Accept only a verified snapshot in product adapters, after layout validation.
        public static PublicCompatibilityReport Compare(VerifiedPackageSnapshot snapshot,string installRoot)
        {
            if(snapshot==null)throw new ArgumentNullException(nameof(snapshot));
            using(var stream=snapshot.OpenRead())
                return CompareArchive(stream,snapshot.Product,installRoot,snapshot.RevitYear);
        }

        // Offline fixture and inspection API. No signature or layout trust inferred.
        public static PublicCompatibilityReport CompareArchive(Stream stream,PublicProduct product,string installRoot,string year=null)
        {
            if(stream==null||!stream.CanRead||!stream.CanSeek||stream.Position!=0||stream.Length<=0||stream.Length>100L*1024*1024)
                throw new InvalidDataException("Invalid compatibility archive.");
            string folder,loader,core;
            switch(product)
            {
                case PublicProduct.Tools: folder="VKiPT_Utilities";loader="VKiPT.Utilities.dll";core="VKiPT.Utilities.Core.dll";break;
                case PublicProduct.PBCord: folder="PBCord";loader="PBCord.Loader.dll";core="PBCord.dll";break;
                case PublicProduct.Calculations: folder="WFAS_Calculations";loader="WFAS.Calculations.Loader.dll";core="WFAS.Calculations.Core.dll";break;
                default:throw new ArgumentOutOfRangeException(nameof(product));
            }
            string root=Path.GetFullPath(installRoot);
            string productDir=Path.Combine(root,folder);
            string loaderRel=folder+"/"+loader,coreRel=folder+"/"+core,addinRel=folder+".addin";
            var names=new HashSet<string>(new[]{loaderRel,coreRel,addinRel},StringComparer.Ordinal);
            var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read,true))
            {
                if(zip.Entries.Count>80)throw new InvalidDataException("Too many archive entries.");
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var entry in zip.Entries)
                {
                    string name=entry.FullName.Replace('\\','/');
                    if(!seen.Add(name))throw new InvalidDataException("Duplicate archive entry.");
                    if(names.Contains(name))entries.Add(name,entry);
                }
                if(entries.Count!=names.Count)throw new InvalidDataException("Incomplete compatibility archive.");
                var loaderState=CompareFile(entries[loaderRel],Path.Combine(productDir,loader),MaxDll);
                var addinState=CompareFile(entries[addinRel],Path.Combine(root,addinRel),MaxAddin);
                var coreState=CompareFile(entries[coreRel],Path.Combine(productDir,core),MaxDll);
                // Current package schemas distribute only the two primary DLLs.
                // Extra DLLs on disk require review; no absence claim for transitive references.
                bool extraDlls=false;
                try
                {
                    if(Ordinary(productDir)&&Directory.Exists(productDir))
                        extraDlls=Directory.EnumerateFiles(productDir,"*",SearchOption.TopDirectoryOnly)
                            .Any(p=>p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&
                                !string.Equals(Path.GetFileName(p),loader,StringComparison.OrdinalIgnoreCase)&&
                                !string.Equals(Path.GetFileName(p),core,StringComparison.OrdinalIgnoreCase));
                }
                catch(IOException){ }
                catch(UnauthorizedAccessException){ }
                var worker=CompareWorker(zip,product,year,folder,productDir);
                return new PublicCompatibilityReport(loaderState,addinState,coreState,extraDlls,worker);
            }
        }

        // File evidence only. The product-specific signed layout validator
        // independently enforces the approved worker pins. This method cannot
        // establish the identity of the worker running in a Revit session.
        static CompatibilityFileState CompareWorker(ZipArchive zip,PublicProduct product,string year,string folder,string productDir)
        {
            string prefix=folder+"/MetadataWorker/",dir=Path.Combine(productDir,"MetadataWorker");
            var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
            bool archiveDirectory=false;
            long total=0;
            foreach(var entry in zip.Entries)
            {
                string name=entry.FullName.Replace('\\','/');
                if(!name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))continue;
                if(name==prefix && entry.Length==0){archiveDirectory=true;continue;}
                string leaf=name.Substring(prefix.Length);
                if(!name.StartsWith(prefix,StringComparison.Ordinal)||
                    !System.Text.RegularExpressions.Regex.IsMatch(leaf,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,100}\z")||
                    entries.Count>=32||entry.Length<=0||entry.Length>MaxDll||entry.Length>128L*1024*1024-total)
                    throw new InvalidDataException("Invalid worker comparison entry.");
                total+=entry.Length;
                entries.Add(leaf,entry);
            }
            if(archiveDirectory&&entries.Count==0)throw new InvalidDataException("Empty worker directory.");
            bool needed=year=="2024"&&product!=PublicProduct.Calculations;
            bool applicable=year==null?entries.Count>0:needed;
            if(needed&&entries.Count>0&&(!entries.ContainsKey("WFAS.MetadataWorker.exe")||
                !entries.ContainsKey("WFAS.MetadataWorker.exe.config")))
                throw new InvalidDataException("Incomplete worker closure.");
            try
            {
                if(!Ordinary(dir)||File.Exists(dir))return CompatibilityFileState.Unknown;
                bool installed=Directory.Exists(dir);
                if(!applicable)
                    return entries.Count!=0||installed?CompatibilityFileState.Changed:CompatibilityFileState.NotApplicable;
                if(!installed)return CompatibilityFileState.Missing;
                if(entries.Count==0)return CompatibilityFileState.Changed;
                var files=Directory.EnumerateFileSystemEntries(dir).Take(33).ToArray();
                if(files.Length!=entries.Count)return CompatibilityFileState.Changed;
                foreach(string file in files)
                {
                    if(!Ordinary(file)||Directory.Exists(file))return CompatibilityFileState.Unknown;
                    if(!entries.TryGetValue(Path.GetFileName(file),out var entry))return CompatibilityFileState.Changed;
                    var state=CompareFile(entry,file,MaxDll);
                    if(state!=CompatibilityFileState.Identical)return state;
                }
                return CompatibilityFileState.Identical;
            }
            catch(IOException){return CompatibilityFileState.Unknown;}
            catch(UnauthorizedAccessException){return CompatibilityFileState.Unknown;}
        }

        static CompatibilityFileState CompareFile(ZipArchiveEntry entry,string path,long limit)
        {
            if(entry.Length<=0||entry.Length>limit)throw new InvalidDataException("Invalid candidate file size.");
            string expected;
            // Bound actual expansion, not just the central directory declaration.
            using(var input=entry.Open())
            using(var hash=System.Security.Cryptography.SHA256.Create())
            {
                var buffer=new byte[81920];long total=0;int count;
                while((count=input.Read(buffer,0,buffer.Length))>0)
                {
                    if(count>entry.Length-total)throw new InvalidDataException("Expanded file exceeds declared size.");
                    hash.TransformBlock(buffer,0,count,buffer,0);total+=count;
                }
                if(total!=entry.Length)throw new InvalidDataException("Incomplete candidate file.");
                hash.TransformFinalBlock(new byte[0],0,0);
                expected=BitConverter.ToString(hash.Hash).Replace("-","").ToLowerInvariant();
            }
            try
            {
                if(!Ordinary(path)||Directory.Exists(path))return CompatibilityFileState.Unknown;
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    if(file.Length<=0||file.Length>limit)return CompatibilityFileState.Unknown;
                    if(file.Length!=entry.Length)return CompatibilityFileState.Changed;
                    return string.Equals(UpdatePolicy.Sha256(file),expected,StringComparison.Ordinal)?
                        CompatibilityFileState.Identical:CompatibilityFileState.Changed;
                }
            }
            catch(FileNotFoundException){return CompatibilityFileState.Missing;}
            catch(DirectoryNotFoundException){return CompatibilityFileState.Missing;}
            catch(IOException){return CompatibilityFileState.Unknown;}
            catch(UnauthorizedAccessException){return CompatibilityFileState.Unknown;}
        }
    }
}
