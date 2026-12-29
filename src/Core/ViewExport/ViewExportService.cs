using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using VKiPT.Utilities.Documentation;

namespace VKiPT.Utilities
{
    public class ViewExportOptions
    {
        public string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VKiPT_Экспорт");
        public string Mask = "{view}";
        public bool OpenFolder = true;
        public bool AskFolder = true;             // перед выгрузкой — окно выбора папки назначения (окно проводника)
        // PDF
        public bool PdfCombine = true;
        internal string PdfCombinedName; // per invocation, never persisted by the public-field settings serializer
        public string Paper = "Default";          // имя значения ExportPaperFormat (Default — по размеру вида)
        public int Orientation;                   // 0 — авто, 1 — книжная, 2 — альбомная
        public bool FitToPage;                    // false — масштаб 100 %
        public int Color;                         // 0 — цветной, 1 — оттенки серого, 2 — чёрно-белый
        public bool HideCrop = true, HideScope = true, HideRefPlanes = true, HideUnrefTags = true;
        public bool ThinLines;                    // PDF только тонкими линиями (на время выгрузки — толщины = 1, затем откат)
        public bool DeletePcp = true;             // DWG: удалять файлы .pcp, созданные выгрузкой
        public List<string> Favorites = new List<string>();   // избранные папки PDF/DWG
        // DWG
        public string DwgSetup = "";              // настройка экспорта DWG проекта; пусто — по умолчанию
        // оптимизация размера
        public int PdfSize = 1;                   // 0 — наилучшее качество, 1 — сбалансированный (300 dpi), 2 — компактный (144 dpi)
        public bool PdfVector = true;             // векторная обработка (не растр) — обычно в разы меньше
        public bool PdfNoLinks;                   // не выводить связанные модели (на время выгрузки, затем откат)
        public int DwgLinks;                      // 0 — в одном файле, 1 — внешними ссылками (отдельные файлы), 2 — не выводить
        public bool DwgCompact = true;            // «по слою» вместо «по объекту», сетки вместо ACIS, без фона штриховок
        public string LastPdf = "", LastDwg = ""; // размер последней выгрузки — для сравнения в окне настроек

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "view_export.ini");

