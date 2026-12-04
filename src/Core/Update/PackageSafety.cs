using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities
{
    /// <summary>Проверка и локальное staging полного пакета. Никаких неизвестных файлов, путей или DLL другого года.</summary>
    internal static class PackageSafety
    {
#if REVIT2024
        public const string RevitYear = "2024";
#elif REVIT2025
        public const string RevitYear = "2025";
#elif REVIT2026
        public const string RevitYear = "2026";
#elif REVIT2027
        public const string RevitYear = "2027";
#else
#error Unsupported Revit version
#endif
        const long MaxArchive = 100L * 1024 * 1024;
        const long MaxExpanded = 256L * 1024 * 1024;
        const string Manifest = "SHA256SUMS.txt";
        const string Core = "VKiPT_Utilities/VKiPT.Utilities.Core.dll";
        const string Loader = "VKiPT_Utilities/VKiPT.Utilities.dll";
        static readonly string[] Required = { Core, Loader,
            "VKiPT_Utilities.addin", "VKiPT_Utilities_B.addin", "INSTALL.bat", "UNINSTALL.bat", "ROLLBACK.bat", "revit_version.txt" };
        static readonly string[] Optional = { "VKiPT_Utilities/VKiPT.Utilities.Core.pdb" };
        static readonly HashSet<string> Known = new HashSet<string>(Required.Concat(Optional), StringComparer.OrdinalIgnoreCase);

        public static bool IsAsset(string name, string tag, Version version)
        {
            if (version == null || !Regex.IsMatch(tag ?? "", @"^[vV]?\d+\.\d+(?:\.\d+){0,2}(?:-alpha)?$")) return false;
            var m = Regex.Match(name ?? "", @"^VKiPT_Utilities_v(\d+\.\d+(?:\.\d+){0,2})_Revit(2024|2025|2026|2027)\.zip$", RegexOptions.IgnoreCase);
            return m.Success && m.Groups[2].Value == RevitYear && UpdateService.Parse(m.Groups[1].Value) == version;
        }

        static string Hash(string file)
        {
            using (var stream = File.OpenRead(file))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static void VerifyDownload(string file, long size, string digest)
        {
            var info = new FileInfo(file);
            if (!info.Exists || size <= 0 || size > MaxArchive || info.Length != size)
                throw new InvalidDataException("Размер загруженного архива не совпадает с GitHub или превышает допустимый предел.");
            if (!Regex.IsMatch(digest ?? "", @"^sha256:[0-9a-fA-F]{64}$") ||
                !string.Equals(digest.Substring(7), Hash(file), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("GitHub не предоставил корректную контрольную сумму SHA-256 или архив повреждён.");
        }

        static string SafePath(string root, string relative)
        {
            if (string.IsNullOrEmpty(relative) || relative.IndexOf(':') >= 0 || Path.IsPathRooted(relative))
                throw new InvalidDataException("Недопустимый путь в пакете.");
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string dst = Path.GetFullPath(Path.Combine(prefix, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!dst.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Путь выходит за пределы пакета.");
            return dst;
        }

        public static void Extract(string zip, string root)
        {
            using (var input = File.OpenRead(zip)) Extract(input, root);
        }

        // Consume the exact verified snapshot bytes without reopening a mutable ZIP path.
        internal static void Extract(Stream input, string root)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            using (var z = new ZipArchive(input, ZipArchiveMode.Read, true))
            {
                var worker = WFAS.HotUpdate.MetadataWorkerPackage.VerifyArchive(z,"WFAS_Tools",RevitYear,WFAS.HotUpdate.MetadataWorkerPackage.Approved("WFAS_Tools",RevitYear));
                if (z.Entries.Count > 40+worker.Length+1) throw new InvalidDataException("Слишком много файлов в пакете.");
                foreach (var e in z.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    if (name == "VKiPT_Utilities/" && e.Name.Length == 0) continue;
                    if (WFAS.HotUpdate.MetadataWorkerPackage.IsDirectoryEntry(name,"WFAS_Tools") && e.Name.Length == 0) continue;
                    if (!Known.Contains(name) && !worker.Contains(name,StringComparer.Ordinal) && !string.Equals(name, Manifest, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Неожиданный файл в пакете: " + name);
                    if (!seen.Add(name)) throw new InvalidDataException("Повторяющийся файл в архиве: " + name);
                    total = checked(total + e.Length);
                    if (total > MaxExpanded) throw new InvalidDataException("Распакованный пакет слишком большой.");
                    string dst = SafePath(root, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    // Не доверяем размеру в центральном каталоге ZIP: ограничиваем реальное число байтов.
                    using (var src = e.Open())
                    using (var output = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[81920]; long written = 0; int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            written += n;
                            if (written > e.Length) throw new InvalidDataException("Размер записи ZIP не совпадает с заголовком.");
                            output.Write(buf, 0, n);
                        }
                        if (written != e.Length) throw new InvalidDataException("Запись ZIP неполная.");
                    }
                }
            }
        }

        static string[] VerifiedFiles(string root, Version version)
        {
            if (version == null) throw new InvalidDataException("Не определена версия пакета.");
            if (!File.Exists(SafePath(root, "revit_version.txt")) || File.ReadAllText(SafePath(root, "revit_version.txt")).Trim() != RevitYear)
                throw new InvalidDataException("Пакет предназначен для другой версии Revit.");
            var manifest = new FileInfo(SafePath(root, Manifest));
            if (!manifest.Exists || manifest.Length > 16384) throw new InvalidDataException("Нет контрольных сумм пакета.");
            var worker = WFAS.HotUpdate.MetadataWorkerPackage.VerifyDirectory(root,"WFAS_Tools",RevitYear,WFAS.HotUpdate.MetadataWorkerPackage.Approved("WFAS_Tools",RevitYear));
            var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(manifest.FullName, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Trim().Split('|');
                if (parts.Length != 2 || !Regex.IsMatch(parts[0], @"^[0-9a-fA-F]{64}$")) throw new InvalidDataException("Неверный формат SHA256SUMS.txt.");
                string name = parts[1].Replace('\\', '/');
                if ((!Known.Contains(name) && !worker.Contains(name,StringComparer.Ordinal)) || entries.ContainsKey(name)) throw new InvalidDataException("Недопустимая запись контрольных сумм: " + name);
                entries.Add(name, parts[0]);
            }
            if (Required.Concat(worker).Any(f => !entries.ContainsKey(f))) throw new InvalidDataException("Пакет неполный.");
            long total = 0;
            foreach (var e in entries)
            {
                string file = SafePath(root, e.Key);
                var fi = new FileInfo(file);
                if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Нет обычного файла: " + e.Key);
                total = checked(total + fi.Length);
                if (total > MaxExpanded) throw new InvalidDataException("Пакет слишком большой.");
                if (!string.Equals(Hash(file), e.Value, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Повреждён файл: " + e.Key);
            }
            if (File.ReadAllText(SafePath(root, "revit_version.txt")).Trim() != RevitYear)
                throw new InvalidDataException("Пакет предназначен для другой версии Revit.");
            foreach (string dll in new[] { Core, Loader })
            {
                var fvi = FileVersionInfo.GetVersionInfo(SafePath(root, dll));
                var dllVersion = UpdateService.Parse(fvi.ProductVersion) ?? UpdateService.Parse(fvi.FileVersion);
                var identity = AssemblyName.GetAssemblyName(SafePath(root, dll));
                if (!WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(identity.Version, version, dll == Loader, true) ||
                    dllVersion != identity.Version || identity.Name != Path.GetFileNameWithoutExtension(dll) ||
                    !string.Equals(fvi.ProductName, "VKiPT Utilities Revit " + RevitYear, StringComparison.Ordinal))
                    throw new InvalidDataException("DLL не соответствует версии выпуска или Revit: " + dll);
            }
            // The public package format never contains legacy configurations.
            foreach (string retired in new[] { "VKiPT_Utilities/github.ini", "VKiPT_Utilities/permissions.json" })
            {
                string path = SafePath(root, retired);
                if (File.Exists(path) || Directory.Exists(path))
                    throw new InvalidDataException("Устаревший формат пакета. Требуется пакет без конфигураций.");
            }
            return entries.Keys.Concat(new[] { Manifest }).ToArray();
        }

        // Stricter public-route inspection. Legacy local queue and rollback retain their own gates.
        internal static void VerifyPublicLayout(string root, Version version)
        {
            var normalized = new Version(version.Major, version.Minor, version.Build, 0);
            var expected = new HashSet<string>(VerifiedFiles(root, normalized), StringComparer.OrdinalIgnoreCase);
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetFullPath(path).Substring(prefix.Length).Replace('\\', '/');
                if (!expected.Remove(relative)) throw new InvalidDataException("Файл отсутствует в контрольных суммах пакета.");
            }
            if (expected.Count != 0) throw new InvalidDataException("Неполный пакет.");
            foreach (string dll in new[] { Core, Loader })
            {
                // Read assembly identity as metadata only; never load candidate assemblies here.
                var identity = AssemblyName.GetAssemblyName(SafePath(root, dll));
                if (identity.Name != Path.GetFileNameWithoutExtension(dll) || !WFAS.HotUpdate.ToolsLoaderVersionPolicy.Matches(identity.Version, normalized, dll == Loader, true))
                    throw new InvalidDataException("Неверное имя или версия сборки.");
            }
            VerifyAddin(root, "VKiPT_Utilities.addin", Loader);
            VerifyAddin(root, "VKiPT_Utilities_B.addin", "VKiPT_Utilities/VKiPT.UtilitiesLoader_B.dll");
        }

        static void VerifyAddin(string root, string name, string assembly)
        {
            string path = SafePath(root, name);
            if (new FileInfo(path).Length > 16384) throw new InvalidDataException("Слишком большой манифест Revit.");
            var xml = new System.Xml.XmlDocument { XmlResolver = null };
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16384 };
            using (var reader = System.Xml.XmlReader.Create(path, settings)) xml.Load(reader);
            var entries = xml.SelectNodes("/RevitAddIns/AddIn");
            if (xml.DocumentElement == null || xml.DocumentElement.Name != "RevitAddIns" ||
                entries.Count != 1 || entries[0].Attributes["Type"]?.Value != "Application")
                throw new InvalidDataException("Неверный манифест Revit.");
            var entry = entries[0];
            string Value(string key)
            {
                var nodes = entry.SelectNodes(key);
                if (nodes.Count != 1) throw new InvalidDataException("Неоднозначный манифест Revit.");
                return nodes[0].InnerText;
            }
            if (Value("Assembly").Replace('\\', '/') != assembly ||
                !string.Equals(Value("AddInId"), "25502DEA-9555-46FE-A0D2-D3C5572E01CB", StringComparison.OrdinalIgnoreCase) ||
                Value("FullClassName") != "VKiPT.Utilities.Loader.App")
                throw new InvalidDataException("Манифест относится к другому загрузчику.");
        }

        public static bool ValidLayout(string root, Version version)
        {
            try { VerifiedFiles(root, version); return true; }
            catch { return false; }
        }

        public static string Stage(string root, Version version)
        {
            var files = VerifiedFiles(root, version);
            string staged = Path.Combine(PluginPaths.AppData, "updates", "Revit" + RevitYear, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staged);
            try
            {
                foreach (string f in files)
                {
                    string dst = SafePath(staged, f);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(SafePath(root, f), dst, false);
                }
                VerifiedFiles(staged, version);
                UpdateAudit.Write("Проверен пакет v" + UpdateService.Show(version) + ", Revit " + RevitYear);
                return staged;
            }
            catch { try { Directory.Delete(staged, true); } catch { } throw; }
        }

        // Stage() has already verified both DLLs, manifest, year, and all package files.
        public static string TryHotInstall(string staged, Version version,bool queued=false,string requestId=null,string channel=null,string packageHash=null)
        {
            VerifiedFiles(staged, version);
            bool simple=queued&&!string.IsNullOrEmpty(requestId);
            if(!simple){
                try { WFAS.HotUpdate.MetadataWorkerPackage.RequireSameWorker(staged,VersionSnapshots.Dest(RevitYear),"WFAS_Tools",RevitYear); }
                catch (InvalidDataException) { return null; }
            }
            string expected = File.ReadAllLines(Path.Combine(staged, Manifest), Encoding.UTF8)
                .Select(x => x.Trim().Split('|')).First(x => x.Length == 2 &&
                    string.Equals(x[1].Replace('\\', '/'), Core, StringComparison.OrdinalIgnoreCase))[0];
            var loader = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "VKiPT.Utilities" && !a.IsDynamic);
            var method = loader?.GetType("VKiPT.Utilities.Loader.CoreLoader")?.GetMethod(simple?"InstallQueuedSimpleCompatible":(queued?"InstallQueuedCompatible":"InstallCompatible"), BindingFlags.Public | BindingFlags.Static);
            if (method == null) return null;
            try
            {
                object[] args=simple?new object[]{staged,expected,RevitYear,requestId,channel,packageHash,version.ToString(3)}:new object[]{staged,expected,RevitYear};
                string result = method.Invoke(null,args) as string;
                if (result != null) { try { Directory.Delete(staged, true); } catch { } }
                return result;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
        }

        // Called only by the stable loader in a guarded Idling context. The publisher
        // supplies a local ZIP and its SHA-256; verify a private copy before extraction.
        public static string[] ProcessQueuedPackage(string package,string expectedHash,string versionText)
            => ProcessQueuedPackage(package,expectedHash,versionText,null,null);

        public static string[] ProcessQueuedPackage(string package,string expectedHash,string versionText,string requestId,string channel)
        {
            Version version=UpdateService.Parse(versionText);
            if(version==null||version<UpdateService.Current)
                throw new InvalidDataException("Автоматическое понижение версии запрещено.");
            string work=Path.Combine(PluginPaths.AppData,"updates","Revit"+RevitYear,"queue_"+Guid.NewGuid().ToString("N"));
            string staged=null;
            Directory.CreateDirectory(work);
            try
            {
                string zip=Path.Combine(work,"package.zip");
                long size;
                using(var input=new FileStream(package,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    size=input.Length;
                    if(size<=0||size>MaxArchive)throw new InvalidDataException("Недопустимый размер пакета.");
                    input.CopyTo(output);output.Flush(true);
                }
                VerifyDownload(zip,size,"sha256:"+expectedHash);
                string extracted=Path.Combine(work,"extracted");
                Directory.CreateDirectory(extracted);
                Extract(zip,extracted);
                staged=Stage(extracted,version);
                string result=TryHotInstall(staged,version,true,requestId,channel,expectedHash);
                return result==null
                    ?new[]{"restart_required","Пакет несовместим с текущим загрузчиком/настройками или исчерпан лимит загрузок. Требуется полная установка при закрытом Revit."}
                    :new[]{"activated",result};
            }
            finally
            {
                try{if(staged!=null&&Directory.Exists(staged))Directory.Delete(staged,true);}catch{}
                try{if(Directory.Exists(work))Directory.Delete(work,true);}catch{}
            }
        }

        public static void LaunchInstaller(string staged)
        {
            if(AppDomain.CurrentDomain.GetData("VKiPT.Update2.Versioned") is bool versioned&&versioned)
                throw new InvalidOperationException("Legacy installer disabled in Update 2.0.");
            if (WFAS.HotUpdate.MetadataWorkerPackage.VerifyDirectory(staged,"WFAS_Tools",RevitYear,WFAS.HotUpdate.MetadataWorkerPackage.Approved("WFAS_Tools",RevitYear)).Length!=0)
                throw new InvalidOperationException("Пакет MetadataWorker устанавливается только через Developer Center при закрытом Revit.");
            // Запускаем BAT только из проверенного локального пакета, а не с сетевого диска.
            Process.Start(new ProcessStartInfo(Path.Combine(staged, "INSTALL.bat")) { WorkingDirectory = staged, UseShellExecute = true });
            UpdateAudit.Write("Запущен установщик; ожидается закрытие Revit.");
        }
    }

    internal static class UpdateAudit
    {
        static readonly object Sync = new object();
        public static void Write(string text)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(PluginPaths.AppData);
                    string file = Path.Combine(PluginPaths.AppData, "update-utf8.log");
                    if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Delete(file);
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | Revit " + PackageSafety.RevitYear + " | " + text + Environment.NewLine, new UTF8Encoding(true));
                }
            }
            catch { }
        }
    }
}
