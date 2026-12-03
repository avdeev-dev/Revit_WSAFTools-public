using System;
using System.Drawing;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Настройки задач: общая папка, имя проекта, напоминания, кнопка на панели быстрого доступа. Открывается из панели, окна и меню.</summary>
    internal static class TkSettingsDialog
    {
        public static void Show(TkApp app, IWin32Window owner)
        {
            var S = app.Settings;
            using (var f = new Form
            {
                Text = "Задачи — настройки", Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 276), ShowInTaskbar = false
            })
            {
                f.Controls.Add(new Label { Text = "Общая папка бюро для общих задач (по файлу на проект):", Left = 10, Top = 12, Width = 540 });
                var tbF = new TextBox { Left = 10, Top = 34, Width = 440, Text = S.SharedFolder };
                var br = new Button { Text = "Обзор…", Left = 456, Top = 32, Width = 94, Height = 26 };
                br.Click += (s, e) =>
                {
                    try
                    {
                        using (var d = new FolderBrowserDialog { SelectedPath = tbF.Text })
                            if (d.ShowDialog(f) == DialogResult.OK) tbF.Text = d.SelectedPath;
                    }
                    catch (Exception ex) { CrashLog.Write(ex, "задачи: выбор папки"); }
                };
                string model = string.IsNullOrEmpty(app.Ctx.DocTitle) ? "(нет открытой модели)" : "«" + app.Ctx.DocTitle + "»";
                f.Controls.Add(new Label { Text = "Имя проекта для активной модели " + model + ":", Left = 10, Top = 74, Width = 540 });
                var tbP = new TextBox { Left = 10, Top = 96, Width = 440, Text = app.ProjectName() };
                f.Controls.Add(new Label
                {
                    Text = "Все модели с одинаковым именем проекта (например подземная и надземная части) видят одни и те же общие задачи.",
                    Left = 10, Top = 124, Width = 540, Height = 34, Tag = "dim"
                });
                var cbAuto = new CheckBox { Text = "Напоминания работают, пока открыт Revit (без открытия окна задач)", Left = 10, Top = 166, Width = 540, Checked = S.Autostart };
                var cbQat = new CheckBox { Text = "Кнопка задач на панели быстрого доступа Revit (счётчики и список задач)", Left = 10, Top = 192, Width = 540, Checked = S.StatusBar };
                var ok = new Button { Text = "ОК", Left = 366, Top = 232, Width = 90, Height = 30, DialogResult = DialogResult.OK, Tag = "primary" };
                var cancel = new Button { Text = "Отмена", Left = 462, Top = 232, Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { tbF, br, tbP, cbAuto, cbQat, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                TkSkin.Apply(f);
                if (f.ShowDialog(owner ?? app.Owner) != DialogResult.OK) return;
                S.SharedFolder = tbF.Text.Trim();
                S.Autostart = cbAuto.Checked;
                if (cbQat.Checked != S.StatusBar) app.SetStatusBar(cbQat.Checked);
                if (!string.IsNullOrEmpty(app.Ctx.DocTitle)) S.Projects[app.Ctx.DocTitle] = tbP.Text.Trim();
                else S.LastProject = tbP.Text.Trim();
                S.Save();
                app.TasksChanged();
            }
        }
    }
}
