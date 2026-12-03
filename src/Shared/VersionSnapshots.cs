using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VKiPT.Utilities
{
    // Shared by the loader, core and standalone installer. No executable is launched.
    internal static class VersionSnapshots
    {
        internal const string Core = @"VKiPT_Utilities\VKiPT.Utilities.Core.dll";
        internal const string Loader = @"VKiPT_Utilities\VKiPT.Utilities.dll";
        internal static readonly string[] Targets = { Core, Loader, @"VKiPT_Utilities\github.ini", @"VKiPT_Utilities\permissions.json", "VKiPT_Utilities.addin", @"VKiPT_Utilities\revit_version.txt", @"VKiPT_Utilities\VKiPT.Utilities.Core.pdb" };
        internal static string State { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities"); } }
        internal static string Back(string year) { if (!new[]{"2024","2025","2026","2027"}.Contains(year)) throw new ArgumentException("Revit year"); return Path.Combine(State,"backups","Revit"+year); }
        internal static string Dest(string year) { Back(year); return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Autodesk","Revit","Addins",year); }
        internal static string Hash(string p) { using(var f=File.OpenRead(p)) using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(f)).Replace("-",""); }
        static void Ordinary(string p) { if ((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) throw new IOException("Недопустимая ссылка: "+p); }
        static string PathAt(string root,string name) { Ordinary(root); string p=Path.Combine(root,name); string parent=Path.GetDirectoryName(p); if(Directory.Exists(parent)) Ordinary(parent); if(File.Exists(p)) Ordinary(p); return p; }
        internal static void Copy(string from,string to) { string hash=Hash(from); Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from,to,true); if(Hash(to)!=hash) throw new IOException("Копия повреждена: "+to); }
        internal static IDisposable Lock(string year) { string b=Back(year); Directory.CreateDirectory(b); string tmp=Path.Combine(b,"lock_"+Guid.NewGuid().ToString("N")), dst=Path.Combine(b,"install.lock"); Directory.CreateDirectory(tmp); try { Directory.Move(tmp,dst); } catch { Directory.Delete(tmp); throw new IOException("Уже выполняется установка или откат."); } return new Lease(dst); }
        sealed class Lease:IDisposable { readonly string p; public Lease(string path){p=path;} public void Dispose(){try{Directory.Delete(p);}catch{}} }
        internal static string Create(string year) {
            string dest=Dest(year); if(!File.Exists(Path.Combine(dest,Core))) return null;
            string s=Path.Combine(Back(year),"verified_"+DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")+"_"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(s);
            var rows=new List<string>{year};
            foreach(string n in Targets){string src=PathAt(dest,n); if(File.Exists(src)){string dst=Path.Combine(s,n);Copy(src,dst);rows.Add(Hash(dst)+"|"+n);}else rows.Add("ABSENT|"+n);}
            File.WriteAllLines(Path.Combine(s,"snapshot.sha256"),rows,new UTF8Encoding(false)); Verify(s,year); return s;
        }
        internal static Dictionary<string,string> Verify(string s,string year) {
            string b=Path.GetFullPath(Back(year)).TrimEnd('\\'); s=Path.GetFullPath(s);
            if(!String.Equals(Path.GetDirectoryName(s),b,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(s).StartsWith("verified_",StringComparison.Ordinal)) throw new IOException("Неизвестная резервная копия.");
            Ordinary(b); Ordinary(s); var manifest=new FileInfo(PathAt(s,"snapshot.sha256")); if(!manifest.Exists||manifest.Length>8192) throw new IOException("Нет манифеста копии.");
            string[] rows=File.ReadAllLines(manifest.FullName); if(rows.Length!=Targets.Length+1||rows[0]!=year) throw new IOException("Неверный год или формат копии.");
            var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string row in rows.Skip(1)){string[] x=row.Split('|');if(x.Length!=2||!Targets.Contains(x[1],StringComparer.OrdinalIgnoreCase)||map.ContainsKey(x[1]))throw new IOException("Неверный манифест."); string p=PathAt(s,x[1]); if(x[0]=="ABSENT"){if(File.Exists(p))throw new IOException("Лишний файл: "+x[1]);}else if(!File.Exists(p)||Hash(p)!=x[0])throw new IOException("SHA-256: "+x[1]);map.Add(x[1],x[0]);}
            foreach(string n in new[]{Core,Loader,"VKiPT_Utilities.addin"})if(map[n]=="ABSENT")throw new IOException("Неполная копия: "+n);
            foreach(string n in new[]{Core,Loader})if(FileVersionInfo.GetVersionInfo(Path.Combine(s,n)).ProductName!="VKiPT Utilities Revit "+year)throw new IOException("DLL другого года: "+n);
            return map;
        }
        internal static string Version(string s){try{foreach(string n in new[]{Core,@"plugin\VKiPT.Utilities.Core.dll"}){string p=Path.Combine(s,n);if(File.Exists(p))return FileVersionInfo.GetVersionInfo(p).FileVersion;}}catch{}return "?";}
        internal static string[] List(string year){string b=Back(year);return Directory.Exists(b)?Directory.GetDirectories(b).Where(x=>Path.GetFileName(x).StartsWith("verified_")||Path.GetFileName(x).StartsWith("snapshot_")||Path.GetFileName(x).StartsWith("ui_snapshot_")).OrderByDescending(x=>Directory.GetCreationTimeUtc(x)).ToArray():new string[0];}
        internal static bool Valid(string s,string year){try{Verify(s,year);return true;}catch{return false;}}
        internal static void Restore(string s,string year){var map=Verify(s,year);string d=Dest(year);if(new[]{d,s}.Any(root=>Directory.Exists(Path.Combine(root,"VKiPT_Utilities","MetadataWorker"))||File.Exists(Path.Combine(root,"VKiPT_Utilities","MetadataWorker"))))throw new IOException("Откат комплекта MetadataWorker выполняется через Developer Center.");Directory.CreateDirectory(d);foreach(string n in Targets){string to=PathAt(d,n);if(map[n]=="ABSENT"){if(File.Exists(to))File.Delete(to);}else {Copy(PathAt(s,n),to);if(Hash(to)!=map[n])throw new IOException("SHA-256 после восстановления: "+n);}}}
        internal static int Keep(string year){int n;try{if(int.TryParse(File.ReadAllText(Path.Combine(Back(year),"keep.txt")),out n)&&n>=1&&n<=100)return n;}catch{}return 5;}
        internal static void Prune(string year,string preserve){try{var candidates=List(year).Where(x=>Valid(x,year)).OrderByDescending(x=>Directory.GetCreationTimeUtc(x)).ToArray();var keep=new HashSet<string>(candidates.Take(Keep(year)),StringComparer.OrdinalIgnoreCase);if(preserve!=null)keep.Add(preserve);foreach(string s in candidates)if(!keep.Contains(s)){foreach(string n in Targets){string p=PathAt(s,n);if(File.Exists(p))File.Delete(p);}File.Delete(PathAt(s,"snapshot.sha256"));string sub=Path.Combine(s,"VKiPT_Utilities");if(Directory.Exists(sub))Directory.Delete(sub);Directory.Delete(s);}}catch{/* Retention failure must not invalidate a successful installation. */}}
        internal static void Log(string year,string text){try{Directory.CreateDirectory(State);File.AppendAllText(Path.Combine(State,"versions-utf8.log"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" | Revit "+year+" | "+text+Environment.NewLine,new UTF8Encoding(true));}catch{}}
    }
}