        public static ViewExportOptions Load()
        {
            var o = new ViewExportOptions();
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = l.Split(new[] { '\t' }, 2);
                    if (p.Length < 2) continue;
                    if (p[0] == "Fav") { if (p[1].Trim().Length > 0 && !o.Favorites.Contains(p[1].Trim())) o.Favorites.Add(p[1].Trim()); continue; }
                    var f = typeof(ViewExportOptions).GetField(p[0]);
                    if (f == null) continue;
                    if (f.FieldType == typeof(bool)) f.SetValue(o, p[1] == "1");
                    else if (f.FieldType == typeof(int) && int.TryParse(p[1], out int i)) f.SetValue(o, i);
                    else if (f.FieldType == typeof(string)) f.SetValue(o, p[1]);
                }
            }
            catch { }
            return o;
        }

        public void Save()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var fav in Favorites.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct()) sb.AppendLine("Fav\t" + fav.Trim());
                foreach (var f in typeof(ViewExportOptions).GetFields())
                {
                    if (f.FieldType == typeof(List<string>)) continue;
                    var v = f.GetValue(this);
                    sb.AppendLine(f.Name + "\t" + (v is bool b ? (b ? "1" : "0") : Convert.ToString(v, CultureInfo.InvariantCulture)?.Replace('\t', ' ')));
                }
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>Экспорт вида (или выделенных в диспетчере проекта видов) в PDF и DWG — без размещения на листе.</summary>
    public static class ViewExportService
    {
        /// <summary>Виды для экспорта: выделенные в диспетчере проекта, иначе — активный.</summary>
        public static List<View> TargetViews(UIDocument uidoc)
        {
            var doc = uidoc.Document;
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<View>().ToList();
            // Explicitly selected, but unprintable views must not fall back to another view.
            if (sel.Count > 0) return sel.All(v=>!v.IsTemplate&&v.CanBePrinted)?sel:new List<View>();
            var a = uidoc.ActiveGraphicalView;
            return a != null && !a.IsTemplate && a.CanBePrinted ? new List<View> { a } : new List<View>();
        }

        public static string FileName(Document doc, View v, string mask)
        {
            string n = (string.IsNullOrWhiteSpace(mask) ? "{view}" : mask)
                .Replace("{view}", v.Name).Replace("{project}", doc.Title)
                .Replace("{scale}", v.Scale > 0 ? "1-" + v.Scale : "")
                .Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd")).Replace("{time}", DateTime.Now.ToString("HH-mm"));
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            n = n.Trim(' ', '.', '_');
            if(n.Length>120)n=n.Substring(0,120).TrimEnd(' ','.');
            if(System.Text.RegularExpressions.Regex.IsMatch(n,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))n="_"+(n.Length>119?n.Substring(0,119):n);
            return n.Length > 0 ? n : "Вид";
        }

        static string ExportDirectory(string folder,string kind)
        {
            string path=Path.Combine(folder,kind+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss",CultureInfo.InvariantCulture)+"_"+Guid.NewGuid().ToString("N").Substring(0,8));
            Directory.CreateDirectory(path);return path;
        }

        static bool Produced(string path)=>File.Exists(path)&&new FileInfo(path).Length>0;

        /// <summary>Установить свойство по имени (значение — имя элемента перечисления или bool): имена свойств экспорта различаются по версиям.</summary>
        static void Set(object target, string prop, object value)
        {
            try
            {
                var p = target.GetType().GetProperty(prop);
                if (p == null || !p.CanWrite) return;
                if (p.PropertyType.IsEnum && value is string s) p.SetValue(target, Enum.Parse(p.PropertyType, s), null);
                else p.SetValue(target, value, null);
            }
            catch { }
        }

        public static string[] PaperFormats()
        {
            try
            {
                var t = typeof(Document).Assembly.GetType("Autodesk.Revit.DB.ExportPaperFormat");
                return t == null ? new[] { "Default" } : Enum.GetNames(t);
            }
            catch { return new[] { "Default" }; }
        }

        public static string DefaultPdfName(Document doc,IList<View> views,ViewExportOptions o)
            => PdfOutputNames.Generated(FileName(doc,views[0],o.Mask),views.Count);

        // Keep the older public entry point for callers; new commands report every file.
        public static string ExportPdf(Document doc,List<View> views,ViewExportOptions o)
            => ExportPdfFiles(doc,views,o).FirstOrDefault();

        public static List<string> ExportPdfFiles(Document doc,List<View> views,ViewExportOptions o)
        {
            if(views==null||views.Count==0)return new List<string>();
            string combinedName=null;
            if(o.PdfCombine&&!PdfOutputNames.TryCombinedName(o.PdfCombinedName??DefaultPdfName(doc,views,o),out combinedName))
                throw new ArgumentException("Недопустимое имя PDF.");
            Directory.CreateDirectory(o.Folder);
            string stage=ExportDirectory(o.Folder,"PDF");
            var opt = new PDFExportOptions { Combine = true };
            // Single-view export with Combine=true is intentional: it preserves the
            // existing filename mask for separate files without Revit auto-naming.
            Set(opt, "PaperFormat", string.IsNullOrWhiteSpace(o.Paper) ? "Default" : o.Paper);
            Set(opt, "PaperOrientation", o.Orientation == 1 ? "Portrait" : o.Orientation == 2 ? "Landscape" : "Auto");
            Set(opt, "ZoomType", o.FitToPage ? "FitToPage" : "Zoom");
            if (!o.FitToPage) Set(opt, "ZoomPercentage", 100);
            Set(opt, "PaperPlacement", "Center");
            Set(opt, "ColorDepth", o.Color == 1 ? "GrayScale" : o.Color == 2 ? "BlackLine" : "Color");
            Set(opt, "HideCropBoundaries", o.HideCrop);
            Set(opt, "HideScopeBoxes", o.HideScope);
            Set(opt, "HideReferencePlane", o.HideRefPlanes);
            Set(opt, "HideUnreferencedViewTags", o.HideUnrefTags);
            // размер файла: векторная обработка и разрешение растра (имена свойств — по версии Revit; нет свойства — не применяется)
            Set(opt, "AlwaysUseRaster", !o.PdfVector);
            if (o.PdfSize == 1) { Set(opt, "RasterQuality", "Medium"); Set(opt, "ExportQuality", "DPI300"); }
            else if (o.PdfSize == 2) { Set(opt, "RasterQuality", "Low"); Set(opt, "ExportQuality", "DPI144"); }
            else { Set(opt, "RasterQuality", "High"); Set(opt, "ExportQuality", "DPI600"); }
            var jobs=new List<KeyValuePair<string,List<ElementId>>>();
            if(o.PdfCombine)jobs.Add(new KeyValuePair<string,List<ElementId>>(combinedName,views.Select(v=>v.Id).ToList()));
            else
            {
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var v in views)
                {
                    var name=DocumentationSafety.UniqueName(FileName(doc,v,o.Mask),n=>names.Contains(n));
                    names.Add(name);
                    jobs.Add(new KeyValuePair<string,List<ElementId>>(name,new List<ElementId>{v.Id}));
                }
            }
            Action change = null;
            if (o.ThinLines || o.PdfNoLinks)
                change = () => { if (o.ThinLines) ThinAll(doc, views); if (o.PdfNoLinks) HideLinks(doc, views); };
            try
            {
                WithTemp(doc,"Экспорт PDF",change,()=>
                {
                    foreach(var job in jobs)
                    {
                        opt.FileName=job.Key;
                        if(!doc.Export(stage,job.Value,opt)||!Produced(Path.Combine(stage,job.Key+".pdf")))
                            throw new InvalidOperationException("Revit не выгрузил PDF: "+job.Key);
                    }
                    return true;
                });
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch(Exception ex){throw new InvalidOperationException("Экспорт PDF не завершён. Промежуточные файлы: "+stage+"\n"+ex.Message,ex);}
            var paths=new List<string>();
            try
            {
                foreach(var job in jobs)
                {
                    string path=Path.Combine(o.Folder,DocumentationSafety.UniqueName(job.Key,n=>File.Exists(Path.Combine(o.Folder,n+".pdf"))||Directory.Exists(Path.Combine(o.Folder,n+".pdf")))+".pdf");
                    File.Move(Path.Combine(stage,job.Key+".pdf"),path); // never overwrite
                    paths.Add(path);
                }
            }
            catch(Exception ex){throw new InvalidOperationException("Сохранено PDF: "+paths.Count+" из "+jobs.Count+". Остальные файлы: "+stage+"\n"+ex.Message,ex);}
            if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);
            o.LastPdf=SizeText(paths);o.Save();
            return paths;
        }

        /// <summary>Выполнить экспорт с временными изменениями модели (в группе транзакций, затем откат — модель и история отмены не меняются).</summary>
        static T WithTemp<T>(Document doc, string name, Action change, Func<T> export)
        {
            if (change == null) return export();
            using (var tg = new TransactionGroup(doc, name))
            {
                if(tg.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать временное изменение.");
                try
                {
                using (var t = new Transaction(doc, name + " (временно)"))
                {
                    if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать временную транзакцию.");
                    var guard=ModelEditSafety.Attach(t);
                    change();
                    if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Не удалось применить временные настройки экспорта. "+guard.Reason);
                }
                return export();
                }
                finally
                {
                    var status=tg.GetStatus();
                    if(status==TransactionStatus.Started)status=tg.RollBack();
                    if(status!=TransactionStatus.RolledBack)throw new InvalidOperationException("Revit не подтвердил восстановление модели после экспорта.");
                }
            }
        }

        /// <summary>Временно скрыть экземпляры связей на выгружаемых видах (связанные модели — основной вес PDF и DWG).</summary>
        static void HideLinks(Document doc, List<View> views)
        {
            var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Where(link=>link.GetLinkDocument()!=null).ToList();
            if (links.Count == 0) return;
            var graphical=new Dictionary<ElementId,View>();
            void RequireHostOnlySchedule(ViewSchedule schedule)
            {
                if(schedule==null||schedule.Definition.IncludeLinkedFiles)
                    throw new InvalidOperationException("Спецификация включает или может включать данные связей. Экспорт без связей отменён; выберите другие виды или разрешите вывод связей.");
            }
            foreach(var input in views)
            {
                if(input is ViewSheet sheet)
                {
                    // A sheet displays its viewport views; hiding only on the sheet
                    // would not suppress linked geometry within those viewports.
                    foreach(var id in sheet.GetAllViewports())
                    {
                        if(!(doc.GetElement(id) is Viewport vp)||!(doc.GetElement(vp.ViewId) is View view))
                            throw new InvalidOperationException("Не удалось определить видовой экран листа для скрытия связей.");
                        graphical[view.Id]=view;
                    }
                    // Schedules on a sheet may contain linked data, not graphics.
                    // Do not claim that such data are removed by view visibility.
                    foreach(var schedule in new FilteredElementCollector(doc).OwnedByView(sheet.Id).OfClass(typeof(ScheduleSheetInstance))
                        .Cast<ScheduleSheetInstance>().Where(x=>!x.IsTitleblockRevisionSchedule))
                        RequireHostOnlySchedule(doc.GetElement(schedule.ScheduleId) as ViewSchedule);
                }
                else
                {
                    if(input is ViewSchedule schedule){RequireHostOnlySchedule(schedule);continue;}
                    if(input.ViewType==ViewType.PanelSchedule)
                        throw new InvalidOperationException("Не удалось гарантировать исключение связанных данных из спецификации панели.");
                    graphical[input.Id]=input;
                }
            }
            var check=new List<(View view,List<ElementId> ids)>();
            var linkCategory=new ElementId(BuiltInCategory.OST_RvtLinks);
            foreach(var view in graphical.Values)
            {
                if(!view.IsValidObject||view.IsTemplate)throw new InvalidOperationException("Вид экспорта изменился.");
                if(view.ViewType==ViewType.Legend||view.ViewType==ViewType.DraftingView)continue;
                if(view.GetCategoryHidden(linkCategory))continue;
                var needed=links.Where(link=>!link.IsHidden(view)).Select(link=>link.Id).ToList();
                if(needed.Any(id=>!doc.GetElement(id).CanBeHidden(view)))
                    throw new InvalidOperationException("Не удалось скрыть все связи на виде «"+view.Name+"». Экспорт без связей отменён; настройки модели сохраняются.");
                if(needed.Count>0){view.HideElements(needed);check.Add((view,needed));}
            }
            doc.Regenerate();
            foreach(var entry in check)
                if(entry.ids.Any(id=>!doc.GetElement(id).IsHidden(entry.view)))
                    throw new InvalidOperationException("Revit не подтвердил скрытие всех связей на виде «"+entry.view.Name+"».");
        }

        public static string SizeText(IEnumerable<string> files)
        {
            long b = 0;
            foreach (var f in files) try { b += new FileInfo(f).Length; } catch { }
            return b >= 1024 * 1024 ? (b / 1048576.0).ToString("0.0", CultureInfo.GetCultureInfo("ru-RU")) + " МБ"
                                    : (b / 1024.0).ToString("0", CultureInfo.GetCultureInfo("ru-RU")) + " КБ";
        }

        /// <summary>Временно: толщина линий 1 у всех стилей объектов и линий (с подкатегориями) и у переопределений выгружаемых видов.</summary>
        static void ThinAll(Document doc, List<View> views)
        {
            void Cat(Category c)
            {
                try { if (c.GetLineWeight(GraphicsStyleType.Projection).HasValue) c.SetLineWeight(1, GraphicsStyleType.Projection); } catch { }
                try { if (c.GetLineWeight(GraphicsStyleType.Cut).HasValue) c.SetLineWeight(1, GraphicsStyleType.Cut); } catch { }
            }
            foreach (Category c in doc.Settings.Categories)
            {
                if (c == null) continue;
                Cat(c);
                foreach (Category sc in c.SubCategories) Cat(sc);
            }
            OverrideGraphicSettings Thin(OverrideGraphicSettings g)
            {
                if (g.ProjectionLineWeight > 0) g.SetProjectionLineWeight(1);
                if (g.CutLineWeight > 0) g.SetCutLineWeight(1);
                return g;
            }
            foreach (var v in views)
            {
                try { foreach (var fid in v.GetFilters()) try { v.SetFilterOverrides(fid, Thin(v.GetFilterOverrides(fid))); } catch { } } catch { }
                foreach (Category c in doc.Settings.Categories)
                    try { var g = v.GetCategoryOverrides(c.Id); if (g.ProjectionLineWeight > 0 || g.CutLineWeight > 0) v.SetCategoryOverrides(c.Id, Thin(g)); } catch { }
            }
        }

        public static List<string> ExportDwg(Document doc, List<View> views, ViewExportOptions o, List<string> problems)
        {
            Directory.CreateDirectory(o.Folder);
            DWGExportOptions opt = null;
            if (!string.IsNullOrWhiteSpace(o.DwgSetup))
                try { opt = DWGExportOptions.GetPredefinedOptions(doc, o.DwgSetup); } catch { }
            if (opt == null) opt = new DWGExportOptions();
            // связанные модели: в одном файле или внешними ссылками (отдельные DWG связей — основной файл в разы меньше)
            try { opt.MergedViews = o.DwgLinks != 1; } catch { }
            if (o.DwgCompact)
            {
                Set(opt, "PropOverrides", "ByLayer");                 // свойства по слою, а не у каждого объекта
                Set(opt, "ExportOfSolids", "Polymesh");               // 3D: сетки вместо ACIS-тел
                Set(opt, "UseHatchBackgroundColor", false);           // без заливки фона штриховок
                Set(opt, "HideScopeBox", true); Set(opt, "HideReferencePlane", true); Set(opt, "HideUnreferenceViewTags", true);
            }
            var res = new List<string>();
            var published=new List<string>();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = views.Where(v => v.ViewType != ViewType.Schedule && v.ViewType != ViewType.PanelSchedule).ToList();
            var pending=new List<(string caption,string stage,string name)>();
            var recovery=new List<string>();
            try
            {
                WithTemp<bool>(doc, "Экспорт DWG", o.DwgLinks == 2 ? (Action)(() => HideLinks(doc, targets)) : null, () =>
                {
                    foreach (var v in views)
                    {
                        if (v.ViewType == ViewType.Schedule || v.ViewType == ViewType.PanelSchedule) { problems.Add($"«{v.Name}»: спецификацию в DWG не выгрузить."); continue; }
                        string name=DocumentationSafety.UniqueName(FileName(doc,v,o.Mask),n=>names.Contains(n)||
                            File.Exists(Path.Combine(o.Folder,n+".dwg"))||Directory.Exists(Path.Combine(o.Folder,n+".dwg")));
                        names.Add(name);
                        string stage=ExportDirectory(o.Folder,"WFAS_DWG_временно");recovery.Add(stage);
                        try
                        {
                            string target=Path.Combine(stage,name+".dwg");
                            if(!doc.Export(stage,name,new List<ElementId>{v.Id},opt)||!Produced(target))
                                throw new InvalidOperationException("Revit не выгрузил вид.");
                            if(o.DeletePcp)
                                foreach(var pcp in Directory.GetFiles(stage,"*.pcp"))File.Delete(pcp);
                            pending.Add((v.Name,stage,name));
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                        catch (Exception error) { problems.Add($"«{v.Name}»: {error.Message}. Промежуточные файлы (если созданы): {stage}"); }
                        finally
                        {
                            try{if(Directory.Exists(stage)&&!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);}catch{}
                        }
                    }
                    return true;
                });
            }
            catch(Autodesk.Revit.Exceptions.RegenerationFailedException){throw;}
            catch(Autodesk.Revit.Exceptions.OperationCanceledException){throw;}
            catch(Exception ex){throw new InvalidOperationException("DWG не опубликованы. "+ex.Message+" Промежуточные папки: "+string.Join("; ",recovery),ex);}
            // No files become visible at their final destination until temporary
            // model changes were rolled back successfully. Preserve exact xref names.
            foreach(var job in pending)
            {
                string stage=job.stage,name=job.name;
                try
                {
                    var members=Directory.GetFiles(stage).Select(Path.GetFileName).ToArray();
                    DwgOutputFiles.PublishFlat(stage,o.Folder);
                    published.AddRange(members.Select(member=>Path.Combine(o.Folder,member)));
                    res.Add(Path.Combine(o.Folder,name+".dwg"));
                }
                catch(Exception error){problems.Add($"«{job.caption}»: {error.Message}. Промежуточные файлы (если созданы): {stage}");}
                finally{try{if(Directory.Exists(stage)&&!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage);}catch{}}
            }
            if (res.Count > 0) { o.LastDwg = SizeText(published); o.Save(); }
            return res;
        }

        public static void OpenFolder(string file)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + file + "\""); } catch { }
        }
    }
}
