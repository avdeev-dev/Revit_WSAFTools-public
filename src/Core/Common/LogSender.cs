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
                "Core: " + UpdateService.Show(UpdateService.Current) + Environment.NewLine +
                "Revit: " + PackageSafety.RevitYear + Environment.NewLine +
                "Channel: " + GitHubOptions.Load().Branch + Environment.NewLine;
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
                TaskDialog.Show("Диагностика", "Локальный отчёт сохранён. Ничего не отправлено.\n" + path);
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; return Result.Failed; }
        }
    }
}
