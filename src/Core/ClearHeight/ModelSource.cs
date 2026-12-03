using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace VKiPT.Utilities
{
    /// <summary>Модель-источник: текущая модель или экземпляр связи (со своей трансформацией).</summary>
    public class ModelSource
    {
        public const string HostKey = "<HOST>";

        public string Key;          // для запоминания выбора: заголовок документа связи
        public string DisplayName;
        public Document Doc;
        public Transform Transform; // координаты связи -> координаты текущей модели
        public bool IsHost;

        public override string ToString() => DisplayName;

        public static List<ModelSource> Collect(Document doc)
        {
            var list = new List<ModelSource>
            {
                new ModelSource
                {
                    Key = HostKey,
                    DisplayName = "<Текущая модель> " + doc.Title,
                    Doc = doc,
                    Transform = Transform.Identity,
                    IsHost = true
                }
            };

            foreach (Element el in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                var li = (RevitLinkInstance)el;
                Document ld = li.GetLinkDocument();
                if (ld == null) continue; // связь выгружена

                list.Add(new ModelSource
                {
                    Key = ld.Title,
                    DisplayName = li.Name,
                    Doc = ld,
                    Transform = li.GetTotalTransform(),
                    IsHost = false
                });
            }
            return list;
        }
    }
}
