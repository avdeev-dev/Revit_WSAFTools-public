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
        public static bool Ask(UIApplication app, ViewExportOptions o, string what, IList<View> views, bool pdf=false)
        {
            if (!pdf && !o.AskFolder)
            {
                if (string.IsNullOrWhiteSpace(o.Folder))
                    o.Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VKiPT_Экспорт");
                return true;
            }
            string info = views == null || views.Count == 0 ? ""
                : views.Count == 1 ? $"«{views[0].Name}»"
                : $"{views.Count} вид. (начиная с «{views[0].Name}»)";
            using (var f = new FolderPickForm(o, what, info,pdf,pdf?ViewExportService.DefaultPdfName(app.ActiveUIDocument.Document,views,o):null))
            {
                var owner = app?.MainWindowHandle ?? IntPtr.Zero;
                var res = owner != IntPtr.Zero ? f.ShowDialog(new WindowWrapper(owner)) : f.ShowDialog();
                if (res != DialogResult.OK) return false;
                o.Folder = f.Result;
                o.AskFolder = f.AskNextTime;
                o.Favorites=f.Favorites;
                if(pdf){o.PdfCombine=f.CombinePdf;o.PdfCombinedName=f.CombinedName;}
                o.Save();
            }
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
        readonly List<string> _favorites;
        readonly bool _pdf;
        readonly RadioButton _combined;
        readonly TextBox _pdfName;
        public List<string> Favorites=>new List<string>(_favorites);
        public bool CombinePdf=>_pdf&&_combined.Checked;
        public string CombinedName {get;private set;}
        readonly TextBox _tb;
        readonly ListBox _lb;
        readonly CheckBox _cbAsk;

        public string Result => _tb.Text.Trim();
        public bool AskNextTime => _cbAsk.Checked;

        public FolderPickForm(ViewExportOptions o, string what, string info,bool pdf,string defaultName)
        {
            _pdf=pdf;_favorites=o.Favorites.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Text = "Куда выгружать — " + what;
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            int extra=pdf?92:0;
            ClientSize = new Size(620, 372+extra);

            Controls.Add(new Label
            {
                Left = 10, Top = 10, Width = 600, Height = 34, ForeColor = SystemColors.GrayText,
                Text = $"{what}: {info}. Выберите папку назначения — если её ещё нет, она будет создана при выгрузке."
            });

            Controls.Add(new Label { Left = 10, Top = 48, Width = 160, Text = "Папка назначения:" });
            _tb = new TextBox { Left = 10, Top = 68, Width = 488, Text = o.Folder ?? "" };
            var br = new Button { Left = 504, Top = 66, Width = 106, Height = 27, Text = "Обзор…" };
            br.Click += (s, e) => Browse();
            UiTips.New().SetToolTip(br, "Открыть окно проводника и выбрать папку. Путь можно вписать и вручную (например, вставить из проводника).");
            Controls.AddRange(new Control[] { _tb, br });

            Controls.Add(new Label { Left = 10, Top = 104, Width = 440, Text = "★ Избранные папки (щелчок — выбрать):" });
            _lb = new ListBox { Left = 10, Top = 124, Width = 488, Height = 128, IntegralHeight = false };
            foreach (var fav in _favorites) _lb.Items.Add(fav);
            _lb.HorizontalScrollbar=true;
            _lb.SelectedIndexChanged += (s, e) => { if (_lb.SelectedItem is string p) _tb.Text = p; };
            var addFav = new Button { Left = 504, Top = 124, Width = 106, Height = 30, Text = "★ Добавить" };
            var delFav = new Button { Left = 504, Top = 160, Width = 106, Height = 30, Text = "Убрать" };
            UiTips.New().SetToolTip(addFav, "Добавить путь из поля «Папка назначения» в избранное.");
            UiTips.New().SetToolTip(delFav, "Убрать выбранную папку из избранного, не удаляя её с диска.");
            addFav.Click += (s,e)=>AddFav(Result);
            delFav.Click += (s,e)=>DelFav();
            Controls.AddRange(new Control[]{_lb,addFav,delFav});

            if(pdf)
            {
                var mode=new GroupBox{Left=10,Top=256,Width=600,Height=88,Text="Файлы PDF"};
                _combined=new RadioButton{Left=10,Top=20,Width=260,Text="Объединить в один PDF",Checked=o.PdfCombine};
                var separate=new RadioButton{Left=280,Top=20,Width=300,Text="Отдельный PDF для каждого вида",Checked=!o.PdfCombine};
                mode.Controls.AddRange(new Control[]{_combined,separate});
                mode.Controls.Add(new Label{Left=10,Top=52,Width=110,Text="Имя общего PDF:"});
                _pdfName=new TextBox{Left=126,Top=49,Width=426,Text=defaultName??"",Enabled=o.PdfCombine};
                mode.Controls.Add(_pdfName);
                mode.Controls.Add(new Label{Left=556,Top=52,Width=40,Text=".pdf"});
                _combined.CheckedChanged+=(s,e)=>_pdfName.Enabled=_combined.Checked;
                Controls.Add(mode);
            }
            _cbAsk = new CheckBox
            {
                Left = 10, Top = 262+extra, Width = 600, Height = 24,
                Text = "Спрашивать папку перед экспортом DWG (PDF всегда показывает это окно)",
                Checked = o.AskFolder
            };
            Controls.Add(_cbAsk);
            Controls.Add(new Label
            {
                Left = 10, Top = 288+extra, Width = 600, Height = 22, ForeColor = SystemColors.GrayText,
                Text = "Папка запоминается: в следующий раз окно откроется на ней."
            });

            var ok = new Button { Left = 426, Top = 328+extra, Width = 90, Height = 30, Text = "Выгрузить" };
            var cancel = new Button { Left = 522, Top = 328+extra, Width = 88, Height = 30, Text = "Отмена", DialogResult = DialogResult.Cancel };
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
            string p=(path??"").Trim();
            try
            {
                if(!Path.IsPathRooted(p)||string.IsNullOrEmpty(Path.GetPathRoot(p))||Path.GetPathRoot(p).EndsWith(":"))
                {Warn("Укажите полный путь к папке.");return;}
                p=Path.GetFullPath(p);
            }
            catch(Exception ex){Warn("Некорректный путь: "+ex.Message);return;}
            if(_favorites.Any(x=>string.Equals(x.TrimEnd('\\\\','/'),p.TrimEnd('\\\\','/'),StringComparison.OrdinalIgnoreCase)))return;
            _favorites.Add(p);_lb.Items.Add(p);_lb.SelectedIndex=_lb.Items.Count-1;
        }
        void DelFav()
        {
            if(!(_lb.SelectedItem is string p)){Warn("Выберите папку в списке избранных.");return;}
            _favorites.RemoveAll(x=>string.Equals(x,p,StringComparison.OrdinalIgnoreCase));_lb.Items.Remove(p);
        }

        void OnOk(object sender, EventArgs e)
        {
            if(CombinePdf)
            {
                if(!PdfOutputNames.TryCombinedName(_pdfName.Text,out var name)){Warn("Введите допустимое имя PDF (без пути, до 120 символов).");return;}
                CombinedName=name;
            }
            string p = Result;
            if (p.Length < 2) { Warn("Укажите папку назначения или выберите её кнопкой «Обзор…»."); return; }
            try {
                if(!Path.IsPathRooted(p)||string.IsNullOrEmpty(Path.GetPathRoot(p))||Path.GetPathRoot(p).EndsWith(":"))throw new ArgumentException("Укажите полный путь к папке.");
                Directory.CreateDirectory(p);
            }
            catch (Exception ex) { Warn("Папку создать не удалось:\n" + ex.Message + "\n\nВыберите другую папку."); return; }
            DialogResult = DialogResult.OK;
            Close();
        }

        void Warn(string t) => MessageBox.Show(this, t, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
