using System;
using System.Collections.Generic;

namespace WFAS.ToolsRegistry
{
    public enum ToolKind { Stable, Experimental, Service, Retired }
    public enum ToolMode { Work, Test }

    // IDs are product-local command keys, not UI captions or security permissions.
    public sealed class ToolDefinition
    {
        public string Id { get; }
        public ToolKind Kind { get; }
        public ToolDefinition(string id, ToolKind kind)
        {
            if (string.IsNullOrWhiteSpace(id) || id != id.Trim())
                throw new ArgumentException("Explicit command ID required.", nameof(id));
            if (!Enum.IsDefined(typeof(ToolKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            Id = id;
            Kind = kind;
        }
    }

    // Immutable after construction. One registry per product; no shared session state.
    public sealed class ToolRegistry
    {
        readonly Dictionary<string, ToolKind> items;

        public ToolRegistry(IEnumerable<ToolDefinition> definitions)
        {
            if (definitions == null) throw new ArgumentNullException(nameof(definitions));
            items = new Dictionary<string, ToolKind>(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in definitions)
            {
                if (definition == null) throw new ArgumentException("Null definition.", nameof(definitions));
                if (items.ContainsKey(definition.Id))
                    throw new ArgumentException("Duplicate command ID: " + definition.Id, nameof(definitions));
                items.Add(definition.Id, definition.Kind);
            }
        }

        public bool TryGetKind(string id, out ToolKind kind)
        {
            kind = ToolKind.Retired;
            if (string.IsNullOrEmpty(id)) return false;
            if (!items.TryGetValue(id, out var found)) return false;
            kind = found;
            return true;
        }

        // Work/Test presentation follows Tools. User-hidden items stay hidden;
        // service controls remain visible to allow switching back.
        public bool IsVisible(string id, ToolMode mode, bool userHidden = false)
        {
            if (!Enum.IsDefined(typeof(ToolMode), mode) || !TryGetKind(id, out var kind)) return false;
            if (kind == ToolKind.Service) return true;
            if (userHidden) return false;
            return (kind == ToolKind.Stable && mode == ToolMode.Work) ||
                   (kind == ToolKind.Experimental && mode == ToolMode.Test);
        }

        // Stable commands remain callable from QAT in either mode. Experimental
        // commands require explicit test mode AND completion of host lifecycle gates.
        // The caller still validates Revit context, command availability and permissions.
        public bool CanExecute(string id, ToolMode mode, bool experimentalReady = false)
        {
            if (!Enum.IsDefined(typeof(ToolMode), mode) || !TryGetKind(id, out var kind)) return false;
            return kind == ToolKind.Stable || kind == ToolKind.Service ||
                   (kind == ToolKind.Experimental && mode == ToolMode.Test && experimentalReady);
        }
    }
}
