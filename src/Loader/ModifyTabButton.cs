using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Events;
using AW = Autodesk.Windows;

namespace VKiPT.Utilities.Loader
{
    /// <summary>
    /// Кнопка «Выровнять по связи» во вкладке «Изменить» (при выборе труб Revit открывает «Изменить | Трубы»). Revit API не даёт
    /// добавлять кнопки в эту вкладку — панель ставится через библиотеку ленты AdWindows и показывается, только когда в выделении
    /// есть трубы, фитинги или арматура (событие SelectionChanged). Действие — в ядре, через внешнее событие Revit.
    /// Все обращения защищены: если вкладку не удалось найти — кнопки просто нет.
    /// </summary>
    public static class ModifyTabButton
    {
        const string ActionKey = "VKiPT.PipeAlignQuick";
        static AW.RibbonPanel _panel;

        sealed class Cmd : ICommand
        {
            readonly Action _a;
            public Cmd(Action a) { _a = a; }
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) { try { _a(); } catch { } }
        }

        public static void Init()
        {
            try
            {
                if (_panel != null) return;
                var tab = AW.ComponentManager.Ribbon?.Tabs.FirstOrDefault(t => t.Id == "Modify");
                if (tab == null) return;
                var src = new AW.RibbonPanelSource { Title = "ВКиПТ", Id = "VKiPT_ModifyPanel" };
                src.Items.Add(new AW.RibbonButton
                {
                    Id = "VKiPT_PipeAlignModify", Text = "Выровнять по связи", ShowText = true, ShowImage = true,
                    Size = AW.RibbonItemSize.Large, Orientation = System.Windows.Controls.Orientation.Vertical,
                    LargeImage = App.Icon("align32.png"), Image = App.Icon("align16.png"),
                    ToolTip = "Выровнять выделенные трубы и стояки по связанной модели — сразу, по настройкам окна «Выровнять по связи».",
                    CommandHandler = new Cmd(Invoke)
                });
                _panel = new AW.RibbonPanel { Source = src, IsVisible = false };
                tab.Panels.Add(_panel);
            }
            catch { _panel = null; }
        }

        static void Invoke()
        {
            if (!App.CanUse("PipeAlignQuick")) return;
            if (AppDomain.CurrentDomain.GetData(ActionKey) is Action a) a();
            else MessageBox.Show("Служба плагина ещё не запущена — нажмите «Выровнять выделенные» на вкладке «ВКиПТ Утилиты».", "ВКиПТ");
        }

        /// <summary>Показывать кнопку, только если выделены трубы, фитинги или арматура.</summary>
        public static void OnSelection(SelectionChangedEventArgs e)
        {
            try
            {
                if (_panel == null) return;
                bool show = false;
                var doc = e.GetDocument();
                if (App.CanUse("PipeAlignQuick") && doc != null && !doc.IsFamilyDocument)
                {
                    int n = 0;
                    foreach (var id in e.GetSelectedElements())
                    {
                        if (++n > 200) break;                    // быстро: достаточно первых элементов
                        var cat = doc.GetElement(id)?.Category?.Id.Value ?? 0;
                        if (cat == (long)BuiltInCategory.OST_PipeCurves || cat == (long)BuiltInCategory.OST_PipeFitting ||
                            cat == (long)BuiltInCategory.OST_PipeAccessory || cat == (long)BuiltInCategory.OST_FlexPipeCurves)
                        { show = true; break; }
                    }
                }
                if (_panel.IsVisible != show) _panel.IsVisible = show;
            }
            catch { }
        }
    }
}
