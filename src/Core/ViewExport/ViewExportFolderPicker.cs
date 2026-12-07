using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using UIApplication=Autodesk.Revit.UI.UIApplication;
using View=Autodesk.Revit.DB.View;
using DialogResult=System.Windows.Forms.DialogResult;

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


    // Ordinary modal WPF window; native OS folder browser retained.
    sealed class FolderPickForm : IDisposable
    {
        readonly List<string> _favorites;
        readonly bool _pdf;
        readonly bool _initialCombined,_ask;
        readonly string _folder,_what,_info,_defaultName;
        FluentDialog _window;
        FluentChoice _mode;
        TextBox _pdfName,_tb;
        ListBox _lb;
        CheckBox _cbAsk;
        bool closed;
        public List<string> Favorites=>new List<string>(_favorites);
        public bool CombinePdf=>_pdf&&_mode.SelectedIndex==0;
        public string CombinedName{get;private set;}
        public string Result=>_tb.Text.Trim();
        public bool AskNextTime=>_cbAsk.IsChecked==true;
        public FolderPickForm(ViewExportOptions o,string what,string info,bool pdf,string defaultName)
        {
            _pdf=pdf;_initialCombined=o.PdfCombine;_ask=o.AskFolder;_folder=o.Folder??"";_what=what;_info=info;_defaultName=defaultName??"";
            _favorites=o.Favorites.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        public DialogResult ShowDialog(Forms.IWin32Window owner=null)
        {
            _window=new FluentDialog(owner?.Handle??IntPtr.Zero,"Куда выгружать — "+_what,760,_pdf?670:540,460,390);
            _window.Closed+=(o,e)=>closed=true;
            var body=new StackPanel();
            var hint=_window.Text(_what+": "+_info+". Выберите папку назначения. Если её ещё нет, она будет создана при выгрузке.",13,_window.Muted);body.Children.Add(hint);
            var folder=new StackPanel();folder.Children.Add(_window.Text("Папка назначения",15));
            var row=new DockPanel();var browse=_window.MakeButton("Обзор…");browse.Click+=(o,e)=>Browse();DockPanel.SetDock(browse,Dock.Right);row.Children.Add(browse);
            _tb=_window.Edit(_folder,int.MaxValue);row.Children.Add(_tb);folder.Children.Add(row);body.Children.Add(_window.Panel(folder));
            var fav=new StackPanel();fav.Children.Add(_window.Text("Избранные папки",15));
            _lb=new ListBox{Height=145,Background=_window.Card,Foreground=_window.Ink,BorderBrush=_window.BorderBrushSoft,Margin=new Thickness(3)};
            FluentTable.ThemeResources(_lb,_window);ScrollViewer.SetHorizontalScrollBarVisibility(_lb,ScrollBarVisibility.Auto);
            var itemStyle=new Style(typeof(ListBoxItem));itemStyle.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(7,5,7,5)));itemStyle.Setters.Add(new Setter(Control.ForegroundProperty,_window.Ink));
            var selected=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BackgroundProperty,_window.Selected));selected.Setters.Add(new Setter(Control.ForegroundProperty,_window.Ink));itemStyle.Triggers.Add(selected);_lb.ItemContainerStyle=itemStyle;
            foreach(var path in _favorites)_lb.Items.Add(path);
            _lb.SelectionChanged+=(o,e)=>{if(_lb.SelectedItem is string path)_tb.Text=path;};fav.Children.Add(_lb);
            var actions=new WrapPanel();var add=_window.MakeButton("Добавить путь");var del=_window.MakeButton("Убрать из избранного");
            add.Click+=(o,e)=>AddFav(Result);del.Click+=(o,e)=>DelFav();actions.Children.Add(add);actions.Children.Add(del);fav.Children.Add(actions);
            body.Children.Add(_window.Panel(fav));
            if(_pdf)
            {
                var pdf=new StackPanel();pdf.Children.Add(_window.Text("Файлы PDF",15));
                _mode=new FluentChoice(_window,new[]{"Объединить в один PDF","Отдельный PDF для каждого вида"},_initialCombined?0:1);pdf.Children.Add(_mode);
                pdf.Children.Add(_window.Text("Имя общего PDF (.pdf)",12,_window.Muted));
                _pdfName=_window.Edit(_defaultName,240);_pdfName.IsEnabled=_initialCombined;pdf.Children.Add(_pdfName);
                _mode.Changed+=i=>_pdfName.IsEnabled=i==0;body.Children.Add(_window.Panel(pdf));
            }
            _cbAsk=_window.Check("",_ask);_cbAsk.Content=_window.Text("Спрашивать папку перед экспортом DWG (PDF всегда показывает окно)");body.Children.Add(_cbAsk);
            body.Children.Add(_window.Text("Папка запоминается для следующей выгрузки.",12,_window.Muted));
            _window.SetBody(_window.Scroll(body));_window.SetActions("Выгрузить",Commit);
            return _window.ShowDialog()==true?DialogResult.OK:DialogResult.Cancel;
        }
        public void Dispose(){if(_window!=null&&!closed)_window.Close();}
        void Browse()
        {
            using(var d=new Forms.FolderBrowserDialog{Description="Куда выгружать файлы",ShowNewFolderButton=true,SelectedPath=ViewExportFolderPicker.Existing(Result)})
                if(d.ShowDialog(new WindowWrapper(new WindowInteropHelper(_window).Handle))==DialogResult.OK)_tb.Text=d.SelectedPath;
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
            if(_favorites.Any(x=>string.Equals(x.TrimEnd('\\','/'),p.TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase)))return;
            _favorites.Add(p);_lb.Items.Add(p);_lb.SelectedIndex=_lb.Items.Count-1;
        }
        void DelFav()
        {
            if(!(_lb.SelectedItem is string p)){Warn("Выберите папку в списке избранных.");return;}
            _favorites.RemoveAll(x=>string.Equals(x,p,StringComparison.OrdinalIgnoreCase));_lb.Items.Remove(p);
        }

        bool Commit()
        {
            if(CombinePdf)
            {
                if(!PdfOutputNames.TryCombinedName(_pdfName.Text,out var name)){Warn("Введите допустимое имя PDF (без пути, до 120 символов).");return false;}
                CombinedName=name;
            }
            string p = Result;
            if (p.Length < 2) { Warn("Укажите папку назначения или выберите её кнопкой «Обзор…»."); return false; }
            try {
                if(!Path.IsPathRooted(p)||string.IsNullOrEmpty(Path.GetPathRoot(p))||Path.GetPathRoot(p).EndsWith(":"))throw new ArgumentException("Укажите полный путь к папке.");
                Directory.CreateDirectory(p);
            }
            catch (Exception ex) { Warn("Папку создать не удалось:\n" + ex.Message + "\n\nВыберите другую папку."); return false; }
            return true;
        }

        void Warn(string t) => MessageBox.Show(_window,t,_window.Title,MessageBoxButton.OK,MessageBoxImage.Warning);

    }
}
