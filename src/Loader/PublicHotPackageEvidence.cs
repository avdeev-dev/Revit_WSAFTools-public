using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace WFAS.HotUpdate
{
    // Loader-side byte preparation only. The caller still needs the actual
    // session/PE contract, idle gates, limits and accepted persistence/rollback.
    internal static class PublicHotPackageEvidence
    {
        const long MaxDll=64L*1024*1024;
        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Reparse point in installed components.");
        }
        static byte[] Read(ZipArchiveEntry e,long limit)
        {
            if(e.Length<=0||e.Length>limit)throw new InvalidDataException("Invalid entry size.");
            byte[] data=new byte[(int)e.Length];
            using(var input=e.Open())
            {
                int offset=0;
                while(offset<data.Length){int n=input.Read(data,offset,data.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
                if(input.ReadByte()!=-1)throw new InvalidDataException("Expanded ZIP length mismatch.");
            }
            return data;
        }
        static string Hash(byte[] data)
        {using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");}
        static bool Same(byte[] data,string path)
        {
            Ordinary(path);
            using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create())
                return input.Length==data.LongLength&&BitConverter.ToString(sha.ComputeHash(input)).Replace("-","")==Hash(data);
        }
        internal static byte[] Prepare(ReceivedPublicPackage package,PublicProduct product,string year,
            ReleaseChannel installedChannel,string loaderLocation)
        {
            if(package==null||package.Product!=product||package.Year!=year||package.Channel!=installedChannel||
                (product!=PublicProduct.Tools&&product!=PublicProduct.PBCord))
                throw new InvalidDataException("Public hot route identity mismatch.");
            bool tools=product==PublicProduct.Tools;
            string id=tools?"WFAS_Tools":"PBCord",folder=tools?"VKiPT_Utilities":"PBCord";
            string loader=tools?"VKiPT.Utilities.dll":"PBCord.Loader.dll",core=tools?"VKiPT.Utilities.Core.dll":"PBCord.dll";
            string dir=Path.GetDirectoryName(Path.GetFullPath(loaderLocation)),root=Path.GetDirectoryName(dir);
            if(Path.GetFileName(dir)!=folder||Path.GetFileName(loaderLocation)!=loader)
                throw new InvalidDataException("Nonstandard loaded loader path.");
            Ordinary(loaderLocation);
            if(Directory.EnumerateFiles(dir,"*",SearchOption.TopDirectoryOnly).Any(p=>
                p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)&&
                !string.Equals(Path.GetFileName(p),loader,StringComparison.OrdinalIgnoreCase)&&
                !string.Equals(Path.GetFileName(p),core,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unexpected installed dependency.");
            var required=new HashSet<string>(new[]{folder+"/"+loader,folder+"/"+core,folder+".addin"},StringComparer.Ordinal);
            string pdb=folder+"/VKiPT.Utilities.Core.pdb";
            if(tools)required.UnionWith(new[]{"VKiPT_Utilities_B.addin","INSTALL.bat","UNINSTALL.bat","ROLLBACK.bat","revit_version.txt"});
            using(var stream=package.OpenRead())
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read))
            {
                var pins=MetadataWorkerPackage.Approved(id,year);
                var worker=MetadataWorkerPackage.VerifyArchive(zip,id,year,pins);
                var installed=MetadataWorkerPackage.VerifyDirectory(root,id,year,pins);
                if(!worker.SequenceEqual(installed,StringComparer.Ordinal)||(year=="2024"&&worker.Length==0))
                    throw new InvalidDataException("Worker migration requires full installation.");
                required.UnionWith(worker);
                var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long expanded=0;
                foreach(var e in zip.Entries)
                {
                    string name=e.FullName.Replace('\\','/');
                    if(!seen.Add(name))throw new InvalidDataException("Duplicate ZIP entry.");
                    if((name==folder+"/"||MetadataWorkerPackage.IsDirectoryEntry(name,id))&&e.Length==0)continue;
                    if(name!="SHA256SUMS.txt"&&!required.Contains(name)&&!(tools&&name==pdb))
                        throw new InvalidDataException("Unexpected ZIP entry.");
                    long cap=name.EndsWith(".dll",StringComparison.Ordinal)||name==pdb||worker.Contains(name,StringComparer.Ordinal)?MaxDll:
                        name.EndsWith(".bat",StringComparison.Ordinal)?1024*1024:16384;
                    if(e.Length<=0||e.Length>cap||e.Length>256L*1024*1024-expanded)
                        throw new InvalidDataException("ZIP expansion limit.");
                    expanded+=e.Length;entries.Add(name,e);
                }
                if(tools&&entries.ContainsKey(pdb))required.Add(pdb);
                if(entries.Count!=required.Count+1||!entries.ContainsKey("SHA256SUMS.txt")||!required.All(entries.ContainsKey))
                    throw new InvalidDataException("Incomplete signed package.");
                var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
                using(var lines=new StringReader(Encoding.ASCII.GetString(Read(entries["SHA256SUMS.txt"],16384))))
                {
                    string line;while((line=lines.ReadLine())!=null)
                    {
                        var fields=line.Split('|');
                        if(fields.Length!=2||!Regex.IsMatch(fields[0],@"\A[0-9a-fA-F]{64}\z"))
                            throw new InvalidDataException("Invalid checksum row.");
                        string name=fields[1].Replace('\\','/');
                        if(!required.Contains(name)||hashes.ContainsKey(name))throw new InvalidDataException("Unexpected checksum row.");
                        hashes.Add(name,fields[0].ToUpperInvariant());
                    }
                }
                if(hashes.Count!=required.Count)throw new InvalidDataException("Incomplete checksum rows.");
                byte[] candidate=null;
                foreach(string name in required)
                {
                    byte[] data=Read(entries[name],MaxDll);
                    if(Hash(data)!=hashes[name])throw new InvalidDataException("Signed package inner hash mismatch.");
                    if(name==folder+"/"+core)candidate=data;
                    if(name==folder+"/"+loader&&!Same(data,loaderLocation))throw new InvalidDataException("Loader changed.");
                    if(name==folder+".addin"&&!Same(data,Path.Combine(root,folder+".addin")))throw new InvalidDataException("Add-in changed.");
                    if(tools&&name=="revit_version.txt"&&Encoding.ASCII.GetString(data).Trim()!=year)throw new InvalidDataException("Year marker mismatch.");
                }
                if(tools&&File.Exists(Path.Combine(root,"VKiPT_Utilities_B.addin")))
                    throw new InvalidDataException("Alternative add-in requires full review.");
                if(candidate==null)throw new InvalidDataException("Core missing.");
                return candidate;
            }
        }
    }
}
