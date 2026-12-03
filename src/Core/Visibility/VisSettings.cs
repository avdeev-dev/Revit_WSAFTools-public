using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace VKiPT.Utilities
{
    /// <summary>Локальные настройки списка и отображаемых имён; модель не изменяется.</summary>
    internal sealed class VisSettings
    {
        public Dictionary<string,string> LinkAliases = new Dictionary<string,string>(StringComparer.Ordinal);
        public HashSet<string> HiddenLinks = new HashSet<string>(), HiddenModel = new HashSet<string>(), HiddenAnnot = new HashSet<string>();

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "vis_pane.ini");

        public static VisSettings Load()
        {
            var o = new VisSettings();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if(VisLinkNames.Decode(l,out var name,out var alias)){o.LinkAliases[name]=alias;continue;}
                    var p = l.Split(new[] { '\t' }, 2);
                    if (p.Length < 2) continue;
                    switch (p[0])
                    {
                        case "HL": o.HiddenLinks.Add(p[1]); break;
                        case "HM": o.HiddenModel.Add(p[1]); break;
                        case "HA": o.HiddenAnnot.Add(p[1]); break;
                    }
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            var lines=new List<string>();
            lines.AddRange(HiddenLinks.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>"HL\t"+x));
            lines.AddRange(HiddenModel.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>"HM\t"+x));
            lines.AddRange(HiddenAnnot.OrderBy(x=>x,StringComparer.Ordinal).Select(x=>"HA\t"+x));
            lines.AddRange(LinkAliases.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>VisLinkNames.Encode(x.Key,x.Value)));
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string temp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllLines(temp,lines,Encoding.UTF8);
                if(File.Exists(FilePath))File.Replace(temp,FilePath,null);else File.Move(temp,FilePath);
            }
            finally{try{if(File.Exists(temp))File.Delete(temp);}catch{}}
        }

        public static bool ShowDialog(IWin32Window owner, IEnumerable<string> links, IEnumerable<string> model, IEnumerable<string> annot)
        {
            var s = Load();
            using (var f = new Form
            {
                Text = "Фильтры и видимость — настройки", Font = new Font("Segoe UI", 9f), FormBorderStyle = FormBorderStyle.Sizable,
                AutoScaleDimensions=new SizeF(96,96), AutoScaleMode=AutoScaleMode.Dpi, MinimumSize=new Size(500,400),
                MaximizeBox = true, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(720, 480), ShowInTaskbar = false
            })
            {
                FormHandle.Ensure(f);
                var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=3};
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(new Label{Text="Имена действуют только в панели. Пустое имя — автоматически. Флажок управляет показом в списке, а не видимостью на виде.",Dock=DockStyle.Top,AutoSize=true,MaximumSize=new Size(660,0),Margin=new Padding(0,0,0,8)},0,0);
                var tabs = new TabControl { Dock=DockStyle.Fill };
                layout.Controls.Add(tabs,0,1);
                var linkPage=new TabPage("Связи");
                var grid=new DataGridView{Dock=DockStyle.Fill,AutoGenerateColumns=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
                    AllowUserToOrderColumns=false,RowHeadersVisible=false,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCells,
                    SelectionMode=DataGridViewSelectionMode.CellSelect,MultiSelect=false,EditMode=DataGridViewEditMode.EditOnEnter};
                grid.Columns.Add(new DataGridViewCheckBoxColumn{HeaderText="Показ",Width=62});
                grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="Имя связи",ReadOnly=true,AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,FillWeight=55});
                grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="Авто",ReadOnly=true,Width=90});
                grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="Отображаемое имя",AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,FillWeight=45,MaxInputLength=80});
                grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
                foreach(var name in links.Concat(s.HiddenLinks).Concat(s.LinkAliases.Keys).Distinct().OrderBy(n=>n,NaturalComparer.Instance))
                {
                    int index=grid.Rows.Add(!s.HiddenLinks.Contains(name),name,VisLinkNames.Automatic(name),s.LinkAliases.TryGetValue(name,out var alias)?alias:"");
                    grid.Rows[index].Tag=name;
                    grid.Rows[index].Cells[1].ToolTipText=name;
                }
                var linkBar=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(0,4,0,0)};
                var allLinks=new Button{Text="Все",AutoSize=true};var noneLinks=new Button{Text="Ничего",AutoSize=true};
                allLinks.Click+=(o,e)=>{grid.EndEdit();foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=true;};
                noneLinks.Click+=(o,e)=>{grid.EndEdit();foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=false;};
                linkBar.Controls.AddRange(new Control[]{allLinks,noneLinks});linkPage.Controls.Add(grid);linkPage.Controls.Add(linkBar);tabs.TabPages.Add(linkPage);
                CheckedListBox Page(string title, IEnumerable<string> names, HashSet<string> hidden)
                {
                    var page = new TabPage(title);
                    var lb = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
                    foreach (var n in names.Concat(hidden).Distinct().OrderBy(n => n, NaturalComparer.Instance))
                        lb.Items.Add(n, !hidden.Contains(n));
                    var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(0, 4, 0, 0) };
                    var all = new Button { Text = "Все", Width = 80, Height = 26 };
                    var none = new Button { Text = "Ничего", Width = 80, Height = 26 };
                    all.Click += (o, e) => { for (int i = 0; i < lb.Items.Count; i++) lb.SetItemChecked(i, true); };
                    none.Click += (o, e) => { for (int i = 0; i < lb.Items.Count; i++) lb.SetItemChecked(i, false); };
                    bar.Controls.AddRange(new Control[] { all, none });
                    page.Controls.Add(lb); page.Controls.Add(bar);
                    tabs.TabPages.Add(page);
                    return lb;
                }
                var lbM = Page("Элементы", model, s.HiddenModel);
                var lbA = Page("Аннотации", annot, s.HiddenAnnot);
                var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Margin=new Padding(0,8,0,0)};
                var ok=new Button{Text="Сохранить",AutoSize=true,DialogResult=DialogResult.OK};
                var cancel=new Button{Text="Отмена",AutoSize=true,DialogResult=DialogResult.Cancel};
                actions.Controls.Add(cancel);actions.Controls.Add(ok);layout.Controls.Add(actions,0,2);f.Controls.Add(layout);
                f.AcceptButton = ok; f.CancelButton = cancel;
                FluentTheme.Apply(f);
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                HashSet<string> Hidden(CheckedListBox lb)
                {
                    var h = new HashSet<string>();
                    for (int i = 0; i < lb.Items.Count; i++) if (!lb.GetItemChecked(i)) h.Add((string)lb.Items[i]);
                    return h;
                }
                try
                {
                    if(!grid.EndEdit())throw new InvalidOperationException("Не удалось подтвердить редактирование имени.");
                    s.HiddenLinks.Clear();s.LinkAliases.Clear();
                    foreach(DataGridViewRow row in grid.Rows)
                    {
                        string name=(string)row.Tag;
                        if(!Convert.ToBoolean(row.Cells[0].Value))s.HiddenLinks.Add(name);
                        string alias=VisLinkNames.Clean(Convert.ToString(row.Cells[3].Value));
                        if(alias.Length>0)s.LinkAliases[name]=alias;
                    }
                    s.HiddenModel=Hidden(lbM);s.HiddenAnnot=Hidden(lbA);
                    s.Save();return true;
                }
                catch(Exception ex)
                {
                    CrashLog.Write(ex,"видимость: сохранение настроек");
                    MessageBox.Show(owner,"Настройки не сохранены: "+ex.Message,f.Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return false;
                }
            }
        }
    }
}
