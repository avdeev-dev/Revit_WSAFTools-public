using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Защита интерфейса Revit: исключения WPF UI записываются с контекстом закрепляемых панелей.
    /// Восстановление нативного HWND этим обработчиком не выполняется.
    /// </summary>
    public static class CrashLog
    {
        const string Key = "VKiPT.CrashLogInstalled";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "errors.log");

        public static void Install()
        {
            if (AppDomain.CurrentDomain.GetData(Key) != null) return;
            AppDomain.CurrentDomain.SetData(Key, true);
            try
            {
                Dispatcher.CurrentDispatcher.UnhandledException += (s, e) =>
                {
                    string txt = e.Exception?.ToString() ?? "";
                    bool ours = txt.Contains("VKiPT.Utilities");
                    bool reparent = e.Exception is InvalidOperationException &&
                                    (txt.Contains("ChangeLogicalParent") || txt.Contains("ItemContainerGenerator") || txt.Contains("AddVisualChild") ||
                                     txt.Contains("HwndHost.BuildWindow"));

                    var dispatcher = s as Dispatcher;
                    var details = new StringBuilder();
                    details.Append("DispatcherThread=").Append(dispatcher?.Thread.ManagedThreadId ?? -1)
                           .Append(" CurrentThread=").Append(Thread.CurrentThread.ManagedThreadId)
                           .Append(" Apartment=").Append(Thread.CurrentThread.GetApartmentState())
                           .Append(" ExceptionSource=").Append(e.Exception?.Source ?? "<null>")
                           .Append(" HResult=0x").Append(e.Exception == null ? "<null>" : e.Exception.HResult.ToString("X8"))
                           .Append(" TargetSite=").Append(e.Exception?.TargetSite?.ToString() ?? "<null>")
                           .Append(" Inner=").Append(e.Exception?.InnerException?.GetType().FullName ?? "<null>");
                    if (reparent)
                    {
                        details.AppendLine();
                        details.Append(BuildPaneDiagnostics());
                    }

                    Write(e.Exception,
                        ours ? "интерфейс плагина (исключение погашено)" :
                        reparent ? "перенос панели WPF (исключение погашено)" :
                        "интерфейс (не плагин, только запись)",
                        details.ToString());

                    if (ours || reparent) e.Handled = true;
                };

                System.Windows.Forms.Application.ThreadException += (s, e) => Write(e.Exception, "окно (исключение погашено)");
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                    Write(e.ExceptionObject as Exception, "необработанное исключение процесса");
            }
            catch { }
        }

        static string BuildPaneDiagnostics()
        {
            var sb = new StringBuilder();
            foreach (var key in new[] { "VKiPT.TasksPaneHost", "VKiPT.VisPaneHost" })
            {
                sb.Append("---- ").Append(key).AppendLine(" ----");
                try
                {
                    var snapshot = AppDomain.CurrentDomain.GetData(key + ".Diagnostics") as Func<string>;
                    sb.AppendLine(snapshot == null ? "Diagnostics callback unavailable." : snapshot());
                }
                catch (Exception ex)
                {
                    sb.Append("Diagnostics callback failed: ").Append(ex.GetType().FullName).Append(": ").AppendLine(ex.Message);
                }
            }
            return sb.ToString();
        }

        public static void Write(Exception ex, string where) => Write(ex, where, null);

        public static void Write(Exception ex, string where, string details)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 2_000_000) File.Delete(FilePath);
                string extra = string.IsNullOrWhiteSpace(details) ? "" : details + "\r\n";
                File.AppendAllText(FilePath,
                    $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} | {VersionInfo.Full} | {where}\r\n{ex}\r\n{extra}\r\n", Encoding.UTF8);
            }
            catch { }
        }

        public static void Safe(Action a, string where)
        {
            try { a(); } catch (Exception ex) { Write(ex, where); }
        }
    }
}
