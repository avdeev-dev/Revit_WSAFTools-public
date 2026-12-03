using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace VKiPT.Utilities
{
    public class BoxCorrectOptions
    {
        public string Symbol = "";             // «Семейство : Тип» (обобщённая модель); пусто — любые обобщённые модели из выделенного
        public string PW = "Ширина", PH = "Высота", PD = "Глубина";
        public int Mode;                       // 0 — расширить один бокс (наибольший), остальные остаются внутри; 1 — все боксы до общего габарита
        public bool Znp = true;                // запас по ЗнП к суммарной длине стороны
        public double T1 = 300, T2 = 600, E1 = 50, E2 = 100, E3 = 150;
        public int Through;                    // ось прохода сквозь конструкцию (ЗнП к ней не добавляется): 0 — авто, 1 — глубина (стена), 2 — высота (плита)
        public double RoundMm;                 // округлять размеры вверх до, мм (0 — нет)
        public bool Tag = true;                // пометить расширенный бокс «объединён» (синий в подкраске)

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "box_correct.ini");

        public static BoxCorrectOptions Load()
        {
            var o = new BoxCorrectOptions();
            var op = OpeningOptions.Load();                       // имена параметров и семейство — как в расстановке, пока не заданы свои
            o.PW = op.PW; o.PH = op.PH; o.PD = op.PD; o.Symbol = op.Symbol;
            try
            {
                if (!File.Exists(FilePath)) return o;
                foreach (var l in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    var p = l.Split(new[] { '\t' }, 2);
                    if (p.Length < 2) continue;
                    var f = typeof(BoxCorrectOptions).GetField(p[0]);
                    if (f == null) continue;
                    if (f.FieldType == typeof(bool)) f.SetValue(o, p[1] == "1");
                    else if (f.FieldType == typeof(int) && int.TryParse(p[1], out int i)) f.SetValue(o, i);
                    else if (f.FieldType == typeof(double) && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) f.SetValue(o, d);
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
                foreach (var f in typeof(BoxCorrectOptions).GetFields())
                {
                    var v = f.GetValue(this);
                    sb.AppendLine(f.Name + "\t" + (v is bool b ? (b ? "1" : "0") : Convert.ToString(v, CultureInfo.InvariantCulture)?.Replace('\t', ' ')));
                }
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }

    /// <summary>
    /// «Корректировка боксов»: выбранные боксы → общий габарит от крайней точки одного бокса до крайней точки другого (по горизонтали,
    /// по вертикали и по глубине), плюс запас по ЗнП к сторонам отверстия. Вариант 1 — расширить один бокс (наибольший) до общего
    /// габарита, остальные остаются внутри нетронутыми; вариант 2 — все боксы до общего габарита.
    /// </summary>
    public static partial class OpeningService
    {
        static bool IsBoxOf(Element e, BoxCorrectOptions o) =>
            e is FamilyInstance fi && fi.Category != null && fi.Category.Id.Value == (long)BuiltInCategory.OST_GenericModel &&
            (string.IsNullOrWhiteSpace(o.Symbol) || fi.Symbol != null && fi.Symbol.FamilyName + " : " + fi.Symbol.Name == o.Symbol);

        sealed class BoxPick : ISelectionFilter
        {
            readonly BoxCorrectOptions _o;
            public BoxPick(BoxCorrectOptions o) { _o = o; }
            public bool AllowElement(Element e) => IsBoxOf(e, _o);
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        /// <summary>Боксы для корректировки: выделенные (заданного типа); если их меньше двух — выбор рамкой. null — отмена.</summary>
        public static List<FamilyInstance> PickBoxes(UIDocument uidoc, BoxCorrectOptions o)
        {
            var doc = uidoc.Document;
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => IsBoxOf(e, o)).Cast<FamilyInstance>().ToList();
            if (sel.Count >= 2) return sel;
            try
            {
                return uidoc.Selection.PickObjects(ObjectType.Element, new BoxPick(o),
                        "Выберите боксы" + (string.IsNullOrWhiteSpace(o.Symbol) ? "" : $" «{o.Symbol}»") + " и нажмите «Готово»")
                    .Select(r => doc.GetElement(r)).OfType<FamilyInstance>().ToList();
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return null; }
        }

        static double Znp(double len, BoxCorrectOptions o)
        {
            double mm = U.ToMm(len);
            return U.Mm(mm < o.T1 ? o.E1 : mm < o.T2 ? o.E2 : o.E3);
        }

        static bool SetLenParam(FamilyInstance fi, string name, double v)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var p = fi.LookupParameter(name.Trim());
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double) return false;
            try { return p.Set(v); } catch { return false; }
        }

        public static List<string> CorrectBoxes(Document doc, List<FamilyInstance> boxes, BoxCorrectOptions o, out ElementId mainId)
        {
            var log = new List<string>();
            mainId = ElementId.InvalidElementId;
            if (boxes == null || boxes.Count < 2) { log.Add("Выберите не меньше двух боксов."); return log; }

            // оси — по наибольшему боксу
            var vol = boxes.ToDictionary(b => b, b =>
            {
                var t = b.GetTotalTransform();
                XYZ x = new XYZ(t.BasisX.X, t.BasisX.Y, 0).Normalize(), y = XYZ.BasisZ.CrossProduct(x);
                return GeoDims(b, x, y, out _, out double w, out double d, out double h) ? w * d * h : 0;
            });
            var main = boxes.OrderByDescending(b => vol[b]).First();
            var T = main.GetTotalTransform();
            XYZ AU = new XYZ(T.BasisX.X, T.BasisX.Y, 0).Normalize(), AV = XYZ.BasisZ.CrossProduct(AU), AZ = XYZ.BasisZ;

            // общий габарит — по вершинам всех боксов
            var per = boxes.Select(b =>
            {
                var pts = Vertices(b);
                return (b, u0: pts.Min(p => Dot(p, AU)), u1: pts.Max(p => Dot(p, AU)), v0: pts.Min(p => Dot(p, AV)), v1: pts.Max(p => Dot(p, AV)),
                        z0: pts.Min(p => p.Z), z1: pts.Max(p => p.Z));
            }).ToList();
            double u0 = per.Min(x => x.u0), u1 = per.Max(x => x.u1), v0 = per.Min(x => x.v0), v1 = per.Max(x => x.v1), z0 = per.Min(x => x.z0), z1 = per.Max(x => x.z1);
            double Lu = u1 - u0, Lv = v1 - v0, Lz = z1 - z0;
            double rawU = Lu, rawV = Lv, rawZ = Lz;

            // ось прохода сквозь конструкцию: у всех боксов одинаковый размах (они все во всю толщину стены или плиты)
            int through = o.Through;
            if (through == 0)
            {
                double tol = U.Mm(5);
                bool sameV = per.All(x => Math.Abs(x.v0 - v0) < tol && Math.Abs(x.v1 - v1) < tol);
                bool sameZ = per.All(x => Math.Abs(x.z0 - z0) < tol && Math.Abs(x.z1 - z1) < tol);
                through = sameV && !sameZ ? 1 : sameZ && !sameV ? 2 : (Lv <= Lz ? 1 : 2);
            }
            if (o.Znp)
            {
                double eU = Znp(Lu, o); u0 -= eU / 2; u1 += eU / 2; Lu += eU;
                if (through == 1) { double eZ = Znp(Lz, o); z0 -= eZ / 2; z1 += eZ / 2; Lz += eZ; }
                else { double eV = Znp(Lv, o); v0 -= eV / 2; v1 += eV / 2; Lv += eV; }
            }
            if (o.RoundMm > 0)
            {
                double r = U.Mm(o.RoundMm);
                double Ru(double L) => Math.Ceiling(L / r - 1e-9) * r;
                double nu = Ru(Lu), nz = Ru(Lz), nv = Ru(Lv);
                if (through == 1) nv = Lv;          // толщину конструкции не округляем
                else nz = Lz;
                u0 -= (nu - Lu) / 2; Lu = nu; v0 -= (nv - Lv) / 2; Lv = nv; z0 -= (nz - Lz) / 2; Lz = nz;
            }
            XYZ target = AU * (u0 + Lu / 2) + AV * (v0 + Lv / 2) + AZ * (z0 + Lz / 2);

            var toFix = o.Mode == 0 ? new List<FamilyInstance> { main } : boxes;
            int fixedN = 0, noParam = 0;
            using (var tr = new Transaction(doc, "Корректировка боксов"))
            {
                tr.Start();
                FailureCleaner.Attach(tr);
                foreach (var b in toFix)
                {
                    try
                    {
                        // бокс повёрнут на 90° относительно главного — его ширина идёт по глубине главного
                        var bt = b.GetTotalTransform();
                        bool swap = Math.Abs(Dot(new XYZ(bt.BasisX.X, bt.BasisX.Y, 0).Normalize(), AU)) < 0.7;
                        bool ok = SetLenParam(b, o.PW, swap ? Lv : Lu) & SetLenParam(b, o.PD, swap ? Lu : Lv) & SetLenParam(b, o.PH, Lz);
                        if (!ok) { noParam++; continue; }
                        doc.Regenerate();
                        var pts = Vertices(b);
                        XYZ c = AU * ((pts.Min(p => Dot(p, AU)) + pts.Max(p => Dot(p, AU))) / 2) + AV * ((pts.Min(p => Dot(p, AV)) + pts.Max(p => Dot(p, AV))) / 2) +
                                AZ * ((pts.Min(p => p.Z) + pts.Max(p => p.Z)) / 2);
                        var delta = target - c;
                        if (delta.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, b.Id, delta);
                        if (o.Tag) SetTag(b, TagMerged);
                        fixedN++;
                    }
                    catch (Exception ex) { CrashLog.Write(ex, "корректировка боксов"); }
                }
                if (fixedN == 0) { tr.RollBack(); }
                else tr.Commit();
            }
            mainId = main.Id;
            string F(double v) => U.ToMm(v).ToString("0", CultureInfo.GetCultureInfo("ru-RU"));
            log.Add($"Боксов выбрано: {boxes.Count}. Общий габарит (Ш × Г × В): {F(rawU)} × {F(rawV)} × {F(rawZ)} мм" +
                    (o.Znp || o.RoundMm > 0 ? $" → с запасом: {F(Lu)} × {F(Lv)} × {F(Lz)} мм" : "") + ".");
            log.Add(o.Mode == 0 ? (fixedN > 0 ? "Расширен наибольший бокс, остальные остались внутри него." : "")
                                : $"Скорректировано боксов: {fixedN}.");
            if (noParam > 0) log.Add($"У {noParam} боксов не найдены параметры экземпляра «{o.PW}», «{o.PD}», «{o.PH}» — проверьте имена в настройках корректировки.");
            return log;
        }
    }
}
