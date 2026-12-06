using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Input;
using AW = Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// Любая функция плагина — на панели быстрого доступа (в том числе пункты кнопок-списков, которые Revit добавить туда не даёт).
    /// Для каждой выбранной функции на панель ставится кнопка с тем же значком; нажатие выполняет кнопку ленты (ту же команду Revit).
    /// Выбор — в qat_functions.txt (имена кнопок); ставится при запуске и сразу после изменения в окне; убирается при закрытии Revit.
    /// Через библиотеку ленты (AdWindows): если панель недоступна — кнопок просто нет.
    /// </summary>
    public static class QatFunctions
    {
        const string Key = "VKiPT.QatFunctions";
        const string Prefix = "VKiPT_QAT_";
        static readonly List<AW.RibbonItem> Added = new List<AW.RibbonItem>();
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "qat_functions.txt");

        sealed class Cmd : ICommand
        {
            readonly Action _a;
            public Cmd(Action a) { _a = a; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) { try { _a(); } catch { } }
        }

        internal static void RefreshMode()
        {
            try{Apply(File.Exists(FilePath)?File.ReadAllLines(FilePath,Encoding.UTF8):new string[0]);}catch{}
        }
        public static void Init()
        {
            try
            {
                AppDomain.CurrentDomain.SetData(Key, (Action<string[]>)Apply);
                var names = File.Exists(FilePath) ? File.ReadAllLines(FilePath, Encoding.UTF8).Where(l => l.Trim().Length > 0).ToArray() : new string[0];
                Apply(names);
            }
            catch { }
        }

        static object Qat() => typeof(AW.ComponentManager).GetProperty("QuickAccessToolBar", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);

        static void Add(object qat, AW.RibbonItem item)
        {
            var m = qat.GetType().GetMethod("AddStandardItem", new[] { typeof(AW.RibbonItem) });
            if (m != null) m.Invoke(qat, new object[] { item });
            else (qat.GetType().GetProperty("Items")?.GetValue(qat, null) as IList)?.Add(item);
        }

        static void Remove(object qat, AW.RibbonItem item)
        {
            try
            {
                var m = qat.GetType().GetMethod("RemoveStandardItem", new[] { typeof(AW.RibbonItem) });
                if (m != null) m.Invoke(qat, new object[] { item });
                else (qat.GetType().GetProperty("Items")?.GetValue(qat, null) as IList)?.Remove(item);
            }
            catch { }
        }

        /// <summary>Поставить на панель быстрого доступа кнопки этих функций (прежние кнопки плагина — убрать).</summary>
        public static void Apply(string[] names)
        {
            try
            {
                var qat = Qat();
                if (qat == null) return;
                foreach (var it in Added) Remove(qat, it);
                Added.Clear();
                foreach (var name in names ?? new string[0])
                {
                    if ((!App.ButtonAllowed(name)||!App.ModeAllows(name))) continue;
                    var src = Find(name);
                    if (src == null) continue;
                    var b = new AW.RibbonButton
                    {
                        Id = Prefix + name, ShowText = false, ShowImage = true, Size = AW.RibbonItemSize.Standard,
                        Image = src.Image ?? src.LargeImage, Text = src.Text, ToolTip = (src.Text ?? name).Replace("\n", " ").Replace("\r", ""),
                        CommandHandler = new Cmd(() => Run(name))
                    };
                    Add(qat, b);
                    Added.Add(b);
                }
            }
            catch { }
        }

        public static void Shutdown()
        {
            try { var qat = Qat(); if (qat != null) foreach (var it in Added) Remove(qat, it); Added.Clear(); } catch { }
        }

        /// <summary>Нажать кнопку ленты (ищем заново — после смены темы значки и элементы ленты пересоздаются).</summary>
        static void Run(string name)
        {
            // обработчик команды есть только у кнопок (RibbonButton и производных — у пунктов списков тоже)
            if ((!App.ButtonAllowed(name)||!App.ModeAllows(name)) || !(Find(name) is AW.RibbonButton src)) return;
            var h = src.CommandHandler;
            if (h != null && h.CanExecute(src)) h.Execute(src);
        }

        /// <summary>Кнопка плагина на ленте по имени (Id кнопки Revit заканчивается на «%имя»), в том числе внутри столбиков и списков.</summary>
        static AW.RibbonItem Find(string name)
        {
            try
            {
                var tab = AW.ComponentManager.Ribbon?.Tabs.FirstOrDefault(t => t.Title == App.TabName || t.Id == App.TabName);
                if (tab == null) return null;
                foreach (var panel in tab.Panels)
                {
                    var r = Walk(panel.Source?.Items, name);
                    if (r != null) return r;
                }
            }
            catch { }
            return null;
        }

        static AW.RibbonItem Walk(IEnumerable items, string name)
        {
            if (items == null) return null;
            foreach (var o in items)
            {
                if (!(o is AW.RibbonItem it)) continue;
                var id = it.Id ?? "";
                if ((id == name || id.EndsWith("%" + name)) && !(it is AW.RibbonRowPanel)) return it;
                IEnumerable inner = null;
                if (it is AW.RibbonRowPanel row) inner = row.Items;
                else if (it is AW.RibbonListButton lb) inner = lb.Items;
                else
                {
                    var src = it.GetType().GetProperty("Source")?.GetValue(it, null);
                    inner = src?.GetType().GetProperty("Items")?.GetValue(src, null) as IEnumerable;
                }
                var r = Walk(inner, name);
                if (r != null) return r;
            }
            return null;
        }
    }
}
