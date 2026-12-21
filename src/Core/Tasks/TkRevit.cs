using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Control = System.Windows.Forms.Control;
using View = Autodesk.Revit.DB.View;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities
{
    internal sealed class TkLinkResult
    {
        public TaskLink Link;
        public string Error;
    }

    internal sealed class TkCtxResult
    {
        public TasksContext Ctx;
        public bool Dark;
    }

    /// <summary>
    /// Обращения окон задач к модели Revit. Окна — немодальные, вне контекста Revit API, поэтому все действия с моделью выполняются
    /// только через внешнее событие (TasksBridge); ответ возвращается в интерфейсный поток через скрытый элемент управления.
    /// Любая ошибка перехватывается и пишется в журнал — наружу не пробрасывается.
    /// </summary>
    internal static class TkRevit
    {
        public static void Call<T>(TasksBridge bridge, Control ui, Func<UIApplication, T> f, Action<T, Exception> done)
        {
            void Reply(T result, Exception error)
            {
                try
                {
                    if (ui.IsDisposed || !ui.IsHandleCreated) return;
                    ui.BeginInvoke(new Action(() =>
                    {
                        if (ui.IsDisposed || ui.Disposing) return;
                        try { done(result, error); }
                        catch (Exception e2) { CrashLog.Write(e2, "задачи: ответ Revit"); }
                    }));
                }
                catch (InvalidOperationException) { /* окно уже закрыто */ }
            }
            if (!bridge.TryRun(app =>
            {
                T result = default(T);
                Exception error = null;
                try { result = f(app); }
                catch (Exception e) { error = e; CrashLog.Write(e, "задачи: действие в Revit"); }
                Reply(result, error);
            }, out var reason)) Reply(default(T), new InvalidOperationException(reason));
        }

        /// <summary>Модель и тема Revit. Вызывать в контексте Revit API.</summary>
        public static TkCtxResult Snapshot(UIApplication app) =>
            new TkCtxResult { Ctx = TasksContext.From(app), Dark = FluentTheme.RevitDark() };

        public static void Context(TasksBridge bridge, Control ui, Action<TkCtxResult> done) =>
            Call(bridge, ui, Snapshot, (r, ex) => { if (ex == null && r != null) done(r); });

        public static void Current(TasksBridge bridge, Control ui, bool withSelection, Action<TkLinkResult> done) =>
            Call(bridge, ui, app => CurrentImpl(app, withSelection),
                 (r, ex) => done(r ?? new TkLinkResult { Error = ex?.Message ?? "Не удалось получить текущий вид." }));

        /// <summary>Открыть вид/лист и показать привязанные элементы; done(null) — успех, иначе текст ошибки.</summary>
        public static void GoTo(TasksBridge bridge, Control ui, TaskLink link, Action<string> done) =>
            Call(bridge, ui, app => GoToImpl(app, link), (r, ex) => done(ex != null ? ex.Message : r));

        static TkLinkResult CurrentImpl(UIApplication app, bool withSelection)
        {
            var uidoc = app.ActiveUIDocument;
            var v = uidoc?.ActiveView;
            if (v == null) return new TkLinkResult { Error = "В Revit нет открытой модели." };
            var link = new TaskLink
            {
                ViewUid = v.UniqueId, IsSheet = v is ViewSheet,
                ViewName = v is ViewSheet sh ? sh.SheetNumber + " — " + sh.Name : v.Name,
                DocTitle = uidoc.Document.Title, DocPath = uidoc.Document.PathName
            };
            if (withSelection)
                link.ElementUids = uidoc.Selection.GetElementIds().Select(id => uidoc.Document.GetElement(id)?.UniqueId).Where(x => x != null).ToList();
            return new TkLinkResult { Link = link };
        }

        static string GoToImpl(UIApplication app, TaskLink l)
        {
            if (l == null) return "Задача не привязана к виду.";
            if(!CommandStripSession.SuspendAdaptiveForNativeOperation())return "Не удалось снять экспериментальную мультиленту. Перезапустите Revit.";
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            var v = doc?.GetElement(l.ViewUid) as View;
            if (v == null)
            {
                // вид в другой открытой модели — активировать её
                foreach (Document d in app.Application.Documents)
                {
                    if (d.IsLinked || d.IsFamilyDocument || d.Title != l.DocTitle || string.IsNullOrEmpty(d.PathName)) continue;
                    try { uidoc = app.OpenAndActivateDocument(d.PathName); doc = uidoc.Document; v = doc.GetElement(l.ViewUid) as View; } catch { }
                    break;
                }
            }
            if (v == null) return "Вид не найден. Откройте модель «" + l.DocTitle + "» в Revit — или вид был удалён.";
            try { uidoc.ActiveView = v; } catch { uidoc.RequestViewChange(v); }
            var ids = (l.ElementUids ?? new List<string>()).Select(u => doc.GetElement(u)?.Id).Where(x => x != null).ToList();
            if (ids.Count > 0)
            {
                uidoc.Selection.SetElementIds(ids);
                try { uidoc.ShowElements(ids); } catch { }
            }
            return null;
        }
    }
}
