using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Всплывающее напоминание в правом нижнем углу экрана; не забирает фокус у Revit.</summary>
    internal sealed class TkToast : Form
    {
        public readonly string TaskId;
        readonly TkApp _app;
        readonly string _path, _key;
        readonly bool _shared;

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080;    // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW — без кнопки на панели задач и без фокуса
                return cp;
            }
        }

        static string WhenText(int code) =>
            code == 0 ? "Сегодня срок задачи" :
            code == -1 ? "⚠ Срок задачи наступил" :
            code >= 60 ? $"Через {code / 60} ч срок задачи" : $"Через {code} мин срок задачи";

        public TkToast(TkApp app, TaskItem t, string path, bool shared, int code, string key)
        {
            _app = app; _path = path; _shared = shared; _key = key; TaskId = t.Id;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9f);
            Width = 390;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(2);

            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 8, 10, 10) };
            var head = new Label { Text = "⏰ " + WhenText(code), AutoSize = true, MaximumSize = new Size(360, 0), Tag = "dim" };
            var title = new Label { Text = t.Title, AutoSize = true, MaximumSize = new Size(360, 0), Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Margin = new Padding(0, 4, 0, 2) };
            string where = shared ? "Проект «" + Path.GetFileName(path).Replace(".tasks.json", "") + "»" : "Личная задача";
            var info = new Label
            {
                Text = $"Срок: {t.DueText()}   ·   {where}" + (t.Link != null ? $"\n{(t.Link.IsSheet ? "📄 " : "🔗 ")}{t.Link.ViewName}" : ""),
                AutoSize = true, MaximumSize = new Size(360, 0), Tag = "dim"
            };
            var btns = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 8, 0, 0), MaximumSize = new Size(366, 0) };
            Button B(string text, Action a, bool primary = false)
            {
                var b = new Button { Text = text, AutoSize = true, Padding = new Padding(4, 1, 4, 1), Margin = new Padding(0, 0, 6, 4), Tag = primary ? "primary" : null };
                b.Click += (s, e) => a();
                return b;
            }
            btns.Controls.Add(B("Открыть", () => { OpenTask(); Close(); }, true));
            if (t.Link != null) btns.Controls.Add(B("К виду", () => _app.GoTo(t.Link)));
            btns.Controls.Add(B("Выполнено", () => { Done(); Close(); }));
            btns.Controls.Add(B("Отложить 15 мин", () => { ReminderLog.Snooze(_key, DateTime.Now.AddMinutes(15)); Close(); }));
            btns.Controls.Add(B("✕ Закрыть", Close));                // просто закрыть (напоминание уже показано — повторно не всплывёт)

            flow.Controls.AddRange(new Control[] { head, title, info, btns });
            Controls.Add(flow);
            // крестик в правом верхнем углу и Esc — тоже закрыть
            var closeX = new Label { Text = "✕", AutoSize = false, Size = new Size(22, 22), TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand, Tag = "dim" };
            closeX.Click += (s, e) => { try { Close(); } catch { } };
            Controls.Add(closeX);
            closeX.BringToFront();
            Layout += (s, e) => { try { closeX.Location = new Point(ClientSize.Width - closeX.Width - 6, 6); } catch { } };
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) try { Close(); } catch { } };
            TkSkin.Apply(this);
            BackColor = code == -1 ? TkSkin.Red : TkSkin.Accent;     // цветная рамка вокруг карточки
            flow.BackColor = TkSkin.Card;
            foreach (Control c in flow.Controls) if (c is Label) c.BackColor = TkSkin.Card;
            closeX.BackColor = TkSkin.Card; closeX.ForeColor = TkSkin.Text2;
            btns.BackColor = TkSkin.Card;
        }

        TaskItem Fresh() => TaskStore.Load(_path).FirstOrDefault(x => x.Id == TaskId);

        void OpenTask()
        {
            var t = Fresh();
            if (t != null) _app.OpenEditor(_path, _shared, t, null);
        }

        void Done()
        {
            var t = Fresh();
            if (t == null) return;
            t.Done = true; t.DoneAt = TaskItem.Now(); t.Modified = TaskItem.Now();
            try { TaskStore.Save(_path, new[] { t }); _app.TasksChanged(); }
            catch (Exception ex) { CrashLog.Write(ex, "задачи"); MessageBox.Show("Не удалось сохранить задачу:\n" + ex.Message, "Задачи ВКиПТ"); }
        }
    }
}
