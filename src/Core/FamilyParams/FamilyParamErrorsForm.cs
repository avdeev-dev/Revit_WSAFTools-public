using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using DB = Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace VKiPT.Utilities
{
    /// <summary>Список ошибок заполнения: какое семейство, что не получилось и почему.</summary>
    public class FamilyParamErrorsForm : Form
    {
        readonly List<FpError> _errors;
        readonly UIDocument _uidoc;
        readonly DataGridView _grid;

        public FamilyParamErrorsForm(UIDocument uidoc, List<FpError> errors)
        {
            _uidoc = uidoc;
            _errors = errors;
            Text = $"Ошибки заполнения параметров ({errors.Count})";
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1000, 520);
            MinimizeBox = false;

            _grid = new DataGridView
            {
                Left = 8, Top = 8, Width = 984, Height = 462,
                Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom,
                ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window
            };
            _grid.Columns.Add("fam", "Семейство"); _grid.Columns["fam"].FillWeight = 18;
            _grid.Columns.Add("typ", "Тип"); _grid.Columns["typ"].FillWeight = 14;
            _grid.Columns.Add("id", "ID"); _grid.Columns["id"].FillWeight = 7;
            _grid.Columns.Add("where", "Где"); _grid.Columns["where"].FillWeight = 18;
            _grid.Columns.Add("what", "Параметр"); _grid.Columns["what"].FillWeight = 12;
            _grid.Columns.Add("why", "Причина"); _grid.Columns["why"].FillWeight = 31;
            _grid.Columns["why"].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            foreach (var e in errors) _grid.Rows.Add(e.Family, e.Type, e.Id, e.Where, e.What, e.Reason);
            Controls.Add(_grid);

            var btnSelect = new Button { Text = "Выделить в модели", Left = 8, Top = 480, Width = 150, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            var btnCopy = new Button { Text = "Копировать", Left = 164, Top = 480, Width = 110, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            var btnExcel = new Button { Text = "Сохранить в Excel…", Left = 280, Top = 480, Width = 150, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            var btnClose = new Button { Text = "Закрыть", Left = 902, Top = 480, Width = 90, Height = 30, Anchor = AnchorStyles.Right | AnchorStyles.Bottom, DialogResult = DialogResult.Cancel };
            Controls.AddRange(new Control[] { btnSelect, btnCopy, btnExcel, btnClose });
            CancelButton = btnClose;

            btnSelect.Click += (o, e) => SelectInModel();
            btnCopy.Click += (o, e) => Copy();
            btnExcel.Click += (o, e) => SaveExcel();
            FluentTheme.Apply(this);
        }

        IEnumerable<FpError> Chosen()
        {
            var rows = _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).ToList();
            return rows.Count > 0 ? rows.Select(i => _errors[i]) : _errors;
        }

        void SelectInModel()
        {
            var ids = Chosen().Select(e => new DB.ElementId(e.Id)).Distinct()
                .Where(id => _uidoc.Document.GetElement(id) != null).ToList();
            if (ids.Count == 0) return;
            try
            {
                _uidoc.Selection.SetElementIds(ids);
                MessageBox.Show(this, $"Выделено элементов: {ids.Count}. Они останутся выделенными после закрытия окон.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        void Copy()
        {
            var sb = new StringBuilder("Семейство\tТип\tID\tГде\tПараметр\tПричина\r\n");
            foreach (var e in Chosen()) sb.Append($"{e.Family}\t{e.Type}\t{e.Id}\t{e.Where}\t{e.What}\t{e.Reason}\r\n");
            try { Clipboard.SetText(sb.ToString()); } catch { }
        }

        void SaveExcel()
        {
            using (var d = new SaveFileDialog { Filter = "Книга Excel (*.xlsx)|*.xlsx", FileName = $"Ошибки заполнения параметров {DateTime.Now:yyyy-MM-dd HH-mm}.xlsx" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var sh = new XSheet { Name = "Ошибки", Widths = new[] { 30.0, 24, 10, 34, 22, 70 } };
                sh.Add("Семейство", "Тип", "ID", "Где", "Параметр", "Причина");
                foreach (var e in _errors) sh.Add(e.Family, e.Type, e.Id, e.Where, e.What, new XCell(e.Reason, XlsxWriter.Text));
                try { XlsxWriter.Save(d.FileName, new List<XSheet> { sh }); }
                catch (Exception ex) { MessageBox.Show(this, "Не удалось сохранить: " + ex.Message, Text); }
            }
        }
    }
}
