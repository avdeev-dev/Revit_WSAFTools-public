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
    /// <summary>Правила автоизоляции — хранятся в модели (у всех, кто работает с файлом, одинаковые).</summary>
    public sealed class AutoInsRules
    {
        static readonly Guid SchemaGuid = new Guid("4D8E2B71-9C35-4A6F-B0E2-1F7C3A9D5E28");
        public List<AutoInsRule> Rules = new List<AutoInsRule>();
        public bool Fittings = true;      // также фитинги и арматура (по подключённой трубе)
        public bool Update = true;        // пересчитывать подтверждённую собственную изоляцию при изменениях
        public bool Valid => Rules.All(r => r.Valid);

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
                if (p.Length < 6)
                {
                    if (!string.IsNullOrWhiteSpace(l))
                        res.Rules.Add(new AutoInsRule { DMin = double.NaN, DMax = double.NaN });
                    continue;
                }
                res.Rules.Add(new AutoInsRule { System = p[0], PipeType = p[1], DMin = D(p[2], double.NaN), DMax = D(p[3], double.NaN), Insulation = p[4], ThickMm = D(p[5], double.NaN) });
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
                var added = new HashSet<ElementId>(data.GetAddedElementIds());
                void Process(ElementId id, bool update)
                {
                    var element = doc.GetElement(id);
                    if (element == null || update && !(element is Pipe)) return;
                    try { AutoInsulation.Session.Add(id, AutoInsulation.Apply(doc, element, rules, types, update)); }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (AutoInsRollbackException) { throw; }
                    catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        AutoInsulation.Session.Add(id, new AutoInsApplication(AutoInsStatus.Error, ex.Message));
                        CrashLog.Write(ex, "автоизоляция: элемент " + id.Value);
                    }
                }
                foreach (var id in added) Process(id, false);
                if (rules.Update)
                    foreach (var id in data.GetModifiedElementIds())
                        if (!added.Contains(id)) Process(id, true);
            }
            catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
            catch (AutoInsRollbackException) { throw; }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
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
        internal static readonly AutoInsReport Session = new AutoInsReport(); // DMU results are provisional until Revit commits user operation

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
            var d = new Dictionary<string, ElementId>(InsulationPolicy.Names);
            foreach (var group in InsulationData.InsulationTypes(doc).GroupBy(t => t.Name, InsulationPolicy.Names))
                if (group.Count() == 1) d[group.Key] = group.Single().Id;
            return d;
        }

        static ConnectorManager Connectors(Element e) => (e as FamilyInstance)?.MEPModel?.ConnectorManager;

        /// <summary>Наибольший круглый коннектор фитинга/арматуры, мм (прежняя формула).</summary>
        static double PartDiameterMm(Element e)
        {
            double d = 0;
            var cm = Connectors(e);
            if (cm == null) return 0;
            foreach (Connector c in cm.Connectors)
                if (ConnectorTopologySnapshot.Physical(c) && c.Shape == ConnectorProfileType.Round)
                    d = Math.Max(d, c.Radius * 2);
            return U.ToMm(d);
        }

        static List<Pipe> ConnectedPipes(Element e)
        {
            var result = new Dictionary<ElementId, Pipe>();
            var cm = Connectors(e);
            if (cm == null) return result.Values.ToList();
            foreach (Connector c in cm.Connectors)
            {
                if (!ConnectorTopologySnapshot.Physical(c) || !c.IsConnected) continue;
                foreach (Connector peer in c.AllRefs)
                    if (ConnectorTopologySnapshot.Physical(peer) && peer.Owner is Pipe p && c.IsConnectedTo(peer))
                        result[p.Id] = p;
            }
            return result.Values.OrderBy(p => p.Id.Value).ToList();
        }

        static string PipeTypeName(Document doc, Pipe pipe) => doc.GetElement(pipe.GetTypeId())?.Name ?? "";

        /// <summary>All writes are per-host subtransactions, also when invoked by IUpdater.
        /// Never delete insulation automatically; only positively owned and unedited insulation can be changed.</summary>
        internal static AutoInsApplication Apply(Document doc, Element el, AutoInsRules rules, Dictionary<string, ElementId> types, bool update)
        {
            if (el == null) return new AutoInsApplication(AutoInsStatus.Error, "Элемент не найден.");
            if (!rules.Valid) return new AutoInsApplication(AutoInsStatus.Invalid, "Неверные параметры сохранённых правил.");
            double dmm;
            var contexts = new List<(string system, string pipeType)>();
            var own = InsulationData.RuleAbbrevs(el,out bool unknownConnected);
            if (el is Pipe pipe)
            {
                string ptype = PipeTypeName(doc, pipe);
                foreach (var abbreviation in own.DefaultIfEmpty("")) contexts.Add((abbreviation, ptype));
                dmm = U.ToMm(pipe.Diameter);
            }
            else
            {
                if (!rules.Fittings || !(el is FamilyInstance)) return new AutoInsApplication(AutoInsStatus.NoRule);
                var cat = el.Category?.Id.Value ?? 0;
                if (cat != (long)BuiltInCategory.OST_PipeFitting && cat != (long)BuiltInCategory.OST_PipeAccessory)
                    return new AutoInsApplication(AutoInsStatus.NoRule);
                foreach (var host in ConnectedPipes(el))
                    foreach (var abbreviation in InsulationData.RuleAbbrevs(host).DefaultIfEmpty(""))
                        contexts.Add((abbreviation, PipeTypeName(doc, host)));
                // Don't guess a pipe type for an additional system not represented by a connected pipe.
                foreach (var abbreviation in own)
                    if (!contexts.Any(c => InsulationPolicy.Names.Equals(c.system, abbreviation)))
                        contexts.Add((abbreviation, ""));
                if (unknownConnected) contexts.Add(("", ""));
                if (contexts.Count == 0) contexts.Add(("", ""));
                dmm = PartDiameterMm(el);
            }
            var rule = InsulationPolicy.Resolve(rules.Rules, contexts, dmm, out bool conflict);
            if (conflict) return new AutoInsApplication(AutoInsStatus.Conflict,
                "Разные правила систем/типов подключённых труб: " + string.Join(", ", contexts.Select(c => c.system + "/" + c.pipeType).Distinct()));
            if (rule == null || rule.None) return new AutoInsApplication(AutoInsStatus.NoRule);
            if (!types.TryGetValue(rule.Insulation.Trim(), out var typeId))
                return new AutoInsApplication(AutoInsStatus.Invalid, "Тип изоляции отсутствует в модели: " + rule.Insulation);
            double thick = U.Mm(rule.ThickMm);

            var existing = new HashSet<ElementId>(InsulationLiningBase.GetInsulationIds(doc, el.Id));
            PipeInsulation previous = existing.Count == 1 ? doc.GetElement(existing.Single()) as PipeInsulation : null;
            if (existing.Count > 0 && existing.All(id => doc.GetElement(id) is PipeInsulation ins &&
                ins.GetTypeId() == typeId && InsulationPolicy.SameThickness(U.ToMm(ins.Thickness), rule.ThickMm)))
                return new AutoInsApplication(AutoInsStatus.Same);
            if (existing.Count > 0 && (!update || previous == null || !AutoInsOwnership.IsOwned(doc, el, previous)))
                return new AutoInsApplication(AutoInsStatus.Protected, "Существующая/изменённая вручную изоляция сохранена.");

            var priorType = previous?.GetTypeId();
            double priorThickness = previous == null ? 0 : U.ToMm(previous.Thickness);
            using (var item = new SubTransaction(doc))
            {
                if (item.Start() != TransactionStatus.Started)
                    return new AutoInsApplication(AutoInsStatus.Error, "Не удалось начать изменение изоляции.");
                try
                {
                    PipeInsulation result;
                    if (previous == null)
                    {
                        result = PipeInsulation.Create(doc, el.Id, typeId, thick);
                    }
                    else
                    {
                        var id = previous.Id;
                        if (previous.GetTypeId() != typeId)
                        {
                            var changed = previous.ChangeTypeId(typeId);
                            if (changed != ElementId.InvalidElementId) id = changed;
                        }
                        result = doc.GetElement(id) as PipeInsulation;
                        if (result != null && !InsulationPolicy.SameThickness(U.ToMm(result.Thickness), rule.ThickMm))
                            result.Thickness = thick;
                    }
                    if (result == null || result.GetTypeId() != typeId ||
                        !InsulationPolicy.SameThickness(U.ToMm(result.Thickness), rule.ThickMm))
                        throw new InvalidOperationException("Не подтверждены тип или толщина изоляции.");
                    AutoInsOwnership.Mark(doc, el, result);
                    var resultId = result.Id;
                    doc.Regenerate();
                    if (!new HashSet<ElementId> { resultId }.SetEquals(InsulationLiningBase.GetInsulationIds(doc, el.Id)) ||
                        !(doc.GetElement(resultId) is PipeInsulation verified) || verified.GetTypeId() != typeId ||
                        !InsulationPolicy.SameThickness(U.ToMm(verified.Thickness), rule.ThickMm) ||
                        !AutoInsOwnership.IsOwned(doc, el, verified))
                        throw new InvalidOperationException("Не подтверждён результат автоизоляции.");
                    if (item.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit не подтвердил автоизоляцию.");
                    return new AutoInsApplication(previous == null ? AutoInsStatus.Created : AutoInsStatus.Updated,
                        "", resultId, typeId, rule.ThickMm);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception ex)
                {
                    try
                    {
                        if (item.GetStatus() == TransactionStatus.Started && item.RollBack() != TransactionStatus.RolledBack)
                            throw new InvalidOperationException("Не удался откат автоизоляции.");
                        if (item.GetStatus() != TransactionStatus.RolledBack ||
                            !existing.SetEquals(InsulationLiningBase.GetInsulationIds(doc, el.Id)))
                            throw new InvalidOperationException("Не подтверждено восстановление изоляции.");
                        if (priorType != null && (!(doc.GetElement(existing.Single()) is PipeInsulation restored) ||
                            restored.GetTypeId() != priorType || !InsulationPolicy.SameThickness(U.ToMm(restored.Thickness), priorThickness) ||
                            !AutoInsOwnership.IsOwned(doc, el, restored)))
                            throw new InvalidOperationException("Не подтверждено восстановление прежнего типа/толщины.");
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception rollback) { throw new AutoInsRollbackException("Автоизоляция: состояние модели после ошибки не подтверждено.", rollback); }
                    if (ex is Autodesk.Revit.Exceptions.OperationCanceledException) throw;
                    return new AutoInsApplication(AutoInsStatus.Error, ex.Message);
                }
            }
        }

        /// <summary>Apply to existing uninsulated elements only. The batch is counted only after commit.</summary>
        internal static AutoInsReport ApplyToAll(Document doc, AutoInsRules rules)
        {
            var types = InsulationTypeIds(doc);
            var report = new AutoInsReport();
            var changed = new Dictionary<ElementId, AutoInsApplication>();
            var cats = new List<BuiltInCategory> { BuiltInCategory.OST_PipeCurves };
            if (rules.Fittings) { cats.Add(BuiltInCategory.OST_PipeFitting); cats.Add(BuiltInCategory.OST_PipeAccessory); }
            var ids = new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType().ToElementIds();
            using (var group = new TransactionGroup(doc, "Автоизоляция: трубы без изоляции"))
            {
                if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Не удалось начать автоизоляцию.");
                using (var t = new Transaction(doc, "Автоизоляция: трубы без изоляции"))
                {
                    if (t.Start() != TransactionStatus.Started) throw new InvalidOperationException("Не удалось начать транзакцию автоизоляции.");
                    var guard = ModelEditSafety.Attach(t);
                    foreach (var id in ids)
                    {
                        AutoInsApplication outcome;
                        try
                        {
                            outcome = Apply(doc, doc.GetElement(id), rules, types, false);
                        }
                        catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                        catch (AutoInsRollbackException) { throw; }
                        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { throw; }
                        catch (Exception ex) { outcome = new AutoInsApplication(AutoInsStatus.Error, ex.Message); }
                        if (outcome.Status == AutoInsStatus.Created) changed[id] = outcome;
                        report.Add(id, outcome);
                    }
                    if (t.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit отменил автоизоляцию. " + guard.Reason);
                }
                foreach (var pair in changed)
                {
                    var host = doc.GetElement(pair.Key);
                    var outcome = pair.Value;
                    if (host == null || !new HashSet<ElementId>{ outcome.Id }.SetEquals(InsulationLiningBase.GetInsulationIds(doc, pair.Key)) ||
                        !(doc.GetElement(outcome.Id) is PipeInsulation ins) || ins.GetTypeId() != outcome.Type ||
                        !InsulationPolicy.SameThickness(U.ToMm(ins.Thickness), outcome.ThicknessMm) || !AutoInsOwnership.IsOwned(doc, host, ins))
                        throw new InvalidOperationException("Итог автоизоляции не подтверждён: операция отменена.");
                }
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit не подтвердил автоизоляцию.");
            }
            return report;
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
