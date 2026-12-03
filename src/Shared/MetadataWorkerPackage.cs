using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace WFAS.HotUpdate
{
    // Reviewed development closure; public release authorization is separate.
    // Candidate deployment contract. Pin tables are reviewed source, never read
    // from an installed worker, an archive manifest or a remote endpoint.
    internal static class MetadataWorkerPackage
    {
        internal const string Exe = "WFAS.MetadataWorker.exe";
        internal const long MaxFile = 64L*1024*1024, MaxTotal = 128L*1024*1024;
        internal const int MaxFiles = 32;

        // Canonical ASCII digest|filename\n rows. These literals are the only
        // source of approved build/package pins; the Python build helper reads
        // exactly the same reviewed values. Empty is an intentional closed gate.
        internal const string Tools2024Pins = "2D78D770C9CB997199154AE8C018B9F1D1EFBC86729F7264DDE6DBAD2A12CAC3|System.Buffers.dll\n6AD5F2C1D2EAECE99F55F455D3B4A4E1A306AB54A2856744DB1AD5E57A168902|System.Collections.Immutable.dll\nD5E8E4866F9CFA66F7765660F84B210198893E55335487AFE5EBDA342C0E913D|System.Memory.dll\n20C2FA81B8C70D651099D762954F285FD4F942E63B2D7217C145DAB8D4B2F4C9|System.Numerics.Vectors.dll\n5FDF3516E92D059925B7AD7CB5E4954462DAFAA68189C2CE2B3CED8F020DD51C|System.Reflection.Metadata.dll\n08CBD7278B66F1E68425A82D4B97181A4130D93E3DD91831407ABA7212CCDACF|System.Runtime.CompilerServices.Unsafe.dll\n88824AECACEDE6968FD7135A64C278F726B0968F41B6831E33E678B55227E165|WFAS.MetadataWorker.exe\n051099983B896673909E01A1F631B6652ABB88DA95C9F06F3EFEF4BE033091FA|WFAS.MetadataWorker.exe.config\n";
        internal const string PBCord2024Pins = "2D78D770C9CB997199154AE8C018B9F1D1EFBC86729F7264DDE6DBAD2A12CAC3|System.Buffers.dll\n6AD5F2C1D2EAECE99F55F455D3B4A4E1A306AB54A2856744DB1AD5E57A168902|System.Collections.Immutable.dll\nD5E8E4866F9CFA66F7765660F84B210198893E55335487AFE5EBDA342C0E913D|System.Memory.dll\n20C2FA81B8C70D651099D762954F285FD4F942E63B2D7217C145DAB8D4B2F4C9|System.Numerics.Vectors.dll\n5FDF3516E92D059925B7AD7CB5E4954462DAFAA68189C2CE2B3CED8F020DD51C|System.Reflection.Metadata.dll\n08CBD7278B66F1E68425A82D4B97181A4130D93E3DD91831407ABA7212CCDACF|System.Runtime.CompilerServices.Unsafe.dll\n88824AECACEDE6968FD7135A64C278F726B0968F41B6831E33E678B55227E165|WFAS.MetadataWorker.exe\n051099983B896673909E01A1F631B6652ABB88DA95C9F06F3EFEF4BE033091FA|WFAS.MetadataWorker.exe.config\n";

        internal static Dictionary<string,string> Approved(string product, string year)
        {
            var pins=new Dictionary<string,string>(StringComparer.Ordinal);
            if(!Supported(product,year))return pins;
            string rows=product=="WFAS_Tools"?Tools2024Pins:PBCord2024Pins;
            if(rows.Length==0)return pins;
            if(rows.Length>8192||!rows.EndsWith("\n",StringComparison.Ordinal))
                throw new InvalidDataException("Invalid approved worker pin table.");
            foreach(string row in rows.Substring(0,rows.Length-1).Split('\n'))
            {
                var fields=row.Split('|');
                if(fields.Length!=2||pins.ContainsKey(fields[1]))
                    throw new InvalidDataException("Invalid approved worker pin row.");
                pins.Add(fields[1],fields[0]);
            }
            Paths(product,year,pins);
            if(string.Concat(pins.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Value+"|"+x.Key+"\n"))!=rows)
                throw new InvalidDataException("Noncanonical approved worker pin table.");
            return pins;
        }
        internal static bool Supported(string product,string year)
        { return year=="2024" && (product=="WFAS_Tools" || product=="PBCord"); }

        internal static string Prefix(string product)
        {
            if(product=="WFAS_Tools")return "VKiPT_Utilities/MetadataWorker";
            if(product=="PBCord")return "PBCord/MetadataWorker";
            if(product=="WFAS_Calculations")return "WFAS_Calculations/MetadataWorker";
            throw new InvalidDataException("Unknown worker product.");
        }
        internal static bool IsWorkerPath(string path,string product)
        {
            string p=path.Replace('\\','/'), prefix=Prefix(product);
            return p.Equals(prefix,StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith(prefix+"/",StringComparison.OrdinalIgnoreCase);
        }
        internal static bool IsDirectoryEntry(string path,string product)
        { return path.Replace('\\','/')==Prefix(product)+"/"; }

        static bool Allowed(string name)
        {
            return Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,100}\z") &&
                !Regex.IsMatch(name,@"\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)",RegexOptions.IgnoreCase) &&
                (name==Exe || name==Exe+".config" || name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase));
        }
        internal static string[] Paths(string product,string year,IDictionary<string,string> pins)
        {
            if(pins==null)throw new InvalidDataException("Missing worker trust policy.");
            if(pins.Count==0)return new string[0];
            if(!Supported(product,year)||pins.Count<2||pins.Count>MaxFiles||
                !pins.Keys.Contains(Exe,StringComparer.Ordinal)||!pins.Keys.Contains(Exe+".config",StringComparer.Ordinal)||
                pins.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=pins.Count||
                pins.Any(x=>!Allowed(x.Key)||!Regex.IsMatch(x.Value??"",@"\A[0-9A-F]{64}\z")))
                throw new InvalidDataException("Invalid approved worker closure.");
            return pins.Keys.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>Prefix(product)+"/"+x).ToArray();
        }
        static void VerifyBytes(Stream stream,long length,string digest)
        {
            if(length<=0||length>MaxFile)throw new InvalidDataException("Worker file size.");
            using(var sha=SHA256.Create())
            {
                byte[] buffer=new byte[81920]; long total=0; int n;
                while((n=stream.Read(buffer,0,buffer.Length))>0)
                {
                    if(n>length-total)throw new InvalidDataException("Worker entry size mismatch.");
                    total+=n;sha.TransformBlock(buffer,0,n,buffer,0);
                }
                sha.TransformFinalBlock(new byte[0],0,0);
                if(total!=length||BitConverter.ToString(sha.Hash).Replace("-","")!=digest)
                    throw new InvalidDataException("Worker hash mismatch.");
            }
        }
        // Returns exact approved relative file paths, or an empty list for legacy.
        // Existing product validators still verify the complete package/manifest.
        internal static string[] VerifyArchive(ZipArchive zip,string product,string year,IDictionary<string,string> pins)
        {
            if(zip.Entries.Count>80)throw new InvalidDataException("Too many package entries.");
            var expected=Paths(product,year,pins);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            bool directory=false, present=false;long total=0;
            foreach(var entry in zip.Entries)
            {
                string name=entry.FullName.Replace('\\','/');
                if(!IsWorkerPath(name,product))continue;
                present=true;
                if(IsDirectoryEntry(name,product)&&entry.Length==0&&!directory)
                { directory=true;continue; }
                if(!expected.Contains(name,StringComparer.Ordinal)||!seen.Add(name)||
                    entry.Length<=0||entry.Length>MaxFile||entry.Length>MaxTotal-total)
                    throw new InvalidDataException("Unapproved or duplicate worker ZIP component.");
                total+=entry.Length;
                using(var input=entry.Open())VerifyBytes(input,entry.Length,pins[name.Substring(Prefix(product).Length+1)]);
            }
            if(!present)return new string[0];
            if(expected.Length==0||seen.Count!=expected.Length)throw new InvalidDataException("Incomplete/unapproved worker ZIP closure.");
            return expected;
        }

        static void Ordinary(string path)
        {
            for(string p=Path.GetFullPath(path);!string.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
            {
                FileAttributes a;
                try{a=File.GetAttributes(p);}catch(FileNotFoundException){continue;}catch(DirectoryNotFoundException){continue;}
                if((a&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Worker reparse point.");
            }
        }
        internal static string[] VerifyDirectory(string root,string product,string year,IDictionary<string,string> pins)
        {
            var expected=Paths(product,year,pins);
            string dir=Path.Combine(root,Prefix(product).Replace('/',Path.DirectorySeparatorChar));
            Ordinary(dir);
            if(!Directory.Exists(dir))
            {
                if(File.Exists(dir))throw new InvalidDataException("Worker path is a file.");
                return new string[0];
            }
            if(expected.Length==0)throw new InvalidDataException("Worker closure not approved.");
            var seen=new HashSet<string>(StringComparer.Ordinal);long total=0;
            foreach(string path in Directory.EnumerateFileSystemEntries(dir).Take(MaxFiles+1))
            {
                Ordinary(path);
                string name=Path.GetFileName(path),rel=Prefix(product)+"/"+name;
                if(!expected.Contains(rel,StringComparer.Ordinal)||!seen.Add(rel)||Directory.Exists(path))
                    throw new InvalidDataException("Unexpected worker file.");
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                {
                    long size=stream.Length;
                    if(size<=0||size>MaxFile||size>MaxTotal-total)throw new InvalidDataException("Worker closure size.");
                    total+=size;VerifyBytes(stream,size,pins[name]);
                }
            }
            if(seen.Count!=expected.Length)throw new InvalidDataException("Incomplete worker closure.");
            return expected;
        }

        // Developer-only packaging. Stage must be fresh and outside the supplied
        // runtime. Do not use this method to write a live installation.
        // Exact bytes are verified before and after the copy; no supplied manifest
        // or adjacent pin file can establish trust.
        internal static void AttachReviewedRuntime(string stageRoot,string runtime,string product,string year)
        {
            var pins=Approved(product,year);
            if(pins.Count==0)throw new InvalidDataException("No reviewed Worker closure for target.");
            string stage=Path.GetFullPath(stageRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string source=Path.GetFullPath(runtime).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            Ordinary(stage);Ordinary(source);
            if(!Directory.Exists(stage)||!Directory.Exists(source)||
                (Path.GetFileName(stage)!="native-package"&&!Regex.IsMatch(Path.GetFileName(stage),@"\A(?:package-|ci-stage-)[0-9a-f]{32}\z"))||
                string.Equals(stage,source,StringComparison.OrdinalIgnoreCase)||
                stage.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
                source.StartsWith(stage+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
                File.Exists(Path.Combine(stage,"SHA256SUMS.txt")))
                throw new InvalidDataException("Invalid Worker staging root or runtime location.");
            string destination=Path.Combine(stage,Prefix(product).Replace('/',Path.DirectorySeparatorChar));
            Ordinary(destination);
            if(!Directory.Exists(Path.GetDirectoryName(destination))||Directory.Exists(destination)||File.Exists(destination))
                throw new InvalidDataException("Worker stage already exists or product directory missing.");
            var names=Directory.EnumerateFileSystemEntries(source).Take(MaxFiles+1).Select(Path.GetFileName).ToArray();
            if(names.Length!=pins.Count||!new HashSet<string>(names,StringComparer.Ordinal).SetEquals(pins.Keys))
                throw new InvalidDataException("Unexpected reviewed runtime membership.");
            // Hold the exact verified file handles during copy; do not reopen source paths.
            var opened=new Dictionary<string,FileStream>(StringComparer.Ordinal);
            var created=new List<string>();
            bool made=false;
            try
            {
                long total=0;
                foreach(var pair in pins.OrderBy(x=>x.Key,StringComparer.Ordinal))
                {
                    string path=Path.Combine(source,pair.Key);Ordinary(path);
                    var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    opened.Add(pair.Key,stream);
                    long size=stream.Length;
                    if(size<=0||size>MaxFile||size>MaxTotal-total)
                        throw new InvalidDataException("Worker runtime size.");
                    total+=size;VerifyBytes(stream,size,pair.Value);stream.Position=0;
                }
                Directory.CreateDirectory(destination);made=true;
                foreach(var pair in opened)
                {
                    string path=Path.Combine(destination,pair.Key);
                    using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                    {
                        created.Add(path);
                        pair.Value.CopyTo(output);output.Flush(true);
                        output.Position=0;VerifyBytes(output,output.Length,pins[pair.Key]);
                    }
                }
                if(VerifyDirectory(stage,product,year,pins).Length!=pins.Count)
                    throw new InvalidDataException("Incomplete staged Worker closure.");
            }
            catch
            {
                foreach(string file in created)try{File.Delete(file);}catch{}
                if(made)try{Directory.Delete(destination,false);}catch{}
                throw;
            }
            finally{foreach(var stream in opened.Values)stream.Dispose();}
        }

        // Used at the end of a closed-Revit installation/restore; only an
        // empty managed worker directory may be removed, never recursive delete.
        internal static void RemoveEmpty(string root,string product)
        {
            string dir=Path.Combine(root,Prefix(product).Replace('/',Path.DirectorySeparatorChar));
            Ordinary(dir);
            if(Directory.Exists(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir,false);
        }

        internal static void RequireSameWorker(string left,string right,string product,string year)
        {
            var pins=Approved(product,year);
            var a=VerifyDirectory(left,product,year,pins);
            var b=VerifyDirectory(right,product,year,pins);
            if(!a.SequenceEqual(b,StringComparer.Ordinal))throw new InvalidDataException("Worker change requires closed-Revit installation.");
        }
    }
}
