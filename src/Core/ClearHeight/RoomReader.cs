using System.Collections.Generic;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace VKiPT.Utilities
{
    public class RoomInfo
    {
        public Room Room;
        public ModelSource Src;
        public Transform ToLocal;
        public string UniqueKey;   // модель + ID — чтобы зоны не сливались между помещениями
        public string TypeKey;     // «тип» помещения = значение выбранного параметра
        public string Number;
        public string Name;
        public Box B;
    }

    public static class RoomReader
    {
        public const string NoValue = "<без значения>";
        public const string Outside = "<вне помещений>";

        public static List<RoomInfo> Read(ModelSource src, string param)
        {
            var list = new List<RoomInfo>();
            Transform inv = src.Transform.Inverse;

            foreach (Element el in new FilteredElementCollector(src.Doc)
                         .OfCategory(BuiltInCategory.OST_Rooms).WhereElementIsNotElementType())
            {
                if (!(el is Room r) || r.Location == null || r.Area <= 0) continue; // неразмещённые/лишние
                BoundingBoxXYZ bb = r.get_BoundingBox(null);
                if (bb == null) continue;

                list.Add(new RoomInfo
                {
                    Room = r,
                    Src = src,
                    ToLocal = inv,
                    UniqueKey = src.Key + ":" + r.Id.Value,
                    TypeKey = Normalize(GetValue(r, param)),
                    Number = r.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.AsString() ?? "",
                    Name = r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "",
                    B = Box.FromBoundingBox(bb, src.Transform)
                });
            }
            return list;
        }

        static string GetValue(Element e, string param)
        {
            Parameter p;
            switch (param)
            {
                case "ROOM_NAME": p = e.get_Parameter(BuiltInParameter.ROOM_NAME); break;
                case "ROOM_DEPARTMENT": p = e.get_Parameter(BuiltInParameter.ROOM_DEPARTMENT); break;
                case "ROOM_OCCUPANCY": p = e.get_Parameter(BuiltInParameter.ROOM_OCCUPANCY); break;
                default: p = e.LookupParameter(param); break;
            }
            if (p == null || !p.HasValue) return null;
            return p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
        }

        public static string Normalize(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return NoValue;
            return Regex.Replace(s.Trim(), @"\s+", " ");
        }
    }

    /// <summary>Поиск помещения по точке (координаты текущей модели).</summary>
    public class RoomIndex
    {
        readonly Grid2D<RoomInfo> _grid = new Grid2D<RoomInfo>(UnitUtils.ConvertToInternalUnits(5000, UnitTypeId.Millimeters));

        public RoomIndex(IEnumerable<RoomInfo> rooms)
        {
            foreach (var r in rooms) _grid.Add(r, r.B);
        }

        public RoomInfo Find(double x, double y, double z)
        {
            foreach (var r in _grid.Query(x, y))
            {
                if (!r.B.ContainsXY(x, y)) continue;
                try
                {
                    if (r.Room.IsPointInRoom(r.ToLocal.OfPoint(new XYZ(x, y, z)))) return r;
                }
                catch { /* повреждённое помещение — пропускаем */ }
            }
            return null;
        }
    }
}
