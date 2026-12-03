using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>
    /// «Выровнять выделенные»: выделенные трубы/стояки выравниваются по связи сразу, по настройкам, сохранённым в окне
    /// «Выровнять по связи» (связь, зона поиска, допуски, проверка системы, что выравнивать, весь прямой участок). Окно не открывается;
    /// сообщение — только если выравнивать нечего или что-то не так.
    /// </summary>
    public static class PipeAlignQuick
    {
        const string ActionKey = "VKiPT.PipeAlignQuick";
        static TasksBridge _bridge;
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "pipe_align.ini");

        /// <summary>Подготовить вызов из кнопки во вкладке «Изменить» (она в загрузчике) — через внешнее событие Revit.</summary>
        public static void Startup(UIApplication app)
        {
            try
            {
                _bridge = TasksBridge.Create();
                var owner = new WindowWrapper(app.MainWindowHandle);
                AppDomain.CurrentDomain.SetData(ActionKey, (Action)(() =>
                {
                    try
                    {
                        if (!_bridge.TryRun(Execute, out var reason))
                            System.Windows.Forms.MessageBox.Show(owner, reason, "Выровнять по связи",
                                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                    }
                    catch (Exception ex) { CrashLog.Write(ex, "выравнивание: внешний запрос"); }
                }));
            }
            catch (Exception ex) { CrashLog.Write(ex, "выравнивание: запуск"); }
        }

        public static void Execute(UIApplication app)
        {
            try
            {
                var msg = Run(app.ActiveUIDocument, out bool problem);
                if (problem && msg.Count > 0) TaskDialog.Show("Выровнять по связи", string.Join("\n", msg));
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "выравнивание выделенных");
                TaskDialog.Show("Выровнять по связи — ошибка", ex.Message);
            }
        }

        public static List<string> Run(UIDocument uidoc, out bool problem)
        {
            problem = true;
            var log = new List<string>();
            var doc = uidoc?.Document;
            if (doc == null) { log.Add("Нет открытой модели."); return log; }
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).ToList();
            if (!sel.Any(e => e is Pipe)) { log.Add("Выделите трубы или стояки основной модели и нажмите снова."); return log; }

            // настройки окна «Выровнять по связи»
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        var p = l.Split(new[] { '\t' }, 2);
                        if (p.Length == 2) d[p[0]] = p[1];
                    }
            }
            catch { }
            double N(string k, double def) => d.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : def;
            bool B(string k, bool def) => d.TryGetValue(k, out var v) ? v == "1" : def;
            var o = new AlignOptions
            {
                ZoneDiameterMm = N("Zone", 100), MaxGapMm = N("Gap", 1500), TolMm = N("Tol", 1),
                FreeEndsOnly = B("Free", true), CheckSystem = B("CheckSys", true),
                SystemParam = d.TryGetValue("Sys", out var sp) && sp.Trim().Length > 0 ? sp.Trim() : InsulationData.ParamAbbrev
            };
            bool plan = B("Plan", true), height = B("Height", true), gap = B("CloseGap", true), run = B("WholeRun", true);

            // связь: сохранённая в окне; если не задана и связь одна — она
            var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().Where(l => l.GetLinkDocument() != null).ToList();
            RevitLinkInstance link = null;
            if (d.TryGetValue("Link", out var ln)) link = links.FirstOrDefault(l => l.Name == ln);
            if (link == null && links.Count == 1) link = links[0];
            if (link == null)
            {
                log.Add(links.Count == 0 ? "Нет загруженных связанных моделей."
                    : "Не задана связь для выравнивания: откройте «Выровнять по связи…», выберите связь и закройте окно — настройки сохранятся.");
                return log;
            }

            var alog = new List<string>();
            var pairs = PipeAlignService.Analyze(uidoc, link, true, o, alog);
            var todo = pairs.Where(p => !p.Aligned(o.TolMm) && (p.SysOk || !o.CheckSystem)).ToList();
            if (todo.Count == 0)
            {
                int bad = pairs.Count(p => !p.Aligned(o.TolMm) && !p.SysOk);
                log.Add(pairs.Count == 0 ? $"Для выделенных труб в связи «{link.Name}» не найдено пар (зона {o.ZoneDiameterMm:0} мм, зазор до {o.MaxGapMm:0} мм)."
                      : bad > 0 ? $"Пары найдены, но у {bad} другая система в связи — выравнивание пропущено (проверка системы включена)."
                      : "Выделенные трубы уже выровнены по связи.");
                return log;
            }
            if (!plan && !height && !gap) { log.Add("В окне «Выровнять по связи» не отмечено, что выравнивать."); return log; }

            log.AddRange(PipeAlignService.Align(doc, todo, plan, height, gap, run, o));
            problem = log.Any(l => l.IndexOf("ошиб", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("не удалось", StringComparison.OrdinalIgnoreCase) >= 0);
            return log;
        }
    }

    /// <summary>Кнопка «Выровнять выделенные» на ленте (блок «Сети»).</summary>
    [Transaction(TransactionMode.Manual)]
    public class PipeAlignQuickCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            PipeAlignQuick.Startup(data.Application);          // после обновления ядра — новый обработчик и для кнопки во вкладке «Изменить»
            PipeAlignQuick.Execute(data.Application);
            return Result.Succeeded;
        }
    }
}
