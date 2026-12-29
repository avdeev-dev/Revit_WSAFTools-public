using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Графика для связи или категории на виде.</summary>
    public class VfGraphic
    {
        public bool Visible = true, Halftone, UseColor, Lines;
        public int Transparency;
        public byte R = 255, G = 0, B = 0;
        public string Pattern = "";

        public string Describe() =>
            !Visible ? "скрыто" :
            string.Join(", ", new[]
            {
                Halftone ? "полутон" : null, Transparency > 0 ? $"прозр. {Transparency}%" : null,
                UseColor ? $"цвет {R},{G},{B}" + (string.IsNullOrEmpty(Pattern) ? "" : $" «{Pattern}»") : null,
                UseColor && Lines ? "линии" : null
            }.Where(x => x != null)) is string s && s.Length > 0 ? s : "без изменений";

        public string Ser() => string.Join("\t", Visible ? "1" : "0", Halftone ? "1" : "0", Transparency.ToString(CultureInfo.InvariantCulture),
            UseColor ? "1" : "0", R.ToString(), G.ToString(), B.ToString(), (Pattern ?? "").Replace('\t', ' '), Lines ? "1" : "0");

        public static VfGraphic De(string[] p, int i)
        {
            var g = new VfGraphic();
            try
            {
                g.Visible = p[i] == "1"; g.Halftone = p[i + 1] == "1"; g.Transparency = int.Parse(p[i + 2], CultureInfo.InvariantCulture);
                g.UseColor = p[i + 3] == "1"; g.R = byte.Parse(p[i + 4]); g.G = byte.Parse(p[i + 5]); g.B = byte.Parse(p[i + 6]);
                g.Pattern = p[i + 7]; g.Lines = p.Length > i + 8 && p[i + 8] == "1";
            }
            catch { }
            return g;
        }

        public OverrideGraphicSettings Ogs(Document doc)
        {
            var o = new OverrideGraphicSettings();
            o.SetHalftone(Halftone);
            if (Transparency > 0) o.SetSurfaceTransparency(Math.Min(100, Transparency));
            if (UseColor)
            {
                var c = new Color(R, G, B);
                var pats = FilterGraphicsService.Patterns(doc);
                var pat = (string.IsNullOrEmpty(Pattern) ? null : pats.FirstOrDefault(x => !x.Solid && x.Name == Pattern)) ?? pats.FirstOrDefault(x => x.Solid);
                if (pat != null)
                {
                    o.SetSurfaceForegroundPatternId(pat.Id); o.SetSurfaceForegroundPatternColor(c); o.SetSurfaceForegroundPatternVisible(true);
                    o.SetCutForegroundPatternId(pat.Id); o.SetCutForegroundPatternColor(c); o.SetCutForegroundPatternVisible(true);
                }
                if (Lines) { o.SetProjectionLineColor(c); o.SetCutLineColor(c); }
            }
            return o;
        }
    }

    public class VfLinkRule { public string TypeName = "", Group = ""; public VfGraphic G = new VfGraphic(); }
    public class VfCatRule { public long CategoryId; public string CategoryName = ""; public VfGraphic G = new VfGraphic(); }

    /// <summary>Быстрая кнопка: набор настроек связей и категорий.</summary>
    public class VfPreset
    {
        public string Name = "";
        public List<VfLinkRule> Links = new List<VfLinkRule>();
        public List<VfCatRule> Cats = new List<VfCatRule>();
        public bool Empty => Links.Count == 0 && Cats.Count == 0;
        public string Describe() => Empty ? "не настроена" :
            string.Join("; ", Links.Select(l => $"{l.TypeName}: {l.G.Describe()}").Concat(Cats.Select(c => $"{c.CategoryName}: {c.G.Describe()}")));
    }

    public static class VfStore
    {
        public const int Count = 10;
        public const string PanelName = "Фильтры видов";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "view_presets.ini");

        public static VfPreset[] Load()
        {
            var res = Enumerable.Range(1, Count).Select(i => new VfPreset { Name = $"Настройка {i}" }).ToArray();
            try
            {
                if (!File.Exists(FilePath)) return res;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length < 3 || !int.TryParse(p[1], out int i) || i < 1 || i > Count) continue;
                    var pr = res[i - 1];
                    switch (p[0])
                    {
                        case "Name": if (p[2].Length > 0) pr.Name = p[2]; break;
                        case "PLink": if (p.Length >= 13) pr.Links.Add(new VfLinkRule { TypeName = p[2], Group = p[3], G = VfGraphic.De(p, 4) }); break;
                        case "PCat":
                            if (p.Length >= 13 && long.TryParse(p[2], out long cid))
                                pr.Cats.Add(new VfCatRule { CategoryId = cid, CategoryName = p[3], G = VfGraphic.De(p, 4) });
                            break;
                    }
                }
            }
            catch { }
            return res;
        }

        public static void Save(VfPreset[] presets)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string T(string x) => (x ?? "").Replace('\t', ' ');
                var sb = new StringBuilder();
                for (int i = 0; i < presets.Length; i++)
                {
                    var pr = presets[i];
                    sb.AppendLine($"Name\t{i + 1}\t{T(pr.Name)}");
                    foreach (var l in pr.Links) sb.AppendLine($"PLink\t{i + 1}\t{T(l.TypeName)}\t{T(l.Group)}\t{l.G.Ser()}");
                    foreach (var c in pr.Cats) sb.AppendLine($"PCat\t{i + 1}\t{c.CategoryId}\t{T(c.CategoryName)}\t{c.G.Ser()}");
                }
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>Сразу обновить подписи кнопок на ленте.</summary>
        public static void RenameRibbon(UIApplication app, VfPreset[] presets)
        {
            try
            {
                foreach (var panel in app.GetRibbonPanels(VersionInfo.Product))
                {
                    if (panel.Name != PanelName) continue;
                    foreach (var item in panel.GetItems())
                        for (int i = 0; i < presets.Length; i++)
                            if (item.Name == "VKiPT_VF" + (i + 1) && item is PushButton pb)
                            {
                                pb.ItemText = presets[i].Name;
                                try { pb.ToolTip = UiTips.Ribbon(pb.Name, $"Быстрая кнопка {i + 1}: {presets[i].Describe()}"); } catch { }
                            }
                }
            }
            catch { }
        }
    }

    public static class VfService
    {
        static List<LinkInfo> ResolveLinks(List<LinkInfo> all,VfLinkRule rule)
        {
            var found=all.Where(l=>l.TypeName==rule.TypeName).ToList();
            if(found.Count==0&&rule.Group.Length>0)found=all.Where(l=>l.Group==rule.Group).ToList();
            return found;
        }

        internal static List<string> Preview(Document doc,View v,List<VfLinkRule> links,List<VfCatRule> cats,LinkSettings ls)
        {
            VfScopeGuard.Require(doc,new[]{v});
            var all=LinkService.ReadLinks(doc,ls);
            var result=new List<string>{"Активный вид: «"+v.Name+"». Другие виды и шаблоны не изменяются автоматически."};
            foreach(var rule in links)
            {
                var found=ResolveLinks(all,rule);
                if(found.Count==0)result.Add($"Связь «{rule.TypeName}» не найдена; пропуск.");
                else foreach(var li in found)
                    result.Add($"«{li.TypeName}»: все {li.Instances.Count} экз. на этом виде; {rule.G.Describe()}."+
                        (li.TypeName!=rule.TypeName?" (подбор по разделу «"+rule.Group+"»).":""));
            }
            foreach(var c in cats)result.Add($"Категория «{c.CategoryName}»: {c.G.Describe()}; основная модель и связи «По основному виду».");
            if(v.ViewTemplateId!=ElementId.InvalidElementId)result.Add("Вид управляется шаблоном; заблокированные операции не должны менять шаблон.");
            return result;
        }

        /// <summary>Применить настройки связей и категорий к виду.</summary>
        public static List<string> Apply(Document doc, View v, List<VfLinkRule> links, List<VfCatRule> cats, LinkSettings ls)
        {
            VfScopeGuard.Require(doc,new[]{v});
            var log = new List<string>();
            var all = LinkService.ReadLinks(doc, ls);
            int ok = 0, fail = 0;
            using (var t = new Transaction(doc, "Фильтры видов: настройки"))
            {
                if(t.Start()!=TransactionStatus.Started)throw new InvalidOperationException("Не удалось начать изменение графики вида.");
                var guard=ModelEditSafety.Attach(t);
                foreach (var rule in links)
                {
                    // по имени связи; если в проекте такой нет — по разделу
                    var found=ResolveLinks(all,rule);
                    if (found.Count == 0) { log.Add($"Связь «{rule.TypeName}» не найдена."); continue; }
                    foreach (var li in found)
                        foreach (var inst in li.Instances)
                        {
                            try
                            {
                                if (!rule.G.Visible) { if (inst.CanBeHidden(v) && !inst.IsHidden(v)) v.HideElements(new List<ElementId> { inst.Id }); }
                                else
                                {
                                    if (inst.IsHidden(v)) v.UnhideElements(new List<ElementId> { inst.Id });
                                    v.SetElementOverrides(inst.Id, rule.G.Ogs(doc));
                                }
                                ok++;
                            }
                            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                            catch (Exception ex) { fail++; log.Add($"«{li.TypeName}»: {ex.Message}"); }
                        }
                }
                foreach (var c in cats)
                {
                    var id = new ElementId(c.CategoryId);
                    try
                    {
                        if (v.CanCategoryBeHidden(id)) v.SetCategoryHidden(id, !c.G.Visible);
                        if (c.G.Visible && v.IsCategoryOverridable(id)) v.SetCategoryOverrides(id, c.G.Ogs(doc));
                        ok++;
                        int host = 0;
                        try { host = new FilteredElementCollector(doc, v.Id).OfCategoryId(id).WhereElementIsNotElementType().GetElementCount(); } catch { }
                        if (host > 0) log.Add($"«{c.CategoryName}»: изменение затронуло и {host} эл. основной модели на виде.");
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                    catch (Exception ex) { fail++; log.Add($"«{c.CategoryName}»: {ex.Message}"); }
                }
                if(t.Commit()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit отменил изменение графики вида. "+guard.Reason);
            }
            if (cats.Count > 0)
            {
                // категории связей следуют за видом только в режиме «По основному виду»
                var other = all.Where(l => l.Instances.Any(i =>
                {
                    try
                    {
                        var m = v.GetLinkOverrides(i.Id)?.LinkVisibilityType ?? LinkVisibility.ByHostView;
                        if (m == LinkVisibility.ByHostView) m = v.GetLinkOverrides(l.Type.Id)?.LinkVisibilityType ?? LinkVisibility.ByHostView;
                        return m != LinkVisibility.ByHostView && !i.IsHidden(v);
                    }
                    catch { return false; }
                })).Select(l => l.TypeName).ToList();
                if (other.Count > 0)
                    log.Add("Категории не действуют на связи не в режиме «По основному виду»: " + string.Join(", ", other) + ".");
            }
            if (v.ViewTemplateId != ElementId.InvalidElementId && fail > 0)
                log.Add($"Вид управляется шаблоном «{doc.GetElement(v.ViewTemplateId)?.Name}» — часть настроек заблокирована.");
            log.Insert(0, $"Применено: {ok}" + (fail > 0 ? $", ошибок: {fail}" : "") + ".");
            return log;
        }
    }
}
