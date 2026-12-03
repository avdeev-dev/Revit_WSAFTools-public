using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB;
using WFAS.HotUpdate;

namespace VKiPT.Utilities
{
    public sealed class ReleaseInfo
    {
        public string Tag = "", Name = "", Notes = "", AssetUrl = "", AssetName = "", Digest = "";
        public Version Version;
        public DateTime Published;
        public long AssetSize;
        public bool Immutable;
        public string VersionText => UpdateService.Show(Version);
    }

    public static class GitHubUpdate
    {
        const string Title = "Обновление";
        public static ReleaseInfo Latest(out string error) => LatestFor(GitHubOptions.Load(), out error);
        public static ReleaseInfo LatestFor(GitHubOptions o, out string error)
        {
            error = null;
            try
            {
                if (o == null) throw new ArgumentNullException(nameof(o));
                var release = PublicReleaseCatalog.Check(PublicProduct.Tools,PackageSafety.RevitYear,
                    o.Branch == "Alpha" ? ReleaseChannel.Alpha : ReleaseChannel.Stable);
                if (release == null) { error = "Нет опубликованного пакета в канале " + o.Branch + "."; return null; }
                return new ReleaseInfo { Tag=release.Tag, Version=release.Version, Name=release.Name,
                    AssetName=release.AssetName, AssetUrl=release.AssetUrl, AssetSize=release.AssetSize,
                    Digest=release.Digest, Immutable=release.Immutable };
            }
            catch (Exception ex) { error = ex.GetType().Name + ": не удалось проверить GitHub."; return null; }
        }
        public static bool TryStartupCheck(UIApplication app, UpdateOptions o) => false;
        public static bool TryCheck(UIApplication app, UpdateOptions o)
        {
            string error;
            var options = GitHubOptions.Load();
            var release = LatestFor(options, out error);
            if (release == null) { TaskDialog.Show(Title,error); return true; }
            if (!ReleaseChannelPolicy.IsNewer(release.Version, UpdateService.Current))
            {
                TaskDialog.Show(Title,"Установлена актуальная или более новая версия. Канал: " + options.Branch);
                return true;
            }
            // This candidate only discovers releases. Do not turn publisher metadata into execution trust.
            var dialog = new TaskDialog(Title) { MainInstruction="Доступна версия " + release.Tag,
                MainContent="Канал: " + options.Branch + "\nRevit: " + PackageSafety.RevitYear +
                "\nАвтоматическая установка пока отключена до проверки подлинности издателя и приёмки.",
                CommonButtons=TaskDialogCommonButtons.Close };
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1,"Открыть официальный выпуск");
            if (dialog.Show() == TaskDialogResult.CommandLink1)
                Process.Start(new ProcessStartInfo("https://github.com/avdeev-dev/Revit_WSAFTools-public/releases/tag/" + Uri.EscapeDataString(release.Tag)) { UseShellExecute=true });
            return true;
        }
        public static string Install(ReleaseInfo r)
        {
            // Kept for ABI compatibility, not an authorization to execute remote packages.
            throw new NotSupportedException("Установка из GitHub требует проверенной подписи и приёмки.");
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class GitHubSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            TaskDialog.Show("Обновление","Используется официальный публичный GitHub. Канал задаётся Developer Center.");
            return Result.Cancelled;
        }
    }
}
