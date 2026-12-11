using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    /// <summary>Правило автоизоляции: система (сокращения через «;», пусто — любая) · тип трубы (пусто — любой) · диаметр от–до → изоляция и толщина.</summary>
    public sealed class AutoInsRule
    {
        public string System = "", PipeType = "", Insulation = "";
        public double DMin, DMax = 10000, ThickMm;
        public bool None => string.IsNullOrWhiteSpace(Insulation);

        public bool Matches(string sys, string ptype, double dmm)
        {
            if (!string.IsNullOrWhiteSpace(System))
            {
                var list = System.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim());
                if (!list.Any(x => string.Equals(x, (sys ?? "").Trim(), StringComparison.CurrentCultureIgnoreCase))) return false;
            }
            if (!string.IsNullOrWhiteSpace(PipeType) && !string.Equals(PipeType, ptype ?? "", StringComparison.CurrentCultureIgnoreCase)) return false;
            return dmm >= DMin - 0.01 && dmm <= DMax + 0.01;
        }
    }

    /// <summary>Правила автоизоляции — хранятся в модели (у всех, кто работает с файлом, одинаковые).</summary>
    public sealed class AutoInsRules
    {
        static readonly Guid SchemaGuid = new Guid("4D8E2B71-9C35-4A6F-B0E2-1F7C3A9D5E28");
        public List<AutoInsRule> Rules = new List<AutoInsRule>();
        public bool Fittings = true;      // также фитинги и арматура (по подключённой трубе)
        public bool Update = true;        // пересчитывать при смене диаметра, типа, системы

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("VKiPT_AutoInsulation");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("Data", typeof(string));
            return b.Finish();
        }

        static string Esc(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        static string F(double v) => v.ToString(CultureInfo.InvariantCulture);
        static double D(string s, double def) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append("v1\t").Append(Fittings ? 1 : 0).Append('\t').Append(Update ? 1 : 0).Append('\n');
            foreach (var r in Rules)
                sb.Append(Esc(r.System)).Append('\t').Append(Esc(r.PipeType)).Append('\t').Append(F(r.DMin)).Append('\t').Append(F(r.DMax))
                  .Append('\t').Append(Esc(r.Insulation)).Append('\t').Append(F(r.ThickMm)).Append('\n');
            return sb.ToString();
        }

        public static AutoInsRules Parse(string data)
        {
            var res = new AutoInsRules();
            var lines = (data ?? "").Split('\n');
            if (lines.Length == 0 || !lines[0].StartsWith("v1")) return res;
            var h = lines[0].Split('\t');
            if (h.Length >= 3) { res.Fittings = h[1] == "1"; res.Update = h[2] == "1"; }
            foreach (var l in lines.Skip(1))
            {
                var p = l.Split('\t');
                if (p.Length < 6) continue;
                res.Rules.Add(new AutoInsRule { System = p[0], PipeType = p[1], DMin = D(p[2], 0), DMax = D(p[3], 10000), Insulation = p[4], ThickMm = D(p[5], 0) });
            }
            return res;
        }

        public static AutoInsRules Load(Document doc)
        {
            try
            {
                var s = Schema.Lookup(SchemaGuid);
                if (s == null) return new AutoInsRules();
                foreach (DataStorage ds in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)))
                {
                    var e = ds.GetEntity(s);
                    if (e.IsValid()) return Parse(e.Get<string>("Data"));
                }
            }
            catch { }
            return new AutoInsRules();
        }

        /// <summary>Записать в модель (вызывать внутри транзакции).</summary>
        public void Save(Document doc)
        {
            var schema = GetSchema();
            DataStorage target = null;
            foreach (DataStorage ds in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)))
                if (ds.GetEntity(schema).IsValid()) { target = ds; break; }
            if (target == null) target = DataStorage.Create(doc);
            var e = new Entity(schema);
            e.Set("Data", Serialize());
            target.SetEntity(e);
        }

        public AutoInsRule Match(string sys, string ptype, double dmm) => Rules.FirstOrDefault(r => r.Matches(sys, ptype, dmm));
    }

    /// <summary>
    /// Автоизоляция: обработчик динамического обновления модели Revit. Срабатывает в той же операции, в которой проложена труба
    /// (или добавлен фитинг/арматура, или изменены диаметр, тип, система трубы), и добавляет/обновляет изоляцию по правилам модели.
    /// Обработчик необязательный: у коллег без плагина модель открывается без предупреждений. Ошибки не прерывают работу пользователя.
    /// </summary>
    public sealed class AutoInsulationUpdater : IUpdater
    {
        readonly UpdaterId _id;
        public AutoInsulationUpdater(UpdaterId id) { _id = id; }

        public void Execute(UpdaterData data)
        {
            try
            {
                if (!ExperimentalMode.Enabled || !AutoInsulation.Enabled) return;
                var doc = data.GetDocument();
                var rules = AutoInsRules.Load(doc);
                if (rules.Rules.Count == 0) return;
                var types = AutoInsulation.InsulationTypeIds(doc);
                foreach (var id in data.GetAddedElementIds())
                    try { var el = doc.GetElement(id); if (el != null) AutoInsulation.Added += AutoInsulation.Apply(doc, el, rules, types, false); } catch { }
                if (rules.Update)
                    foreach (var id in data.GetModifiedElementIds())
                        try { var el = doc.GetElement(id); if (el is Pipe) AutoInsulation.Added += AutoInsulation.Apply(doc, el, rules, types, true); } catch { }
            }
            catch (Exception ex) { CrashLog.Write(ex, "автоизоляция"); }
        }

        public UpdaterId GetUpdaterId() => _id;
        public ChangePriority GetChangePriority() => ChangePriority.MEPAccessoriesFittingsSegmentsWires;
        public string GetUpdaterName() => "ВКиПТ: автоизоляция";
        public string GetAdditionalInformation() => "Добавляет изоляцию на новые трубы по правилам плагина «ВКиПТ Утилиты» (необязательно для открытия модели).";
    }

    public static class AutoInsulation
    {
        static readonly Guid UpdaterGuid = new Guid("B6F3A2D9-7E41-4C58-8A0F-2D9E5C1B7A63");
        static string IniPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "autoinsulation.ini");
        public static int Added;          // сколько элементов получили изоляцию за сеанс

        /// <summary>Включена ли автоизоляция на этом компьютере (правила — в модели).</summary>
        public static bool Enabled
        {
            get { try { return File.Exists(IniPath) && File.ReadAllText(IniPath).Trim() == "1"; } catch { return false; } }
            set { try { Directory.CreateDirectory(Path.GetDirectoryName(IniPath)); File.WriteAllText(IniPath, value ? "1" : "0"); } catch { } }
        }

        /// <summary>Показать состояние на кнопке-переключателе (она в загрузчике).</summary>
        public static void UpdateButton()
        {
            try { (AppDomain.CurrentDomain.GetData("VKiPT.AutoInsButton") as Action<bool>)?.Invoke(Enabled); } catch { }
        }

        public static void Startup(UIApplication app)
        {
            if (ExperimentalMode.Enabled && Enabled) try { Register(app); } catch (Exception ex) { CrashLog.Write(ex, "автоизоляция: регистрация"); }
        }

        static UpdaterId Id(UIApplication app) => new UpdaterId(app.ActiveAddInId, UpdaterGuid);

        /// <summary>Зарегистрировать обработчик (прежний — после обновления ядра — снимается).</summary>
        public static void Register(UIApplication app)
        {
            if(!ExperimentalMode.Enabled) return;
            var id = Id(app);
            try { if (UpdaterRegistry.IsUpdaterRegistered(id)) UpdaterRegistry.UnregisterUpdater(id); } catch { }
            UpdaterRegistry.RegisterUpdater(new AutoInsulationUpdater(id), true);     // true — необязательный
            var pipes = new ElementCategoryFilter(BuiltInCategory.OST_PipeCurves);
            var parts = new ElementMulticategoryFilter(new List<BuiltInCategory> { BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory });
            UpdaterRegistry.AddTrigger(id, pipes, Element.GetChangeTypeElementAddition());
            UpdaterRegistry.AddTrigger(id, pipes, Element.GetChangeTypeParameter(new ElementId(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)));
            UpdaterRegistry.AddTrigger(id, pipes, Element.GetChangeTypeParameter(new ElementId(BuiltInParameter.ELEM_TYPE_PARAM)));
            UpdaterRegistry.AddTrigger(id, pipes, Element.GetChangeTypeParameter(new ElementId(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)));
            UpdaterRegistry.AddTrigger(id, parts, Element.GetChangeTypeElementAddition());
        }

        public static void Unregister(UIApplication app)
        {
            try { var id = Id(app); if (UpdaterRegistry.IsUpdaterRegistered(id)) UpdaterRegistry.UnregisterUpdater(id); } catch { }
        }

        public static bool IsRegistered(UIApplication app)
        {
            try { return UpdaterRegistry.IsUpdaterRegistered(Id(app)); } catch { return false; }
        }

        internal static Dictionary<string, ElementId> InsulationTypeIds(Document doc)
        {
            var d = new Dictionary<string, ElementId>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var t in InsulationData.InsulationTypes(doc)) if (!d.ContainsKey(t.Name)) d[t.Name] = t.Id;
            return d;
        }

        static string Abbrev(Element e) => e.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString()?.Trim() ?? "";

        static ConnectorManager Connectors(Element e) => (e as FamilyInstance)?.MEPModel?.ConnectorManager;

        /// <summary>Наибольший круглый коннектор фитинга/арматуры, мм.</summary>
        static double PartDiameterMm(Element e)
        {
            double d = 0;
            var cm = Connectors(e);
            if (cm == null) return 0;
            foreach (Connector c in cm.Connectors)
                try { if (c.Shape == ConnectorProfileType.Round) d = Math.Max(d, c.Radius * 2); } catch { }
            return U.ToMm(d);
        }

        static Pipe ConnectedPipe(Element e)
        {
            var cm = Connectors(e);
            if (cm == null) return null;
            foreach (Connector c in cm.Connectors)
                try { foreach (Connector r in c.AllRefs) if (r.Owner is Pipe p) return p; } catch { }
            return null;
        }

        /// <summary>Применить правила к элементу: 1 — изоляция добавлена или обновлена, 0 — нет. update — элемент изменён (не новый).</summary>
        internal static int Apply(Document doc, Element el, AutoInsRules rules, Dictionary<string, ElementId> types, bool update)
        {
            string sys, ptype;
            double dmm;
            if (el is Pipe pipe)
            {
                sys = Abbrev(pipe);
                ptype = doc.GetElement(pipe.GetTypeId())?.Name ?? "";
                dmm = U.ToMm(pipe.Diameter);
            }
            else
            {
                if (!rules.Fittings || !(el is FamilyInstance)) return 0;
                var cat = el.Category?.Id.Value ?? 0;
                if (cat != (long)BuiltInCategory.OST_PipeFitting && cat != (long)BuiltInCategory.OST_PipeAccessory) return 0;
                var host = ConnectedPipe(el);
                sys = Abbrev(el);
                if (sys.Length == 0 && host != null) sys = Abbrev(host);
                ptype = host != null ? doc.GetElement(host.GetTypeId())?.Name ?? "" : "";
                dmm = PartDiameterMm(el);
                if (dmm <= 0) return 0;
            }
            var rule = rules.Match(sys, ptype, dmm);
            if (rule == null || rule.None || rule.ThickMm <= 0) return 0;          // правила нет / «без изоляции» — не трогаем
            if (!types.TryGetValue(rule.Insulation.Trim(), out var typeId)) return 0;
            double thick = U.Mm(rule.ThickMm);

            var existing = InsulationLiningBase.GetInsulationIds(doc, el.Id);
            if (existing == null || existing.Count == 0)
            {
                PipeInsulation.Create(doc, el.Id, typeId, thick);
                return 1;
            }
            if (!update) return 0;                                                   // у нового элемента уже есть изоляция (Revit добавил сам)
            int n = 0;
            foreach (var iid in existing)
                if (doc.GetElement(iid) is PipeInsulation ins)
                {
                    bool changed = false;
                    if (ins.GetTypeId() != typeId) { ins.ChangeTypeId(typeId); changed = true; }
                    if (Math.Abs(ins.Thickness - thick) > 1e-6) { ins.Thickness = thick; changed = true; }
                    if (changed) n = 1;
                }
            return n;
        }

        /// <summary>Применить правила ко всем трубам (и фитингам/арматуре) модели без изоляции.</summary>
        public static int ApplyToAll(Document doc, AutoInsRules rules)
        {
            var types = InsulationTypeIds(doc);
            int n = 0;
            var cats = new List<BuiltInCategory> { BuiltInCategory.OST_PipeCurves };
            if (rules.Fittings) { cats.Add(BuiltInCategory.OST_PipeFitting); cats.Add(BuiltInCategory.OST_PipeAccessory); }
            using (var t = new Transaction(doc, "Автоизоляция: трубы без изоляции"))
            {
                t.Start();
                FailureCleaner.Attach(t);
                foreach (Element el in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType())
                {
                    try
                    {
                        var ex = InsulationLiningBase.GetInsulationIds(doc, el.Id);
                        if (ex != null && ex.Count > 0) continue;
                        n += Apply(doc, el, rules, types, false);
                    }
                    catch { }
                }
                t.Commit();
            }
            return n;
        }

        /// <summary>Номинальные диаметры типа трубы (по сегментам настроек трассировки), мм.</summary>
        public static List<double> PipeTypeSizes(Document doc, PipeType pt)
        {
            var res = new SortedSet<double>();
            try
            {
                var rpm = pt.RoutingPreferenceManager;
                int n = rpm.GetNumberOfRules(RoutingPreferenceRuleGroupType.Segments);
                for (int i = 0; i < n; i++)
                {
                    var rule = rpm.GetRule(RoutingPreferenceRuleGroupType.Segments, i);
                    if (doc.GetElement(rule.MEPPartId) is PipeSegment seg)
                        foreach (MEPSize sz in seg.GetSizes()) res.Add(Math.Round(U.ToMm(sz.NominalDiameter), 1));
                }
            }
            catch { }
            return res.ToList();
        }
    }
}
