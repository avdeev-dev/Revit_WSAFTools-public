using System;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace VKiPT.Utilities
{
    /// <summary>
    /// Страховка интерфейса плагина: необработанное исключение в WPF-интерфейсе (панель задач, напоминания)
    /// не должно ронять Revit. Исключения из кода плагина (в стеке есть «VKiPT.Utilities») гасятся
    /// и записываются в errors.log; чужие — только записываются (поведение Revit не меняем).
    /// Устанавливается один раз за сеанс.
    /// </summary>
    public static class CrashLog
    {
        const string Key = "VKiPT.CrashLogInstalled";
        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VKiPT_Utilities", "errors.log");

        public static void Install()
        {
            if (AppDomain.CurrentDomain.GetData(Key) != null) return;
            AppDomain.CurrentDomain.SetData(Key, true);
            try
            {
                Dispatcher.CurrentDispatcher.UnhandledException += (s, e) =>
                {
                    string txt = e.Exception?.ToString() ?? "";
                    bool ours = txt.Contains("VKiPT.Utilities");
                    // сбой переноса элементов WPF между окнами (стыковка закрепляемых панелей): элемент на миг у двух родителей —
                    // восстановимая ошибка разметки; без перехвата она роняет Revit
                    bool reparent = e.Exception is InvalidOperationException &&
                                    (txt.Contains("ChangeLogicalParent") || txt.Contains("ItemContainerGenerator") || txt.Contains("AddVisualChild") ||
                                     // контейнер стыковки Revit: при пристыковке вкладкой к «Диспетчеру проекта» Revit уничтожает родное окно
                                     // панели и пытается встроить его обратно («Ошибка BuildWindowCore…») — ошибка Revit, роняла всё приложение
                                     txt.Contains("HwndHost.BuildWindow"));
                    Write(e.Exception, ours ? "интерфейс плагина (исключение погашено)" : reparent ? "перенос панели WPF (исключение погашено)" : "интерфейс (не плагин, только запись)");
                    if (ours || reparent) e.Handled = true;
                };
                // окна WinForms (задачи, напоминания и др.): исключение в обработчике окна не должно ронять Revit — записываем и гасим
                System.Windows.Forms.Application.ThreadException += (s, e) => Write(e.Exception, "окно (исключение погашено)");
                AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                    Write(e.ExceptionObject as Exception, "необработанное исключение процесса");
            }
            catch { }
        }

        public static void Write(Exception ex, string where)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                // журнал не растёт бесконечно
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 2_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath,
                    $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} | {VersionInfo.Full} | {where}\r\n{ex}\r\n\r\n", Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>Выполнить действие интерфейса, не пропуская исключение наружу (с записью в журнал).</summary>
        public static void Safe(Action a, string where)
        {
            try { a(); } catch (Exception ex) { Write(ex, where); }
        }
    }
}
