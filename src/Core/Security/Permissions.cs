using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VKiPT.Utilities.Shared;

namespace VKiPT.Utilities
{
    // Temporary ABI compatibility for older callers. Channel contents, not users, govern availability.
    public sealed class UserRules
    {
        public string Name = "";
        public bool FullAccess;
        public bool InheritDefaults;
        public readonly HashSet<string> Allow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Deny = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }
    public static class Permissions
    {
        public static string CacheFile => Path.Combine(PluginPaths.AppData, "permissions.json");
        public static string StampFile => Path.Combine(PluginPaths.AppData, "permissions.stamp");
        public static AccessRules Load() => new AccessRules { DefaultFull = true, Source = "состав установленного релиза" };
        public static AccessRules Refresh() => Load();
        public static void Invalidate() { }
        public static string Key(string command) => FeatureKeys.Normalize(command);
        public static bool Allowed(string command) => !string.Equals(FeatureKeys.Normalize(command), "Fish", StringComparison.OrdinalIgnoreCase);
        internal static bool ButtonAllowed(string name) => name!=null&&!name.StartsWith("VKiPT_Highlight",StringComparison.OrdinalIgnoreCase)&&name!="VKiPT_RibbonMode"&&!string.Equals(name,"VKiPT_Fish",StringComparison.OrdinalIgnoreCase);
        public static string Describe() => "Доступны функции установленного релиза.";
        public static string WhoAmI() => "local";
        public static void WriteCache(string text) => throw new NotSupportedException("Правила доступа удалены.");
        internal static void Validate(string text) => throw new NotSupportedException("Правила доступа удалены.");
        public static string Publish(string json, GitHubOptions o) => throw new NotSupportedException("Публикация правил доступа отключена.");
    }

    public sealed class AccessRules
    {
        public bool DefaultFull = true;
        public readonly HashSet<string> DefaultAllow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<UserRules> Users = new List<UserRules>();
        public UserRules User;
        public string Source = "по умолчанию";
        public string Error = "";

        public string Summary
        {
            get
            {
                if (User == null)
                    return DefaultFull
                        ? "Правила: " + Source + " — доступны все функции (записи для пользователя нет)."
                        : "Правила: " + Source + " — доступны только функции по умолчанию (" + DefaultAllow.Count + ").";

                string what = User.FullAccess ? "полный доступ"
                            : User.InheritDefaults ? "общие правила"
                            : "разрешено: " + User.Allow.Count + " функц.";
                return "Правила: " + Source + " — пользователь «" + User.Name + "»: " + what +
                       (User.Deny.Count > 0 ? ", запрещено: " + User.Deny.Count : "");
            }
        }
    }

    /// <summary>Названия функций, которые можно закрывать (ключ → подпись на ленте).</summary>
    public static class FeatureCatalog
    {
        static readonly Dictionary<string, string> Items = FeatureKeys.Labels;

        /// <summary>Ключи в порядке появления на ленте (для списка в окне доступа).</summary>
        public static List<string> Keys { get { return Items.Keys.ToList(); } }

        public static string Label(string key)
        {
            string v;
            return Items.TryGetValue(key, out v) ? v : key;
        }

        public static string Line(string key)
        {
            string label = Label(key);
            return string.Equals(label, key, StringComparison.OrdinalIgnoreCase) ? key : label + "  (" + key + ")";
        }
    }
}
