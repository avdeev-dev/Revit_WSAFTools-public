using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Plumbing;

namespace VKiPT.Utilities
{
    // Schema is separate from the rules schema; old insulation is never marked or adopted.
    internal static class AutoInsOwnership
    {
        static readonly Guid SchemaId = new Guid("32D2F5EF-4D77-4A3F-B22C-AD087C615E9B");
        static Schema GetSchema()
        {
            var schema = Schema.Lookup(SchemaId);
            if (schema != null) return schema;
            var builder = new SchemaBuilder(SchemaId);
            builder.SetSchemaName("VKiPT_AutoInsulationOwnership");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField("Identity", typeof(string));
            return builder.Finish();
        }

        internal static bool IsOwned(Document doc, Element host, PipeInsulation insulation)
        {
            var schema = Schema.Lookup(SchemaId);
            if (schema == null) return false;
            var entity = insulation.GetEntity(schema);
            var type = doc.GetElement(insulation.GetTypeId());
            return type != null && entity.IsValid() && InsulationPolicy.Owned(
                entity.Get<string>("Identity"), host.UniqueId, insulation.UniqueId, type.UniqueId,
                U.ToMm(insulation.Thickness));
        }

        internal static void Mark(Document doc, Element host, PipeInsulation insulation)
        {
            var type = doc.GetElement(insulation.GetTypeId()) ??
                throw new InvalidOperationException("Не найден тип автоизоляции.");
            var entity = new Entity(GetSchema());
            entity.Set("Identity", InsulationPolicy.Marker(host.UniqueId, insulation.UniqueId, type.UniqueId,
                U.ToMm(insulation.Thickness)));
            insulation.SetEntity(entity);
        }
    }
}
