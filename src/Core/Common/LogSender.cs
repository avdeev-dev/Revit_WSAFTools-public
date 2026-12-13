using System;
using System.IO;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    // Deliberately no automatic sending, public issues, user/machine names, model names or raw logs.
    public static class LogSender
    {
        public static string Collect(out int files, out long bytes)
        {
            files = 0; bytes = 0;
            return "WFAS_Tools diagnostics" + Environment.NewLine +
                "Session Core: " + VersionInfo.Version + Environment.NewLine +
                "Latest command Core: " + (AppDomain.CurrentDomain.GetData("VKiPT.ActiveCoreVersion") as string ?? "unknown") + Environment.NewLine +
                "Assembly version: " + typeof(LogSender).Assembly.GetName().Version + Environment.NewLine +
                "Revit: " + PackageSafety.RevitYear + Environment.NewLine +
                "Ribbon mode: " + ((AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.TestMode") is bool test&&test)?"Test":"Work") + Environment.NewLine +
                "Experimental ready: " + ExperimentalMode.Enabled + Environment.NewLine +
                "MultiBuild active: " + MultiBuild.Active + "; bundle: " + MultiBuild.BundleCount + "; built: " + MultiBuild.Built + Environment.NewLine +
                "Session services (multi-ribbon, multibuild) require Revit restart after update." + Environment.NewLine;
        }
        public static string SavePreview(string text)
        {
            string folder = Path.Combine(PluginPaths.AppData, "logs");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "report_" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(path, text, Encoding.UTF8);
            return path;
        }
        public static string Send() => SavePreview(Collect(out _, out _));
        public static void TryAutoSend() { }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class LogSendCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                string path = LogSender.Send();
                var dialog = new TaskDialog("Диагностика")
                {
                    MainInstruction = "Локальный отчёт сохранён",
                    MainContent = "Ничего не отправлено.\n" + path,
                    CommonButtons = TaskDialogCommonButtons.Close
                };
                dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Открыть папку с отчётом");
                if (dialog.Show() == TaskDialogResult.CommandLink1)
                {
                    try
                    {
                        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
                        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = folder, UseShellExecute = true
                        });
                    }
                    catch (Exception ex)
                    {
                        TaskDialog.Show("Диагностика", "Не удалось открыть папку. Отчёт сохранён:\n" + path + "\n" + ex.Message);
                    }
                }
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; return Result.Failed; }
        }
    }
}
