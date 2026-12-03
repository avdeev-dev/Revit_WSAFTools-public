using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Окно создания и редактирования задачи (немодальное).</summary>
    internal sealed class TkEditorForm : Form
    {
        static readonly string[] Priorities = { "Без приоритета", "Низкий", "Средний", "Высокий" };
        static readonly int[] RemCodes = { 0, 180, 120, 60, 30 };
        static readonly string[] RemTexts = { "Утром в день срока (в 9:00)", "За 3 часа", "За 2 часа", "За 1 час", "За 30 минут" };

        readonly TkApp _app;
        readonly string _path;
        readonly bool _shared, _isNew;
        readonly TaskItem _t;
        readonly Action _saved;
        readonly List<string> _users;
        bool _fillingSubs;

        TextBox _tbTitle, _tbNotes, _tbDate, _tbTags, _tbNewSub;
        ComboBox _cmbTime, _cmbPri, _cmbAssignee;
        Label _hint, _link, _meta;
        CheckBox[] _rem;
        CheckedListBox _subs;
        Panel _body;

        public TkEditorForm(TkApp app, string path, bool shared, TaskItem task, IEnumerable<string> users, Action saved)
        {
            FormHandle.Ensure(this);   // дескриптор — до заполнения полей (см. FormHandle)
            _app = app; _path = path; _shared = shared; _saved = saved;
            _isNew = task == null;
            _t = task?.Clone() ?? new TaskItem
            {
                Title = "", Author = app.User, Created = TaskItem.Now(), Assignee = shared ? app.User : "",
                Due = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Reminders = new List<int> { 0 }
            };
            _users = (users ?? Enumerable.Empty<string>()).Concat(new[] { app.User }).Where(x => !string.IsNullOrWhiteSpace(x))
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

            Text = _isNew ? "Новая задача" : "Задача";
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(480, 660);
            MinimumSize = new Size(500, 520);
            Build();
            Fill();
            TkSkin.Apply(this);
            KeyPreview = true;
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        }

        void Build()
        {
            // нижняя панель с кнопками
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 74 };
            var bSave = new Button { Text = "Сохранить", Left = 8, Top = 6, Width = 110, Height = 30, Tag = "primary" };
            bSave.Click += (s, e) => Save(false);
            bottom.Controls.Add(bSave);
            int x = 124;
            if (!_isNew)
            {
                var bDone = new Button { Text = _t.Done ? "Вернуть в работу" : "Выполнено", Left = x, Top = 6, Width = 130, Height = 30 };
                bDone.Click += (s, e) => Save(true);
                var bDel = new Button { Text = "Удалить", Left = x + 136, Top = 6, Width = 90, Height = 30 };
                bDel.Click += (s, e) => Delete();
                bottom.Controls.AddRange(new Control[] { bDone, bDel });
                x += 232;
            }
            var bCancel = new Button { Text = "Отмена", Left = x, Top = 6, Width = 90, Height = 30 };
            bCancel.Click += (s, e) => Close();
            bottom.Controls.Add(bCancel);
            _meta = new Label { Left = 8, Top = 42, Width = 460, Height = 30, Tag = "dim", Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            bottom.Controls.Add(_meta);

            _body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            Controls.Add(_body);
            Controls.Add(bottom);

            int y = 8;
            const int W = 440;
            Label Cap(string text)
            {
                var l = new Label { Text = text, Left = 8, Top = y, Width = W, Height = 16, Tag = "dim" };
                _body.Controls.Add(l); y += 18;
                return l;
            }
            T Add<T>(T c, int left, int top, int width, int height = 0) where T : Control
            {
                c.Left = left; c.Top = top; c.Width = width;
                if (height > 0) c.Height = height;
                _body.Controls.Add(c);
                return c;
            }

            Cap("Задача");
            _tbTitle = Add(new TextBox { Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold) }, 8, y, W);
            _tbTitle.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top; y += 32;
            Cap("Описание");
            _tbNotes = Add(new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true }, 8, y, W, 70);
            _tbNotes.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top; y += 78;

            Cap("Срок: дата (дд.мм.гггг) и время");
            _tbDate = Add(new TextBox(), 8, y, 110);
            var bPrev = Add(new Button { Text = "◀" }, 124, y - 1, 30, 25);
            var bNext = Add(new Button { Text = "▶" }, 158, y - 1, 30, 25);
            _cmbTime = Add(new ComboBox { DropDownStyle = ComboBoxStyle.DropDown }, 198, y, 92);
            _cmbTime.Items.Add("");
            for (int m = 7 * 60; m <= 22 * 60; m += 30) _cmbTime.Items.Add($"{m / 60:00}:{m % 60:00}");
            bPrev.Click += (s, e) => ShiftDay(-1);
            bNext.Click += (s, e) => ShiftDay(1);
            _tbDate.TextChanged += (s, e) => UpdateHints();
            _cmbTime.SelectedIndexChanged += (s, e) => BeginInvoke(new Action(UpdateHints));
            _cmbTime.TextChanged += (s, e) => UpdateHints();
            y += 30;
            int bx = 8;
            void Quick(string text, Action a, int w)
            {
                var b = Add(new Button { Text = text }, bx, y, w, 26);
                b.Click += (s, e) => a();
                bx += w + 6;
            }
            Quick("Сегодня", () => SetDate(DateTime.Today), 80);
            Quick("Завтра", () => SetDate(DateTime.Today.AddDays(1)), 80);
            Quick("Пятница", () => SetDate(NextFriday()), 80);
            Quick("+7 дней", () => SetDate(DateTime.Today.AddDays(7)), 80);
            Quick("Без срока", () => { _tbDate.Text = ""; _cmbTime.Text = ""; }, 90);
            y += 32;
            _hint = Add(new Label { Tag = "dim" }, 8, y, W, 32); y += 36;

            Cap("Напоминания");
            _rem = new CheckBox[RemCodes.Length];
            for (int i = 0; i < RemCodes.Length; i++)
            {
                _rem[i] = Add(new CheckBox { Text = RemTexts[i] }, 8, y, W, 22);
                y += 24;
            }
            y += 4;

            Cap("Приоритет");
            _cmbPri = Add(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 8, y, 200);
            _cmbPri.Items.AddRange(Priorities);
            y += 32;

            if (_shared)
            {
                Cap("Исполнитель");
                _cmbAssignee = Add(new ComboBox { DropDownStyle = ComboBoxStyle.DropDown }, 8, y, W);
                _cmbAssignee.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
                foreach (var u in _users) _cmbAssignee.Items.Add(u);
                y += 32;
            }

            Cap("Теги (через запятую)");
            _tbTags = Add(new TextBox(), 8, y, W);
            _tbTags.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top; y += 32;

            Cap("Привязка к модели Revit");
            _link = Add(new Label(), 8, y, W, 48); y += 50;
            bx = 8;
            void LinkBtn(string text, Action a, int w)
            {
                var b = Add(new Button { Text = text }, bx, y, w, 26);
                b.Click += (s, e) => a();
                bx += w + 6;
            }
            LinkBtn("Привязать текущий вид", () => LinkCurrent(false), 160);
            LinkBtn("+ выделенные элементы", () => LinkCurrent(true), 160);
            y += 30; bx = 8;
            LinkBtn("Перейти", () => { if (_t.Link != null) _app.GoTo(_t.Link); }, 90);
            LinkBtn("Снять привязку", () => { _t.Link = null; ShowLink(); }, 120);
            y += 36;

            Cap("Подзадачи");
            _subs = Add(new CheckedListBox { CheckOnClick = true, IntegralHeight = false }, 8, y, W, 96);
            _subs.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            _subs.ItemCheck += (s, e) =>
            {
                if (!_fillingSubs && e.Index >= 0 && e.Index < _t.Subtasks.Count) _t.Subtasks[e.Index].Done = e.NewValue == CheckState.Checked;
            };
            y += 102;
            _tbNewSub = Add(new TextBox(), 8, y, 300);
            _tbNewSub.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { AddSub(); e.SuppressKeyPress = true; } };
            var bAdd = Add(new Button { Text = "Добавить" }, 314, y - 1, 70, 25);
            var bRem = Add(new Button { Text = "Удалить" }, 388, y - 1, 60, 25);
            bAdd.Click += (s, e) => AddSub();
            bRem.Click += (s, e) =>
            {
                int i = _subs.SelectedIndex;
                if (i >= 0 && i < _t.Subtasks.Count) { _t.Subtasks.RemoveAt(i); FillSubs(); }
            };
            y += 34;
            _body.AutoScrollMinSize = new Size(0, y + 8);
        }

        void Fill()
        {
            _tbTitle.Text = _t.Title;
            _tbNotes.Text = _t.Notes;
            _tbDate.Text = _t.DueDate?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "";
            _cmbTime.Text = _t.DueTime;
            for (int i = 0; i < _rem.Length; i++) _rem[i].Checked = _t.Reminders.Contains(RemCodes[i]);
            _cmbPri.SelectedIndex = Math.Max(0, Math.Min(3, _t.Priority));
            if (_cmbAssignee != null) _cmbAssignee.Text = _t.Assignee;
            _tbTags.Text = _t.Tags;
            FillSubs();
            ShowLink();
            UpdateHints();
            _meta.Text = _isNew ? "" : $"Автор: {_t.Author}. Создано: {Pretty(_t.Created)}. Изменено: {Pretty(_t.Modified)}" + (_t.Done ? $". Выполнено: {Pretty(_t.DoneAt)}" : "") + ".";
            Shown += (s, e) => { _tbTitle.Focus(); _tbTitle.SelectAll(); };
        }

        static string Pretty(string iso) =>
            DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd.MM.yyyy HH:mm") : "—";

        static DateTime NextFriday()
        {
            var d = DateTime.Today;
            int add = ((int)DayOfWeek.Friday - (int)d.DayOfWeek + 7) % 7;
            return d.AddDays(add == 0 ? 7 : add);
        }

        DateTime? ParseDate() =>
            DateTime.TryParseExact(_tbDate.Text.Trim(), new[] { "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy" }, CultureInfo.InvariantCulture,
                                   DateTimeStyles.None, out var d) ? d : (DateTime?)null;

        /// <summary>Время ЧЧ:ММ; "" — не задано; null — не распознано.</summary>
        string ParseTime()
        {
            string s = (_cmbTime.Text ?? "").Trim().Replace('.', ':').Replace('-', ':');
            if (s.Length == 0) return "";
            if (int.TryParse(s, out int h) && h >= 0 && h < 24) return $"{h:00}:00";
            return TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var t) && t < TimeSpan.FromDays(1) ? $"{t.Hours:00}:{t.Minutes:00}" : null;
        }

        void SetDate(DateTime d) => _tbDate.Text = d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        void ShiftDay(int k) => SetDate((ParseDate() ?? DateTime.Today).AddDays(k));

        static string DayName(DateTime d) => d.ToString("dddd", CultureInfo.GetCultureInfo("ru-RU"));

        void UpdateHints()
        {
            var d = ParseDate();
            string tm = ParseTime();
            bool dateOk = _tbDate.Text.Trim().Length == 0 || d.HasValue;
            bool hasTime = !string.IsNullOrEmpty(tm);
            for (int i = 0; i < _rem.Length; i++) _rem[i].Enabled = d.HasValue && (RemCodes[i] == 0 || hasTime);
            _hint.Text = !dateOk ? "⚠ Дата не распознана — введите в виде дд.мм.гггг."
                       : tm == null ? "⚠ Время не распознано — введите ЧЧ:ММ."
                       : !d.HasValue ? "Без срока — напоминаний нет."
                       : !hasTime ? $"Срок: {d.Value:dd.MM.yyyy} ({DayName(d.Value)}), в течение дня. Напоминания «за N часов» — после выбора времени."
                       : $"Срок: {d.Value:dd.MM.yyyy} ({DayName(d.Value)}) к {tm}. В момент срока тоже придёт напоминание.";
        }

        void FillSubs()
        {
            _fillingSubs = true;
            try
            {
                _subs.Items.Clear();
                foreach (var st in _t.Subtasks) _subs.Items.Add(st.Text, st.Done);
            }
            finally { _fillingSubs = false; }
        }

        void AddSub()
        {
            if (string.IsNullOrWhiteSpace(_tbNewSub.Text)) return;
            _t.Subtasks.Add(new SubTask { Text = _tbNewSub.Text.Trim() });
            _tbNewSub.Text = "";
            FillSubs();
        }

        void ShowLink()
        {
            var l = _t.Link;
            _link.Text = l == null ? "— не привязана" :
                $"{(l.IsSheet ? "Лист" : "Вид")}: {l.ViewName}\nМодель: {l.DocTitle}" + (l.ElementUids.Count > 0 ? $"\nЭлементов: {l.ElementUids.Count}" : "");
        }

        /// <summary>Привязать вид, открытый сейчас в Revit (и выделенные элементы).</summary>
        public void LinkCurrent(bool withSelection)
        {
            _app.CurrentLink(withSelection, r =>
            {
                if (IsDisposed) return;
                if (r.Error != null) { MessageBox.Show(this, r.Error, "Задачи ВКиПТ", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                if (withSelection && _t.Link != null && _t.Link.ViewUid == r.Link.ViewUid)
                    _t.Link.ElementUids = _t.Link.ElementUids.Union(r.Link.ElementUids).ToList();
                else _t.Link = r.Link;
                ShowLink();
            });
        }

        bool Read()
        {
            _t.Title = _tbTitle.Text.Trim();
            if (_t.Title.Length == 0) { MessageBox.Show(this, "Введите название задачи.", "Задачи ВКиПТ"); return false; }
            var d = ParseDate();
            if (_tbDate.Text.Trim().Length > 0 && !d.HasValue) { MessageBox.Show(this, "Дата не распознана: введите дд.мм.гггг.", "Задачи ВКиПТ"); return false; }
            string tm = ParseTime();
            if (tm == null) { MessageBox.Show(this, "Время не распознано: введите ЧЧ:ММ.", "Задачи ВКиПТ"); return false; }
            _t.Due = d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            _t.DueTime = d.HasValue ? tm : "";
            _t.Reminders = Enumerable.Range(0, _rem.Length).Where(i => _rem[i].Enabled && _rem[i].Checked).Select(i => RemCodes[i]).ToList();
            _t.Notes = _tbNotes.Text;
            _t.Priority = Math.Max(0, _cmbPri.SelectedIndex);
            _t.Tags = _tbTags.Text.Trim();
            if (_cmbAssignee != null) _t.Assignee = (_cmbAssignee.Text ?? "").Trim();
            return true;
        }

        void Save(bool toggleDone)
        {
            if (!Read()) return;
            if (toggleDone) { _t.Done = !_t.Done; _t.DoneAt = _t.Done ? TaskItem.Now() : ""; }
            Persist();
        }

        void Delete()
        {
            if (MessageBox.Show(this, $"Удалить задачу «{_t.Title}»?", "Задачи ВКиПТ", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _t.Deleted = true;
            Persist();
        }

        void Persist()
        {
            _t.Modified = TaskItem.Now();
            try
            {
                TaskStore.Save(_path, new[] { _t });
                _saved?.Invoke();
                Close();
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex, "задачи");
                MessageBox.Show(this, "Не удалось сохранить задачу:\n" + ex.Message, "Задачи ВКиПТ");
            }
        }
    }
}
