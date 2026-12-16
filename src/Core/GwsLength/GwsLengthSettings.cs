using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities.GwsLength
{
    internal enum FixtureKind { Washbasin, Sink, Bath, ShowerTray, Other }

    internal sealed class GwsFamilyRule
    {
        public string FamilyName;
        public bool Enabled;
        public FixtureKind Kind;
        public double DropMm;
    }

    internal sealed class GwsLengthSettings
    {
        public double SearchRadiusMm = 12000;
        public double MaxRouteLengthMm = 12000;
        public double ShaftConnectionMm = 1600;
        public bool UseShaftInitialDrop = false;
        public double ShaftRiseStartMm = 800;
        public double SlabClearanceMm = 50;
        public double ObstacleClearanceMm = 100;
        public double GridStepMm = 100;
        public double WashbasinDropMm = 800;
        public double SinkDropMm = 850;
        public double BathDropMm = 600;
        public double ShowerTrayDropMm = 400;
        public double RoomProbeMm = 300;
        public double FloorProbeAboveMm = 500;
        public double FloorSearchDepthMm = 6000;
        public double SlabSearchHeightMm = 10000;
        public bool DrawAllRoutes;
        public bool ShowCompliantRoutes = true;
        public bool UseWalls = true;
        public bool UseStructuralColumns = true;
        public bool UseColumns = true;
        public bool UseGenericModels = true;
        public bool UseSlabsAsObstacles = true;
        public string ConcreteKeywords = "бетон;железобетон;concrete;reinforced concrete";
        public List<string> ArSourceKeys = new List<string>();
        public List<string> KrSourceKeys = new List<string>();
        public List<GwsFamilyRule> Families = new List<GwsFamilyRule>();

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "GwsLength");

        static string ModelIdentity(Document doc)
        {
            string identity = "";
            try
            {
                if (doc.IsWorkshared)
                    identity = ModelPathUtils.ConvertModelPathToUserVisiblePath(doc.GetWorksharingCentralModelPath());
            }
            catch { }
            if (string.IsNullOrWhiteSpace(identity)) identity = doc.PathName;
            if (string.IsNullOrWhiteSpace(identity))
            {
                try { identity = doc.ProjectInformation?.UniqueId ?? ""; } catch { }
                if (string.IsNullOrWhiteSpace(identity)) identity = doc.Title;
            }
            return identity ?? "unsaved";
        }

        static string FilePath(Document doc)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(ModelIdentity(doc)));
                string key = BitConverter.ToString(bytes).Replace("-", "").Substring(0, 24);
                return Path.Combine(Folder, key + ".ini");
            }
        }

        public static GwsLengthSettings Load(Document doc)
        {
            var s = new GwsLengthSettings();
            try
            {
                string path = FilePath(doc);
                if (!File.Exists(path)) return s;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] p = line.Split('\t');
                    if (p.Length < 2) continue;
                    string value = p[1];
                    double number;
                    bool boolean;
                    switch (p[0])
                    {
                        case "SearchRadiusMm": if (TryDouble(value, out number)) s.SearchRadiusMm = number; break;
                        case "MaxRouteLengthMm": if (TryDouble(value, out number)) s.MaxRouteLengthMm = number; break;
                        case "ShaftConnectionMm": if (TryDouble(value, out number)) s.ShaftConnectionMm = number; break;
                        case "UseShaftInitialDrop": if (bool.TryParse(value, out boolean)) s.UseShaftInitialDrop = boolean; break;
                        // 4.8.14 stored a drop distance, not an absolute start height.
                        // Ignore the old key; the new independent height defaults to 800 mm.
                        case "ShaftRiseStartMm": if (TryDouble(value, out number)) s.ShaftRiseStartMm = number; break;
                        case "SlabClearanceMm": if (TryDouble(value, out number)) s.SlabClearanceMm = number; break;
                        case "ObstacleClearanceMm": if (TryDouble(value, out number)) s.ObstacleClearanceMm = number; break;
                        case "GridStepMm": if (TryDouble(value, out number)) s.GridStepMm = number; break;
                        case "WashbasinDropMm": if (TryDouble(value, out number)) s.WashbasinDropMm = number; break;
                        case "SinkDropMm": if (TryDouble(value, out number)) s.SinkDropMm = number; break;
                        case "BathDropMm": if (TryDouble(value, out number)) s.BathDropMm = number; break;
                        case "ShowerTrayDropMm": if (TryDouble(value, out number)) s.ShowerTrayDropMm = number; break;
                        case "RoomProbeMm": if (TryDouble(value, out number)) s.RoomProbeMm = number; break;
                        case "FloorProbeAboveMm": if (TryDouble(value, out number)) s.FloorProbeAboveMm = number; break;
                        case "FloorSearchDepthMm": if (TryDouble(value, out number)) s.FloorSearchDepthMm = number; break;
                        case "SlabSearchHeightMm": if (TryDouble(value, out number)) s.SlabSearchHeightMm = number; break;
                        case "DrawAllAssignedRoutes": if (bool.TryParse(value, out boolean)) s.DrawAllRoutes = boolean; break;
                        case "ShowCompliantRoutes": if (bool.TryParse(value,out boolean)) s.ShowCompliantRoutes=boolean; break;
                        case "UseWalls": if (bool.TryParse(value, out boolean)) s.UseWalls = boolean; break;
                        case "UseStructuralColumns": if (bool.TryParse(value, out boolean)) s.UseStructuralColumns = boolean; break;
                        case "UseColumns": if (bool.TryParse(value, out boolean)) s.UseColumns = boolean; break;
                        case "UseGenericModels": if (bool.TryParse(value, out boolean)) s.UseGenericModels = boolean; break;
                        case "UseSlabsAsObstacles": if (bool.TryParse(value, out boolean)) s.UseSlabsAsObstacles = boolean; break;
                        case "ConcreteKeywords": s.ConcreteKeywords = Decode(value); break;
                        case "AR": s.ArSourceKeys.Add(Decode(value)); break;
                        case "KR": s.KrSourceKeys.Add(Decode(value)); break;
                        case "Family":
                            if (p.Length >= 5 && TryDouble(p[4], out number) &&
                                Enum.TryParse(p[2], true, out FixtureKind kind) && bool.TryParse(p[3], out boolean))
                                s.Families.Add(new GwsFamilyRule { FamilyName = Decode(p[1]), Kind = kind, Enabled = boolean, DropMm = number });
                            break;
                    }
                }
            }
            catch { /* при повреждении настроек используются безопасные значения по умолчанию */ }
            s.Normalize();
            return s;
        }

        public void Save(Document doc)
        {
            Normalize();
            try
            {
                Directory.CreateDirectory(Folder);
                var lines = new List<string>
                {
                    "SearchRadiusMm\t" + SearchRadiusMm.ToString(Inv),
                    "MaxRouteLengthMm\t" + MaxRouteLengthMm.ToString(Inv),
                    "ShaftConnectionMm\t" + ShaftConnectionMm.ToString(Inv),
                    "UseShaftInitialDrop\t" + UseShaftInitialDrop,
                    "ShaftRiseStartMm\t" + ShaftRiseStartMm.ToString(Inv),
                    "SlabClearanceMm\t" + SlabClearanceMm.ToString(Inv),
                    "ObstacleClearanceMm\t" + ObstacleClearanceMm.ToString(Inv),
                    "GridStepMm\t" + GridStepMm.ToString(Inv),
                    "WashbasinDropMm\t" + WashbasinDropMm.ToString(Inv),
                    "SinkDropMm\t" + SinkDropMm.ToString(Inv),
                    "BathDropMm\t" + BathDropMm.ToString(Inv),
                    "ShowerTrayDropMm\t" + ShowerTrayDropMm.ToString(Inv),
                    "RoomProbeMm\t" + RoomProbeMm.ToString(Inv),
                    "FloorProbeAboveMm\t" + FloorProbeAboveMm.ToString(Inv),
                    "FloorSearchDepthMm\t" + FloorSearchDepthMm.ToString(Inv),
                    "SlabSearchHeightMm\t" + SlabSearchHeightMm.ToString(Inv),
                    "DrawAllAssignedRoutes\t" + DrawAllRoutes,
                    "ShowCompliantRoutes\t" + ShowCompliantRoutes,
                    "UseWalls\t" + UseWalls,
                    "UseStructuralColumns\t" + UseStructuralColumns,
                    "UseColumns\t" + UseColumns,
                    "UseGenericModels\t" + UseGenericModels,
                    "UseSlabsAsObstacles\t" + UseSlabsAsObstacles,
                    "ConcreteKeywords\t" + Encode(ConcreteKeywords)
                };
                lines.AddRange(ArSourceKeys.Distinct(StringComparer.Ordinal).Select(x => "AR\t" + Encode(x)));
                lines.AddRange(KrSourceKeys.Distinct(StringComparer.Ordinal).Select(x => "KR\t" + Encode(x)));
                foreach (var f in Families.OrderBy(x => x.FamilyName, StringComparer.CurrentCultureIgnoreCase))
                    lines.Add("Family\t" + Encode(f.FamilyName) + "\t" + f.Kind + "\t" + f.Enabled + "\t" + f.DropMm.ToString(Inv));
                File.WriteAllLines(FilePath(doc), lines, new UTF8Encoding(true));
            }
            catch (Exception ex) { System.Diagnostics.Trace.WriteLine("WFAS GWS settings save: " + ex); }
        }

        public void Normalize()
        {
            SearchRadiusMm = Clamp(SearchRadiusMm, 1000, 50000, 12000);
            MaxRouteLengthMm = Clamp(MaxRouteLengthMm, 1000, 50000, 12000);
            ShaftConnectionMm = Clamp(ShaftConnectionMm, 200, 5000, 1600);
            ShaftRiseStartMm = Clamp(ShaftRiseStartMm, 0, 5000, 800);
            SlabClearanceMm = Clamp(SlabClearanceMm, 0, 500, 50);
            ObstacleClearanceMm = Clamp(ObstacleClearanceMm, 0, 1000, 100);
            GridStepMm = Clamp(GridStepMm, 25, 500, 100);
            WashbasinDropMm = Clamp(WashbasinDropMm, 100, 2500, 800);
            SinkDropMm = Clamp(SinkDropMm, 100, 2500, 850);
            BathDropMm = Clamp(BathDropMm, 100, 2500, 600);
            ShowerTrayDropMm = Clamp(ShowerTrayDropMm, 100, 2500, 400);
            RoomProbeMm = Clamp(RoomProbeMm, 50, 1500, 300);
            FloorProbeAboveMm = Clamp(FloorProbeAboveMm, 50, 3000, 500);
            FloorSearchDepthMm = Clamp(FloorSearchDepthMm, 1000, 30000, 6000);
            SlabSearchHeightMm = Clamp(SlabSearchHeightMm, 1000, 30000, 10000);
            if (string.IsNullOrWhiteSpace(ConcreteKeywords)) ConcreteKeywords = "бетон;железобетон;concrete;reinforced concrete";
            ArSourceKeys = ArSourceKeys ?? new List<string>();
            KrSourceKeys = KrSourceKeys ?? new List<string>();
            Families = Families ?? new List<GwsFamilyRule>();
        }

        public double DefaultDrop(FixtureKind kind)
        {
            switch (kind)
            {
                case FixtureKind.Washbasin: return WashbasinDropMm;
                case FixtureKind.Sink: return SinkDropMm;
                case FixtureKind.Bath: return BathDropMm;
                case FixtureKind.ShowerTray: return ShowerTrayDropMm;
                default: return WashbasinDropMm;
            }
        }

        public static FixtureKind InferKind(string family)
        {
            string n = (family ?? "").ToLowerInvariant();
            if (n.Contains("умыв")) return FixtureKind.Washbasin;
            if (n.Contains("раков") || n.Contains("мойк")) return FixtureKind.Sink;
            if (n.Contains("ванн")) return FixtureKind.Bath;
            if (n.Contains("душ")) return FixtureKind.ShowerTray;
            return FixtureKind.Other;
        }

        static bool TryDouble(string value, out double result) =>
            double.TryParse(value, NumberStyles.Float, Inv, out result) && !double.IsNaN(result) && !double.IsInfinity(result);

        static double Clamp(double value, double min, double max, double fallback) =>
            double.IsNaN(value) || double.IsInfinity(value) ? fallback : Math.Max(min, Math.Min(max, value));

        static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
        static string Decode(string value)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(value ?? "")); }
            catch { return value ?? ""; }
        }
    }
}