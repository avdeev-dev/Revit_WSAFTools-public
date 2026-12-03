using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VKiPT.Utilities
{
    // Public distribution: fixed repository and per-year local developer preference.
    // Legacy github.ini credentials and endpoints are deliberately never read.
    public sealed class GitHubOptions
    {
        public const string DefaultLogFolder = "";
        public readonly string Owner = "avdeev-dev";
        public readonly string Repo = "Revit_WSAFTools-public";
        public readonly string Token = "";
        public readonly string LogToken = "";
        public readonly string LogRepo = "";
        public readonly string LogFolder = "";
        public readonly bool AutoSendLogs = false;
        public readonly bool UpdatesFromGitHub = true;
        public readonly string Branch;
        public bool Configured => true;

        private GitHubOptions(string branch) { Branch = branch; }

        public static string UserFile => Path.Combine(PluginPaths.AppData, "github.ini");
        public static string PackageFile => Path.Combine(PluginPaths.InstalledDir(), "github.ini");

        public GitHubOptions() : this("Stable") { }

        public static GitHubOptions Load()
        {
            var channel = WFAS.HotUpdate.PublicReleaseCatalog.LocalChannel(WFAS.HotUpdate.PublicProduct.Tools,PackageSafety.RevitYear);
            return new GitHubOptions(channel == WFAS.HotUpdate.ReleaseChannel.Alpha ? "Alpha" : "Stable");
        }

        public void Save() { /* No credentials or mutable endpoints to persist. */ }
        public string RawUrl(string path) => "https://raw.githubusercontent.com/avdeev-dev/Revit_WSAFTools-public/" + Branch + "/" + (path ?? "").TrimStart('/');
        public string ApiUrl(string tail) => "https://api.github.com/repos/avdeev-dev/Revit_WSAFTools-public/" + (tail ?? "").TrimStart('/');
        public string PublicUrl => "https://github.com/avdeev-dev/Revit_WSAFTools-public";
    }

    /// <summary>Где лежит установленный плагин — нужно и обновлению, и логам, и настройкам.</summary>
    public static class PluginPaths
    {
        public static string AppData
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities"); }
        }

        /// <summary>Папка установленного плагина (там, откуда загружен загрузчик).</summary>
        public static string InstalledDir()
        {
            try
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a.IsDynamic || a.GetName().Name != "VKiPT.Utilities") continue;
                    string loc = a.Location;
                    if (!string.IsNullOrEmpty(loc) && File.Exists(loc)) return Path.GetDirectoryName(loc);
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Autodesk", "Revit", "Addins", PackageSafety.RevitYear, "VKiPT_Utilities");
        }
    }

    /// <summary>Синхронный интерфейс существующих команд; транспорт не обращается к Revit API.</summary>
    internal static class Http
    {
        static readonly GitHubTransport Transport = GitHubTransport.Create();

        public static string Get(string url, string token, int timeoutMs = 8000)
        { return Transport.Get(url, token, timeoutMs); }

        public static void Download(string url, string token, string file, int timeoutMs = 60000)
        { Transport.Download(url, token, file, timeoutMs); }

        public static string Send(string url, string method, string json, string token, int timeoutMs = 15000)
        { return Transport.Send(url, method, json, token, timeoutMs); }
    }
}
