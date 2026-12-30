using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ComboBox=System.Windows.Controls.ComboBox;
using TextBox=System.Windows.Controls.TextBox;
using TaskDialog=Autodesk.Revit.UI.TaskDialog;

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
                if (views.Count == 0) { TaskDialog.Show(title, "Выбранные виды или активный вид нельзя напечатать. Откройте план, разрез, фасад, 3D-вид или чертёжный вид."); return Result.Cancelled; }
                // окно проводника: куда выгружать (можно отключить в настройках экспорта)
                if (!ViewExportFolderPicker.Ask(data.Application, o, title, views,true)) return Result.Cancelled;
                var paths = ViewExportService.ExportPdfFiles(uidoc.Document, views, o);
                if (paths.Count == 0) { TaskDialog.Show(title, "Revit не выгрузил PDF."); return Result.Failed; }
                if (o.OpenFolder) ViewExportService.OpenFolder(paths[0]);
                else TaskDialog.Show(title, $"Выгружено PDF: {paths.Count} ({views.Count} вид.) — {System.IO.Path.GetDirectoryName(paths[0])}");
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
                if (views.Count == 0) { TaskDialog.Show(title, "Выбранные виды или активный вид нельзя выгрузить. Откройте план, разрез, фасад, 3D-вид или чертёжный вид."); return Result.Cancelled; }
                // окно проводника: куда выгружать (можно отключить в настройках экспорта)
                if (!ViewExportFolderPicker.Ask(data.Application, o, title, views)) return Result.Cancelled;
                var problems = new List<string>();
                var files = ViewExportService.ExportDwg(uidoc.Document, views, o, problems);
                if (files.Count > 0 && o.OpenFolder) ViewExportService.OpenFolder(files[0]);
                if (problems.Count > 0 || files.Count == 0 || !o.OpenFolder)
                    TaskDialog.Show(title, $"Выгружено основных DWG: {files.Count}" + (files.Count > 0 ? $" — {System.IO.Path.GetDirectoryName(files[0])}" : "") +
                                           (problems.Count > 0 ? "\n\n" + string.Join("\n", problems) : ""));
                return files.Count > 0 ? Result.Succeeded : Result.Failed;
            }
            catch (Exception ex) { message = ex.Message; TaskDialog.Show(title + " — ошибка", ex.Message); return Result.Failed; }
        }
    }


    [Transaction(TransactionMode.ReadOnly)]
    public class ViewExportSettingsCommand:IExternalCommand
    {
        public Result Execute(ExternalCommandData data,ref string message,ElementSet elements)
        {
            var doc=data.Application.ActiveUIDocument?.Document;
            var o=ViewExportOptions.Load();
            var d=new FluentDialog(data.Application.MainWindowHandle,"Экспорт вида — настройки",760,730,480,420);
            var root=new DockPanel{LastChildFill=true};
            var nav=new FluentChoice(d,new[]{"Общие","PDF","DWG"},0);DockPanel.SetDock(nav,Dock.Top);root.Children.Add(nav);
            var host=new ContentControl();root.Children.Add(host);
            void Label(StackPanel p,string text){var t=d.Text(text,12,d.Muted);t.Margin=new Thickness(3,5,3,3);p.Children.Add(t);}
            ComboBox Combo(StackPanel p,string label,IEnumerable<string> values,int index)
            {
                Label(p,label);var b=FluentTable.Combo(d,values.ToList());b.SelectedIndex=index;p.Children.Add(b);return b;
            }
            System.Windows.Controls.CheckBox Check(StackPanel p,string label,bool value){var b=d.Check("",value);b.Content=d.Text(label);p.Children.Add(b);return b;}
            System.Windows.Controls.Button Btn(string label,Action run){var b=d.MakeButton(label);b.Click+=(s,e)=>run();return b;}
            var common=new StackPanel();Label(common,"Папка назначения");
            var tbFolder=FluentTable.Combo(d,null,true);
            foreach(var fav in o.Favorites)tbFolder.Items.Add(fav);tbFolder.Text=o.Folder??"";common.Children.Add(tbFolder);
            var actions=new WrapPanel();
            actions.Children.Add(Btn("Обзор…",()=>{using(var picker=new Forms.FolderBrowserDialog{SelectedPath=ViewExportFolderPicker.Existing(tbFolder.Text)})if(picker.ShowDialog(new WindowWrapper(new WindowInteropHelper(d).Handle))==Forms.DialogResult.OK)tbFolder.Text=picker.SelectedPath;}));
            actions.Children.Add(Btn("В избранное",()=>{var p=tbFolder.Text.Trim();if(p.Length>0&&!o.Favorites.Any(x=>string.Equals(x,p,StringComparison.OrdinalIgnoreCase))){o.Favorites.Add(p);tbFolder.Items.Add(p);}}));
            actions.Children.Add(Btn("Убрать из избранного",()=>{var p=tbFolder.Text.Trim();o.Favorites.RemoveAll(x=>string.Equals(x,p,StringComparison.OrdinalIgnoreCase));for(int k=tbFolder.Items.Count-1;k>=0;k--)if(string.Equals(tbFolder.Items[k] as string,p,StringComparison.OrdinalIgnoreCase))tbFolder.Items.RemoveAt(k);tbFolder.Text=p;}));
            common.Children.Add(actions);Label(common,"Маска имени файла");var tbMask=d.Edit(ExportNameMask.Display(o.Mask),int.MaxValue);common.Children.Add(tbMask);
            Label(common,"Вставить в маску:");
            var maskActions=new WrapPanel();
            foreach(var token in ExportNameMask.Tokens)
            {
                string value=token.Value;
                var button=Btn(char.ToUpper(value[1])+value.Substring(2,value.Length-3),()=>{
                    int start=tbMask.SelectionStart;
                    tbMask.SelectedText=value;
                    tbMask.Focus();tbMask.CaretIndex=start+value.Length;
                });
                button.ToolTip="Вставить "+value;
                maskActions.Children.Add(button);
            }
            common.Children.Add(maskActions);
            Label(common,"Например: {имя вида} — {дата}. Можно добавить свой текст и разделители.");
            var cbOpen=Check(common,"Открыть папку после выгрузки",o.OpenFolder);
            var cbAsk=Check(common,"Спрашивать папку назначения при экспорте DWG",o.AskFolder);
            Label(common,"PDF всегда показывает окно выбора папки и объединения файлов.");

            var pdf=new StackPanel();var paperNames=ViewExportService.PaperFormats().Select(n=>n=="Default"?"по размеру вида":n).ToList();
            int pi=paperNames.IndexOf(o.Paper=="Default"||string.IsNullOrEmpty(o.Paper)?"по размеру вида":o.Paper);
            var cmbPaper=Combo(pdf,"Бумага",paperNames,Math.Max(0,pi));
            var cmbOr=Combo(pdf,"Ориентация",new[]{"авто","книжная","альбомная"},Math.Max(0,Math.Min(2,o.Orientation)));
            var cmbZoom=Combo(pdf,"Масштаб",new[]{"100 % (масштаб вида)","вписать в лист"},o.FitToPage?1:0);
            var cmbColor=Combo(pdf,"Цвет",new[]{"цветной","оттенки серого","чёрно-белый"},Math.Max(0,Math.Min(2,o.Color)));
            var cmbPdfSize=Combo(pdf,"Размер файла",new[]{"наилучшее качество (600 dpi)","сбалансированный (300 dpi)","компактный (144 dpi)"},Math.Max(0,Math.Min(2,o.PdfSize)));
            if(!string.IsNullOrEmpty(o.LastPdf))Label(pdf,"Последний PDF: "+o.LastPdf);
            var cbCrop=Check(pdf,"Скрыть рамку обрезки",o.HideCrop);var cbScope=Check(pdf,"Скрыть области видимости",o.HideScope);
            var cbRef=Check(pdf,"Скрыть опорные плоскости",o.HideRefPlanes);var cbTags=Check(pdf,"Скрыть метки невыведенных видов",o.HideUnrefTags);
            var cbThin=Check(pdf,"Только тонкими линиями (временно толщина 1, затем откат)",o.ThinLines);
            var cbVector=Check(pdf,"Векторная обработка (кроме тонированных и прозрачных видов)",o.PdfVector);
            var cbPdfLinks=Check(pdf,"Не выводить связанные модели (временно, затем откат)",o.PdfNoLinks);
            Label(pdf,"«По размеру вида» — лист по границам вида в его масштабе. Объединение выбирается перед экспортом.");

            var dwg=new StackPanel();var setups=new List<string>{"<по умолчанию>"};
            try{if(doc!=null)setups.AddRange(BaseExportOptions.GetPredefinedSetupNames(doc));}catch{}
            int si=setups.IndexOf(o.DwgSetup);var cmbSetup=Combo(dwg,"Настройка экспорта",setups,Math.Max(0,si));
            var cmbDwgLinks=Combo(dwg,"Связанные модели",new[]{"в одном файле","внешними ссылками (отдельные DWG)","не выводить"},Math.Max(0,Math.Min(2,o.DwgLinks)));
            var cbPcp=Check(dwg,"Удалять созданные файлы .pcp",o.DeletePcp);
            var cbCompact=Check(dwg,"Компактный DWG: свойства по слою, сетки вместо ACIS-тел, без фона штриховок",o.DwgCompact);
            if(!string.IsNullOrEmpty(o.LastDwg))Label(dwg,"Последний комплект DWG (включая зависимости): "+o.LastDwg);
            Label(dwg,"Слои, цвета и шрифты — из настройки проекта. Каждый вид — отдельный файл.");
            var pages=new UIElement[]{d.Scroll(d.Panel(common)),d.Scroll(d.Panel(pdf)),d.Scroll(d.Panel(dwg))};
            nav.Changed+=i=>host.Content=pages[i];host.Content=pages[0];d.SetBody(root);d.SetActions("Сохранить",()=>true);
            if(d.ShowDialog()!=true)return Result.Cancelled;
                o.Folder = tbFolder.Text.Trim(); o.Mask = ExportNameMask.Storage(tbMask.Text.Trim()); o.OpenFolder = (cbOpen.IsChecked==true);
                o.AskFolder = (cbAsk.IsChecked==true);
                string paper = cmbPaper.SelectedItem as string ?? "Default";
                o.Paper = paper == "по размеру вида" ? "Default" : paper;
                o.Orientation = cmbOr.SelectedIndex; o.FitToPage = cmbZoom.SelectedIndex == 1; o.Color = cmbColor.SelectedIndex;
                o.HideCrop = (cbCrop.IsChecked==true); o.HideScope = (cbScope.IsChecked==true); o.HideRefPlanes = (cbRef.IsChecked==true); o.HideUnrefTags = (cbTags.IsChecked==true);
                o.DwgSetup = cmbSetup.SelectedIndex > 0 ? (string)cmbSetup.SelectedItem : "";
                o.ThinLines = (cbThin.IsChecked==true); o.DeletePcp = (cbPcp.IsChecked==true);
                o.PdfSize = cmbPdfSize.SelectedIndex; o.PdfVector = (cbVector.IsChecked==true); o.PdfNoLinks = (cbPdfLinks.IsChecked==true);
                o.DwgLinks = cmbDwgLinks.SelectedIndex; o.DwgCompact = (cbCompact.IsChecked==true);
                o.Save();

            return Result.Succeeded;
        }
    }
}
