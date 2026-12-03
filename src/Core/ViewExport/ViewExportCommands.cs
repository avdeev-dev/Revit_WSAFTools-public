using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Form = System.Windows.Forms.Form;
using Label = System.Windows.Forms.Label;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;
using TextBox = System.Windows.Forms.TextBox;
using Control = System.Windows.Forms.Control;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace VKiPT.Utilities
{
    [Transaction(TransactionMode.Manual)]
    public class ViewPdfCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "PDF вида";
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try
            {
                var o = ViewExportOptions.Load();
                var views = ViewExportService.TargetViews(uidoc);
                if (views.Count == 0) { TaskDialog.Show(title, "Активный вид нельзя напечатать. Откройте план, разрез, фасад, 3D-вид или чертёжный вид."); return Result.Cancelled; }
                // окно проводника: куда выгружать (можно отключить в настройках экспорта)
                if (!ViewExportFolderPicker.Ask(data.Application, o, title, views)) return Result.Cancelled;
                var path = ViewExportService.ExportPdf(uidoc.Document, views, o);
                if (path == null) { TaskDialog.Show(title, "Revit не выгрузил PDF."); return Result.Failed; }
                if (o.OpenFolder) ViewExportService.OpenFolder(path);
                else TaskDialog.Show(title, $"Выгружено ({views.Count} вид.): {path}");
                return Result.Succeeded;
            }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show(title + " — ошибка", ex.Message); return Result.Failed; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class ViewDwgCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            const string title = "DWG вида";
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc?.Document == null) return Result.Cancelled;
            try
            {
                var o = ViewExportOptions.Load();
                var views = ViewExportService.TargetViews(uidoc);
                if (views.Count == 0) { TaskDialog.Show(title, "Активный вид нельзя выгрузить. Откройте план, разрез, фасад, 3D-вид или чертёжный вид."); return Result.Cancelled; }
                // окно проводника: куда выгружать (можно отключить в настройках экспорта)
                if (!ViewExportFolderPicker.Ask(data.Application, o, title, views)) return Result.Cancelled;
                var problems = new List<string>();
                var files = ViewExportService.ExportDwg(uidoc.Document, views, o, problems);
                if (files.Count > 0 && o.OpenFolder) ViewExportService.OpenFolder(files[0]);
                if (problems.Count > 0 || files.Count == 0 || !o.OpenFolder)
                    TaskDialog.Show(title, $"Выгружено файлов: {files.Count}" + (files.Count > 0 ? $" — {System.IO.Path.GetDirectoryName(files[0])}" : "") +
                                           (problems.Count > 0 ? "\n\n" + string.Join("\n", problems) : ""));
                return files.Count > 0 ? Result.Succeeded : Result.Failed;
            }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show(title + " — ошибка", ex.Message); return Result.Failed; }
        }
    }

    /// <summary>Настройки экспорта вида: папка, имя, PDF, DWG.</summary>
    [Transaction(TransactionMode.ReadOnly)]
    public class ViewExportSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var doc = data.Application.ActiveUIDocument?.Document;
            var o = ViewExportOptions.Load();
            using (var f = new Form
            {
                Text = "Экспорт вида — настройки", Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 640)
            })
            {
                FormHandle.Ensure(f);
                Label L(string t, int x, int y, int w) { var l = new Label { Text = t, Left = x, Top = y + 3, Width = w }; f.Controls.Add(l); return l; }

                L("Папка:", 10, 12, 80);
                var tbFolder = new ComboBox { Left = 94, Top = 12, Width = 270, DropDownStyle = ComboBoxStyle.DropDown, DropDownWidth = 460 };
                foreach (var fav in o.Favorites) tbFolder.Items.Add(fav);
                tbFolder.Text = o.Folder;
                var br = new Button { Text = "Обзор…", Left = 368, Top = 10, Width = 76, Height = 27 };
                var addFav = new Button { Text = "★", Left = 448, Top = 10, Width = 48, Height = 27 };
                var delFav = new Button { Text = "✕", Left = 500, Top = 10, Width = 50, Height = 27 };
                UiTips.New().SetToolTip(addFav, "Добавить папку в избранное (быстрый список «Папка экспорта» на ленте, до 8)");
                UiTips.New().SetToolTip(delFav, "Убрать папку из избранного");
                addFav.Click += (s, e) =>
                {
                    var p = tbFolder.Text.Trim();
                    if (p.Length > 0 && !o.Favorites.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
                    { o.Favorites.Add(p); tbFolder.Items.Add(p); }
                };
                delFav.Click += (s, e) =>
                {
                    var p = tbFolder.Text.Trim();
                    o.Favorites.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
                    for (int k = tbFolder.Items.Count - 1; k >= 0; k--)
                        if (string.Equals(tbFolder.Items[k] as string, p, StringComparison.OrdinalIgnoreCase)) tbFolder.Items.RemoveAt(k);
                    tbFolder.Text = p;
                };
                br.Click += (s, e) =>
                {
                    using (var d = new FolderBrowserDialog { SelectedPath = tbFolder.Text })
                        if (d.ShowDialog(f) == DialogResult.OK) tbFolder.Text = d.SelectedPath;
                };
                L("Имя файла:", 10, 44, 80);
                var tbMask = new TextBox { Left = 94, Top = 44, Width = 456, Text = o.Mask };
                f.Controls.Add(new Label { Text = "{view} — имя вида, {project} — модель, {scale} — масштаб, {date}, {time}", Left = 94, Top = 70, Width = 456, ForeColor = SystemColors.GrayText });
                var cbOpen = new CheckBox { Text = "Открыть папку после выгрузки", Left = 10, Top = 96, Width = 250, Checked = o.OpenFolder };
                var cbAsk = new CheckBox { Text = "Спрашивать папку назначения перед каждой выгрузкой (окно проводника)", Left = 266, Top = 96, Width = 284, Checked = o.AskFolder };
                f.Controls.Add(cbAsk);
                UiTips.New().SetToolTip(cbAsk, "Перед выгрузкой PDF/DWG появляется окно с выбором папки (обзор папок, избранные папки). " +
                                               "В том же окне галку можно снять — тогда всегда используется папка выше.");

                var gp = new GroupBox { Text = "PDF", Left = 8, Top = 126, Width = 544, Height = 288 };
                Label GL(string t, int x, int y, int w) { var l = new Label { Text = t, Left = x, Top = y + 3, Width = w }; gp.Controls.Add(l); return l; }
                GL("Бумага:", 10, 24, 90);
                var cmbPaper = new ComboBox { Left = 104, Top = 24, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var n in ViewExportService.PaperFormats()) cmbPaper.Items.Add(n == "Default" ? "по размеру вида" : n);
                int pi = o.Paper == "Default" || string.IsNullOrEmpty(o.Paper) ? cmbPaper.Items.IndexOf("по размеру вида") : cmbPaper.Items.IndexOf(o.Paper);
                cmbPaper.SelectedIndex = Math.Max(0, pi);
                GL("Ориентация:", 316, 24, 80);
                var cmbOr = new ComboBox { Left = 398, Top = 24, Width = 136, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbOr.Items.AddRange(new object[] { "авто", "книжная", "альбомная" }); cmbOr.SelectedIndex = Math.Max(0, Math.Min(2, o.Orientation));
                GL("Масштаб:", 10, 56, 90);
                var cmbZoom = new ComboBox { Left = 104, Top = 56, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbZoom.Items.AddRange(new object[] { "100 % (масштаб вида)", "вписать в лист" }); cmbZoom.SelectedIndex = o.FitToPage ? 1 : 0;
                GL("Цвет:", 316, 56, 80);
                var cmbColor = new ComboBox { Left = 398, Top = 56, Width = 136, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbColor.Items.AddRange(new object[] { "цветной", "оттенки серого", "чёрно-белый" }); cmbColor.SelectedIndex = Math.Max(0, Math.Min(2, o.Color));
                var cbCrop = new CheckBox { Text = "Скрыть рамку обрезки", Left = 10, Top = 92, Width = 260, Checked = o.HideCrop };
                var cbScope = new CheckBox { Text = "Скрыть области видимости", Left = 280, Top = 92, Width = 254, Checked = o.HideScope };
                var cbRef = new CheckBox { Text = "Скрыть опорные плоскости", Left = 10, Top = 120, Width = 260, Checked = o.HideRefPlanes };
                var cbTags = new CheckBox { Text = "Скрыть метки невыведенных видов", Left = 280, Top = 120, Width = 254, Checked = o.HideUnrefTags };
                var cbThin = new CheckBox { Text = "Только тонкими линиями (на время выгрузки толщины линий = 1, затем откат)", Left = 10, Top = 148, Width = 524, Checked = o.ThinLines };
                // размер файла
                var lblPdfSize = new Label { Text = "Размер файла:", Left = 10, Top = 182, Width = 90 };
                var cmbPdfSize = new ComboBox { Left = 104, Top = 179, Width = 270, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbPdfSize.Items.AddRange(new object[] { "наилучшее качество (600 dpi)", "сбалансированный (300 dpi)", "компактный (144 dpi)" });
                cmbPdfSize.SelectedIndex = Math.Max(0, Math.Min(2, o.PdfSize));
                var lblLastPdf = new Label { Text = string.IsNullOrEmpty(o.LastPdf) ? "" : "последний: " + o.LastPdf, Left = 384, Top = 182, Width = 150, ForeColor = SystemColors.GrayText };
                var cbVector = new CheckBox { Text = "Векторная обработка (кроме тонированных и прозрачных видов) — обычно в разы меньше", Left = 10, Top = 208, Width = 524, Checked = o.PdfVector };
                var cbPdfLinks = new CheckBox { Text = "Не выводить связанные модели (на время выгрузки, затем откат)", Left = 10, Top = 232, Width = 524, Checked = o.PdfNoLinks };
                gp.Controls.Add(new Label
                {
                    Text = "«По размеру вида» — лист по границам вида в его масштабе. Несколько видов, выделенных в диспетчере проекта, — в один PDF.",
                    Left = 10, Top = 256, Width = 524, Height = 28, ForeColor = SystemColors.GrayText
                });
                gp.Controls.AddRange(new Control[] { cmbPaper, cmbOr, cmbZoom, cmbColor, cbCrop, cbScope, cbRef, cbTags, cbThin, lblPdfSize, cmbPdfSize, lblLastPdf, cbVector, cbPdfLinks });

                var gd = new GroupBox { Text = "DWG", Left = 8, Top = 420, Width = 544, Height = 168 };
                gd.Controls.Add(new Label { Text = "Настройка экспорта:", Left = 10, Top = 27, Width = 130 });
                var cmbSetup = new ComboBox { Left = 144, Top = 24, Width = 390, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbSetup.Items.Add("<по умолчанию>");
                try { if (doc != null) foreach (var n in BaseExportOptions.GetPredefinedSetupNames(doc)) cmbSetup.Items.Add(n); } catch { }
                int si = cmbSetup.Items.IndexOf(o.DwgSetup); cmbSetup.SelectedIndex = si > 0 ? si : 0;
                gd.Controls.Add(cmbSetup);
                var cbPcp = new CheckBox { Text = "Удалять файлы .pcp, созданные выгрузкой", Left = 10, Top = 54, Width = 524, Checked = o.DeletePcp };
                gd.Controls.Add(cbPcp);
                gd.Controls.Add(new Label { Text = "Связанные модели:", Left = 10, Top = 85, Width = 130 });
                var cmbDwgLinks = new ComboBox { Left = 144, Top = 82, Width = 240, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbDwgLinks.Items.AddRange(new object[] { "в одном файле", "внешними ссылками (отдельные DWG)", "не выводить" });
                cmbDwgLinks.SelectedIndex = Math.Max(0, Math.Min(2, o.DwgLinks));
                gd.Controls.Add(new Label { Text = string.IsNullOrEmpty(o.LastDwg) ? "" : "последний: " + o.LastDwg, Left = 394, Top = 85, Width = 140, ForeColor = SystemColors.GrayText });
                var cbCompact = new CheckBox { Text = "Компактный DWG: свойства «по слою», сетки вместо ACIS-тел, без фона штриховок", Left = 10, Top = 112, Width = 524, Checked = o.DwgCompact };
                gd.Controls.AddRange(new Control[] { cmbDwgLinks, cbCompact });
                gd.Controls.Add(new Label { Text = "Слои, цвета, шрифты — из настройки проекта; галки выше применяются поверх неё. Каждый вид — отдельный файл.",
                                            Left = 10, Top = 138, Width = 524, Height = 26, ForeColor = SystemColors.GrayText });

                var ok = new Button { Text = "Сохранить", Left = 366, Top = 600, Width = 90, Height = 30, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Отмена", Left = 462, Top = 600, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { tbFolder, br, addFav, delFav, tbMask, cbOpen, gp, gd, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(new WindowWrapper(data.Application.MainWindowHandle)) != DialogResult.OK) return Result.Cancelled;
                o.Folder = tbFolder.Text.Trim(); o.Mask = tbMask.Text.Trim(); o.OpenFolder = cbOpen.Checked;
                o.AskFolder = cbAsk.Checked;
                string paper = cmbPaper.SelectedItem as string ?? "Default";
                o.Paper = paper == "по размеру вида" ? "Default" : paper;
                o.Orientation = cmbOr.SelectedIndex; o.FitToPage = cmbZoom.SelectedIndex == 1; o.Color = cmbColor.SelectedIndex;
                o.HideCrop = cbCrop.Checked; o.HideScope = cbScope.Checked; o.HideRefPlanes = cbRef.Checked; o.HideUnrefTags = cbTags.Checked;
                o.DwgSetup = cmbSetup.SelectedIndex > 0 ? (string)cmbSetup.SelectedItem : "";
                o.ThinLines = cbThin.Checked; o.DeletePcp = cbPcp.Checked;
                o.PdfSize = cmbPdfSize.SelectedIndex; o.PdfVector = cbVector.Checked; o.PdfNoLinks = cbPdfLinks.Checked;
                o.DwgLinks = cmbDwgLinks.SelectedIndex; o.DwgCompact = cbCompact.Checked;
                o.Save();
                ViewExportRibbon.Update(data.Application);       // быстрый список «Папка экспорта» на ленте
            }
            return Result.Succeeded;
        }
    }
}
