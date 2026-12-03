using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Autodesk.Revit.Attributes;
// Autodesk.Revit.UI и Autodesk.Revit.DB целиком не подключаем: там свои TextBox, CheckBox, Color и др. — типы Revit пишем полностью
using RvtTaskDialog = Autodesk.Revit.UI.TaskDialog;
using RvtResult = Autodesk.Revit.UI.Result;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Legacy ABI placeholder. No configuration is loaded or saved.
    /// </summary>
    public sealed class UpdateOptions
    {
        public const string DefaultFolder = "";
        public string Folder = "";
        public bool CheckOnStartup = false;
        public string SkippedVersion = "";
        public static UpdateOptions Load() => new UpdateOptions();
        public void Save() { }
    }

    public sealed class UpdatePackage
    {
        public string Root;          // папка пакета (в ней INSTALL.bat, если пакет полный)
        public string CoreFile;      // VKiPT.Utilities.Core.dll
        public string LoaderFile;    // VKiPT.Utilities.dll (может не быть)
        public string InstallBat;    // INSTALL.bat (может не быть)
        public Version Version;
        public string VersionText;
        public DateTime Time;
    }

    /// <summary>
    /// Version helpers and manual public-release discovery. Legacy Find only inspects an explicitly supplied path; it cannot install.
    /// </summary>
    public static class UpdateService
    {
        const string CoreName = "VKiPT.Utilities.Core.dll";
        const string LoaderName = "VKiPT.Utilities.dll";
        const string Title = "Обновления";

        // ------------------------------------------------------------ версия

        /// <summary>«3.70» / «3.69.1» / «3.70.0.0+abc» → Version (не меньше двух чисел).</summary>
        internal static Version Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var sb = new StringBuilder();
            foreach (char c in s.Trim().TrimStart('v', 'V')) { if (char.IsDigit(c) || c == '.') sb.Append(c); else break; }
            var parts = sb.ToString().Trim('.').Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries).Take(4).ToList();
            if (parts.Count == 0) return null;
            while (parts.Count < 2) parts.Add("0");
            return Version.TryParse(string.Join(".", parts), out var v) ? Norm(v) : null;
        }

        /// <summary>3.70 и 3.70.0.0 — одна и та же версия: недостающие части считаем нулями.</summary>
        static Version Norm(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

        public static Version Current => Parse(AppDomain.CurrentDomain.GetData("VKiPT.ActiveCoreVersion") as string) ?? Parse(VersionInfo.Version) ?? new Version(0, 0, 0, 0);

        internal static string Show(Version v)
        {
            if (v == null) return "?";
            return v.Revision > 0 ? v.ToString(4) : v.Build > 0 ? v.ToString(3) : v.ToString(2);
        }

        // ------------------------------------------------------------ поиск пакета

        /// <summary>Есть ли папка. Сетевой диск может быть недоступен и «висеть» — ждём не дольше timeoutMs.</summary>
        internal static bool FolderExists(string folder, int timeoutMs = 5000)
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            try
            {
                var t = Task.Run(() => Directory.Exists(folder));
                return t.Wait(timeoutMs) && t.Result;
            }
            catch { return false; }
        }

        /// <summary>Самый новый пакет в папке: в ней самой, в её подпапке VKiPT_Utilities и в подпапках первого уровня (Revit2024_v3.70\…).</summary>
        public static UpdatePackage Find(string folder, out string error)
        {
            error = null;
            folder = (folder ?? "").Trim().Trim('"').TrimEnd('\\', '/');
            if (folder.Length == 0) { error = "Папка обновлений не задана."; return null; }
            if (!FolderExists(folder)) { error = "Папка недоступна или не существует:\n" + folder; return null; }

            var dirs = new List<string> { folder };
            try { dirs.AddRange(Directory.GetDirectories(folder)); } catch { }
            try { string dist = Path.Combine(folder, "dist"); if (Directory.Exists(dist)) dirs.AddRange(Directory.GetDirectories(dist)); } catch { }

            var found = new List<UpdatePackage>();
            foreach (var d in dirs)
            {
                foreach (var dllDir in new[] { d, Path.Combine(d, "VKiPT_Utilities") })
                {
                    try
                    {
                        string core = Path.Combine(dllDir, CoreName);
                        if (!File.Exists(core)) continue;
                        var fvi = FileVersionInfo.GetVersionInfo(core);
                        var v = Parse(fvi.ProductVersion) ?? Parse(fvi.FileVersion);
                        if (v == null) continue;
                        string root = string.Equals(Path.GetFileName(dllDir), "VKiPT_Utilities", StringComparison.OrdinalIgnoreCase)
                            ? Path.GetDirectoryName(dllDir) : dllDir;
                        if (!PackageSafety.ValidLayout(root, v)) continue;
                        string loader = Path.Combine(dllDir, LoaderName);
                        string bat = Path.Combine(root, "INSTALL.bat");
                        found.Add(new UpdatePackage
                        {
                            Root = root, CoreFile = core,
                            LoaderFile = File.Exists(loader) ? loader : null,
                            InstallBat = File.Exists(bat) ? bat : null,
                            Version = v, VersionText = Show(v),
                            Time = File.GetLastWriteTime(core)
                        });
                    }
                    catch { }
                }
            }
            if (found.Count == 0) { error = "В папке нет полного проверенного пакета для Revit " + PackageSafety.RevitYear + ". Нужна сборка 3.74.0 или новее с SHA256SUMS.txt."; return null; }
            return found.OrderByDescending(p => p.Version).ThenByDescending(p => p.Time).First();
        }

        // ------------------------------------------------------------ проверка и установка

        /// <summary>Legacy entry point retained for older loader reflection; intentionally does nothing.</summary>
        public static void StartupCheck(Autodesk.Revit.UI.UIApplication app)
        {
            // No background requests. Employees explicitly choose Update.
        }

        public static void Check(Autodesk.Revit.UI.UIApplication app)
        {
            GitHubUpdate.TryCheck(app, UpdateOptions.Load());
        }

        /// <summary>Описание найденного в папке — для окна настроек.</summary>
        internal static string Describe(string folder, out bool ok)
        {
            var p = Find(folder, out string err);
            ok = p != null;
            if (p == null) return err;
            string cmp = p.Version > Current ? "новее установленной — можно обновить"
                       : p.Version == Current ? "совпадает с установленной"
                       : "старше установленной";
            return $"Найдена версия v{p.VersionText} от {p.Time:dd.MM.yyyy HH:mm} — {cmp} (v{Show(Current)})." +
                   (p.InstallBat != null ? "\nПроверенный полный пакет; режим установки определяется при обновлении." : "\nПакет неполный.");
        }
    }

    /// <summary>Кнопка «Проверить обновления».</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class UpdateCheckCommand : Autodesk.Revit.UI.IExternalCommand
    {
        public RvtResult Execute(Autodesk.Revit.UI.ExternalCommandData data, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            try { UpdateService.Check(data.Application); return RvtResult.Succeeded; }
            catch (Exception ex) { RvtTaskDialog.Show("Обновления", "Ошибка проверки обновлений:\n" + ex.Message); return RvtResult.Failed; }
        }
    }

    /// <summary>Кнопка «Путь обновлений…».</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class UpdateSettingsCommand : Autodesk.Revit.UI.IExternalCommand
    {
        public RvtResult Execute(Autodesk.Revit.UI.ExternalCommandData data, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            RvtTaskDialog.Show("Обновления", "Используется официальный GitHub. Канал разработчика задаётся отдельно.");
            return RvtResult.Cancelled;
        }
    }
}
