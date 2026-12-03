using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
// WinForms и Revit API содержат одноимённые типы (View, Form, TextBox) — уточняем, как в ViewExportCommands.cs
using View = Autodesk.Revit.DB.View;
using Form = System.Windows.Forms.Form;
using TextBox = System.Windows.Forms.TextBox;
using Button = System.Windows.Forms.Button;
using CheckBox = System.Windows.Forms.CheckBox;
using ListBox = System.Windows.Forms.ListBox;
using Label = System.Windows.Forms.Label;
using Control = System.Windows.Forms.Control;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Выбор папки назначения перед выгрузкой PDF/DWG: окно с проводником (обзор папок), избранными папками
    /// и галочкой «спрашивать при каждом экспорте». Выбранная папка становится текущей папкой экспорта.
    /// </summary>
    public static class ViewExportFolderPicker
    {
        /// <summary>Спросить папку. false — пользователь отказался, выгрузку не начинать.</summary>
        public static bool Ask(UIApplication app, ViewExportOptions o, string what, IList<View> views)
        {
            if (!o.AskFolder)
            {
                if (string.IsNullOrWhiteSpace(o.Folder))
                    o.Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VKiPT_Экспорт");
                return true;
            }
            string info = views == null || views.Count == 0 ? ""
                : views.Count == 1 ? $"«{views[0].Name}»"
                : $"{views.Count} вид. (начиная с «{views[0].Name}»)";
            using (var f = new FolderPickForm(o, what, info))
            {
                var owner = app?.MainWindowHandle ?? IntPtr.Zero;
                var res = owner != IntPtr.Zero ? f.ShowDialog(new WindowWrapper(owner)) : f.ShowDialog();
                if (res != DialogResult.OK) return false;
                o.Folder = f.Result;
                o.AskFolder = f.AskNextTime;
                o.Save();
            }
            try { ViewExportRibbon.Update(app); } catch { }   // подпись «Папка: …» на ленте — сразу
            return true;
        }

        /// <summary>Ближайшая существующая папка (для старта обзора): выбранной может ещё не быть.</summary>
        internal static string Existing(string path)
        {
            try
            {
                var p = (path ?? "").Trim().TrimEnd('\\', '/');
                while (p.Length > 3 && !Directory.Exists(p))
                {
                    var up = Path.GetDirectoryName(p);
                    if (string.IsNullOrEmpty(up) || up == p) break;
                    p = up.TrimEnd('\\', '/');
                }
                return Directory.Exists(p) ? p : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            catch { return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }
        }
    }

    /// <summary>Окно «Куда выгружать».</summary>
    sealed class FolderPickForm : Form
    {
        readonly ViewExportOptions _o;
        readonly TextBox _tb;
        readonly ListBox _lb;
        readonly CheckBox _cbAsk;

        public string Result => _tb.Text.Trim();
        public bool AskNextTime => _cbAsk.Checked;

        public FolderPickForm(ViewExportOptions o, string what, string info)
        {
            _o = o;
            Text = "Куда выгружать — " + what;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(560, 372);

            Controls.Add(new Label
            {
                Left = 10, Top = 10, Width = 540, Height = 34, ForeColor = SystemColors.GrayText,
                Text = $"{what}: {info}. Выберите папку назначения — если её ещё нет, она будет создана при выгрузке."
            });

            Controls.Add(new Label { Left = 10, Top = 48, Width = 160, Text = "Папка назначения:" });
            _tb = new TextBox { Left = 10, Top = 68, Width = 440, Text = o.Folder ?? "" };
            var br = new Button { Left = 456, Top = 66, Width = 94, Height = 27, Text = "Обзор…" };
            br.Click += (s, e) => Browse();
            UiTips.New().SetToolTip(br, "Открыть окно проводника и выбрать папку. Путь можно вписать и вручную (например, вставить из проводника).");
            Controls.AddRange(new Control[] { _tb, br });

            Controls.Add(new Label { Left = 10, Top = 104, Width = 440, Text = "Избранные папки (двойной щелчок — выбрать):" });
            _lb = new ListBox { Left = 10, Top = 124, Width = 440, Height = 128, IntegralHeight = false };
            foreach (var fav in o.Favorites.Where(x => !string.IsNullOrWhiteSpace(x))) _lb.Items.Add(fav);
            _lb.DoubleClick += (s, e) => { if (_lb.SelectedItem is string p) _tb.Text = p; };
            var addFav = new Button { Left = 456, Top = 124, Width = 94, Height = 27, Text = "★ в избранное" };
            var delFav = new Button { Left = 456, Top = 156, Width = 94, Height = 27, Text = "✕ убрать" };
            UiTips.New().SetToolTip(addFav, "Запомнить папку: она появится здесь и в быстром списке «Папка экспорта» на ленте (до 8).");
            UiTips.New().SetToolTip(delFav, "Убрать выбранную в списке папку из избранного.");
            var toFav = new Button { Left = 456, Top = 188, Width = 94, Height = 27, Text = "↑ из поля" };
            UiTips.New().SetToolTip(toFav, "Добавить в избранное папку, вписанную в поле «Папка назначения».");
            addFav.Click += (s, e) => { if (_lb.SelectedItem is string p) AddFav(p); };
            delFav.Click += (s, e) => DelFav();
            toFav.Click += (s, e) => AddFav(Result);
            Controls.AddRange(new Control[] { _lb, addFav, delFav, toFav });

            _cbAsk = new CheckBox
            {
                Left = 10, Top = 262, Width = 540, Height = 24,
                Text = "Спрашивать папку перед каждой выгрузкой (снять — сохранять всегда в папку выше)",
                Checked = o.AskFolder
            };
            Controls.Add(_cbAsk);
            Controls.Add(new Label
            {
                Left = 10, Top = 288, Width = 540, Height = 22, ForeColor = SystemColors.GrayText,
                Text = "Папка запоминается: в следующий раз окно откроется на ней."
            });

            var ok = new Button { Left = 366, Top = 328, Width = 90, Height = 30, Text = "Выгрузить" };
            var cancel = new Button { Left = 462, Top = 328, Width = 88, Height = 30, Text = "Отмена", DialogResult = DialogResult.Cancel };
            ok.Click += OnOk;
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok; CancelButton = cancel;
            FluentTheme.Apply(this);
        }

        void Browse()
        {
            using (var d = new FolderBrowserDialog
            {
                Description = "Куда выгружать файлы",
                ShowNewFolderButton = true,
                SelectedPath = ViewExportFolderPicker.Existing(Result)
            })
                if (d.ShowDialog(this) == DialogResult.OK) _tb.Text = d.SelectedPath;
        }

        void AddFav(string path)
        {
            var p = (path ?? "").Trim().TrimEnd('\\', '/');
            if (p.Length < 2) { Warn("Сначала укажите папку в поле «Папка назначения»."); return; }
            if (_o.Favorites.Any(x => string.Equals(x.TrimEnd('\\', '/'), p, StringComparison.OrdinalIgnoreCase))) return;
            _o.Favorites.Add(p);
            _lb.Items.Add(p);
            try { _o.Save(); } catch { }
        }

        void DelFav()
        {
            if (!(_lb.SelectedItem is string p)) { Warn("Выберите папку в списке избранных."); return; }
            _o.Favorites.RemoveAll(x => string.Equals(x.TrimEnd('\\', '/'), p.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
            _lb.Items.Remove(p);
            try { _o.Save(); } catch { }
        }

        void OnOk(object sender, EventArgs e)
        {
            string p = Result;
            if (p.Length < 2) { Warn("Укажите папку назначения или выберите её кнопкой «Обзор…»."); return; }
            try { Directory.CreateDirectory(p); }
            catch (Exception ex) { Warn("Папку создать не удалось:\n" + ex.Message + "\n\nВыберите другую папку."); return; }
            DialogResult = DialogResult.OK;
            Close();
        }

        void Warn(string t) => MessageBox.Show(this, t, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
