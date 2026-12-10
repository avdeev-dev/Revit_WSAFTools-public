using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace WFAS.ToolsRegistry
{
    /// <summary>Lifecycle status of a product tool. This is not a release channel.</summary>
    public enum ToolStatus
    {
        Stable = 0,
        Experimental = 1,
        Service = 2,
        Retired = 3
    }

    /// <summary>Immutable identity and lifecycle metadata for one product tool.</summary>
    public sealed class ToolDescriptor
    {
        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public ToolStatus Status { get; private set; }

        public ToolDescriptor(string id, string displayName, ToolStatus status)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Tool ID is required.", nameof(id));
            if (string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("Display name is required.", nameof(displayName));
            if (!Enum.IsDefined(typeof(ToolStatus), status)) throw new ArgumentOutOfRangeException(nameof(status));
            Id = id.Trim();
            DisplayName = displayName.Trim();
            Status = status;
        }
    }

    /// <summary>
    /// Immutable lookup for a product-owned tool catalog. Unknown IDs fail closed.
    /// The registry does not grant permissions; it only describes lifecycle and mode availability.
    /// </summary>
    public sealed class ToolsRegistry
    {
        private readonly Dictionary<string, ToolDescriptor> _byId;
        private readonly ReadOnlyCollection<ToolDescriptor> _items;

        public ToolsRegistry(IEnumerable<ToolDescriptor> descriptors)
        {
            if (descriptors == null) throw new ArgumentNullException(nameof(descriptors));
            _byId = new Dictionary<string, ToolDescriptor>(StringComparer.OrdinalIgnoreCase);
            var items = new List<ToolDescriptor>();
            foreach (var descriptor in descriptors)
            {
                if (descriptor == null) throw new ArgumentException("Tool catalog cannot contain null entries.", nameof(descriptors));
                if (_byId.ContainsKey(descriptor.Id))
                    throw new ArgumentException("Duplicate tool ID: " + descriptor.Id, nameof(descriptors));
                _byId.Add(descriptor.Id, descriptor);
                items.Add(descriptor);
            }
            _items = items.AsReadOnly();
        }

        public IReadOnlyList<ToolDescriptor> Items { get { return _items; } }

        public bool TryGet(string id, out ToolDescriptor descriptor)
        {
            descriptor = null;
            return !string.IsNullOrWhiteSpace(id) && _byId.TryGetValue(id.Trim(), out descriptor);
        }

        /// <summary>Unknown IDs are Retired so callers cannot accidentally expose unregistered tools.</summary>
        public ToolStatus GetStatus(string id)
        {
            ToolDescriptor descriptor;
            return TryGet(id, out descriptor) ? descriptor.Status : ToolStatus.Retired;
        }

        /// <summary>
        /// Stable and Service tools are available by default.
        /// Experimental tools require explicit experimental mode; Retired and unknown tools are unavailable.
        /// </summary>
        public bool IsAvailable(string id, bool experimentalMode)
        {
            ToolDescriptor descriptor;
            if (!TryGet(id, out descriptor)) return false;
            switch (descriptor.Status)
            {
                case ToolStatus.Stable:
                case ToolStatus.Service:
                    return true;
                case ToolStatus.Experimental:
                    return experimentalMode;
                default:
                    return false;
            }
        }
    }
}
