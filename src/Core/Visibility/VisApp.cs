using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace VKiPT.Utilities
{
    internal sealed class VisItem
    {
        public long Id;
        public string Name = "";
        public bool On;                 // для связей — видимость экземпляра
        public long WsId;
        public string WsName = "";
        public bool WsOn;               // для связей — рабочий набор включён на виде
    }

    /// <summary>Состояние активного вида для панели (читается в контексте Revit API).</summary>
    internal sealed class VisSnapshot
    {
        public bool ViewOk, Workshared, IsTemp, TemporaryPropertiesActive, CanChangeTemporaryProperties;
        public string ViewName = "", Template = "", Problem = "";
        // Identity only; the WPF thread never reads Revit objects. Rechecked inside ExternalEvent.
        internal Document SourceDocument;
        internal string SourceViewUid;
        public List<VisItem> Links = new List<VisItem>(), Model = new List<VisItem>(), Annot = new List<VisItem>(), Filters = new List<VisItem>();
    }

    /// <summary>
    /// Служба панели «Фильтры и видимость»: чтение состояния вида и изменения — только через внешнее событие Revit (панель немодальная),
    /// подписка на смену вида и изменения модели (обновить панель). Один экземпляр на сеанс; при обновлении ядра прежний отписывается.
    /// </summary>
    internal sealed class VisApp : IDisposable
    {
        const string InstanceKey = "VKiPT.VisApp", PaneHostKey = "VKiPT.VisPaneHost";
        public static readonly Guid PaneGuid = new Guid("9A4E1C62-3D7B-4F25-8B90-5E2C7A1D4F36");

        public readonly TasksBridge Bridge;
        readonly UIApplication _uiapp;
        readonly EventHandler<ViewActivatedEventArgs> _onView;
        readonly EventHandler<DocumentChangedEventArgs> _onDoc;
        VisPaneView _view;
        bool _disposed;
        bool _stripDirty=true;
        VisSnapshot _stripSnapshot;
        private bool _temporaryPending;
        internal string TemporaryViewError {get;private set;}="";
        internal void InvalidateStrip() { _stripDirty=true; _stripSnapshot=null; TemporaryViewError=""; }
        internal bool TemporaryViewState(out bool active)
        {
            var snap=_stripSnapshot;active=snap?.TemporaryPropertiesActive??false;
            return !_disposed&&!_stripDirty&&!_temporaryPending&&snap!=null&&snap.ViewOk&&snap.CanChangeTemporaryProperties;
        }
        internal void ToggleTemporaryView()
        {
            if(!TemporaryViewState(out bool active))return;
            var expected=_stripSnapshot;
            _temporaryPending=true;TemporaryViewError="";
            Do(expected,app=>InView(app,"Временные свойства вида",(doc,v)=>{
                if(doc.IsReadOnly)throw new InvalidOperationException("Модель доступна только для чтения.");
                if(v.IsTemporaryViewPropertiesModeEnabled()!=active)throw new InvalidOperationException("Режим вида изменился. Повторите действие.");
                if(!active&&!v.CanEnableTemporaryViewPropertiesMode())throw new InvalidOperationException("Временные свойства недоступны на этом виде.");
                if(!v.EnableTemporaryViewPropertiesMode(active?ElementId.InvalidElementId:v.Id))
                    throw new InvalidOperationException("Revit не применил режим временных свойств.");
            }),msg=>{_temporaryPending=false;TemporaryViewError=msg??"";});
        }

        public static VisApp Ensure(UIApplication app)
        {
            var old = AppDomain.CurrentDomain.GetData(InstanceKey) as IDisposable;
            if (old != null)
            {
                if (old is VisApp same && !same._disposed) return same;
                try { old.Dispose(); } catch { }
            }
            CrashLog.Install();
            var a = new VisApp(app);
            AppDomain.CurrentDomain.SetData(InstanceKey, a);
            return a;
        }

        VisApp(UIApplication app)
        {
            _uiapp = app;
            Bridge = TasksBridge.Create();
            _onView = (s, e) => { _stripDirty=true; if(!CommandStripSession.Enabled)_view?.RequestRefresh(); };
            _onDoc = (s, e) => { _stripDirty=true; if(!CommandStripSession.Enabled)_view?.RequestRefresh(); };
            try { app.ViewActivated += _onView; } catch { }
            try { app.Application.DocumentChanged += _onDoc; } catch { }
            AttachPane();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _uiapp.ViewActivated -= _onView; } catch { }
            try { _uiapp.Application.DocumentChanged -= _onDoc; } catch { }
            try { _view?.Detach(); } catch { }
            try { Bridge.Dispose(); } catch (Exception ex) { CrashLog.Write(ex, "видимость: освобождение ExternalEvent"); }
            try { AppDomain.CurrentDomain.SetData(PaneHostKey + ".Factory", null); AppDomain.CurrentDomain.SetData(PaneHostKey + ".RefreshView", null); AppDomain.CurrentDomain.SetData(PaneHostKey + ".Log", null); } catch { }
        }

        bool _paneRegistered, _dark;

        /// <summary>Фабрика содержимого для Revit (новое содержимое при каждом перевстраивании) + заполнить уже созданную панель.</summary>
        void AttachPane()
        {
            try
            {
                _paneRegistered = AppDomain.CurrentDomain.GetData(PaneHostKey + ".Show") is Action;
                _dark = FluentTheme.RevitDark();
                if(CommandStripSession.Enabled)return;
                AppDomain.CurrentDomain.SetData(PaneHostKey + ".Factory", (Func<System.Windows.FrameworkElement>)CreateView);
                AppDomain.CurrentDomain.SetData(PaneHostKey + ".Log", (Action<Exception>)(ex => CrashLog.Write(ex, "видимость: PaneHost")));
                AppDomain.CurrentDomain.SetData(PaneHostKey + ".RefreshView", (Action)(() => _view?.RequestRefresh()));
                (AppDomain.CurrentDomain.GetData(PaneHostKey + ".ResetContent") as Action)?.Invoke();
                (AppDomain.CurrentDomain.GetData(PaneHostKey + ".Refresh") as Action)?.Invoke();
            }
            catch (Exception ex) { CrashLog.Write(ex, "видимость: панель"); }
        }

        System.Windows.FrameworkElement CreateView()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(VisApp));
            var next = new VisPaneView(this, _dark);
            var old = _view;
            _view = next;
            old?.Detach();
            return next;
        }

        internal void PrepareStrip(UIApplication app)
        {
            if(_disposed)return;
            var doc=app.ActiveUIDocument?.Document;
            var view=ActiveView(app);
            if(!_stripDirty&&_stripSnapshot!=null&&
                Equals(_stripSnapshot.SourceDocument,doc)&&_stripSnapshot.SourceViewUid==view?.UniqueId)
            {
                // The native Revit control can change temporary mode without changing the active view.
                bool active=false,can=false;
                ReadTemporaryState(doc,view,out active,out can);
                if(_stripSnapshot.TemporaryPropertiesActive==active&&_stripSnapshot.CanChangeTemporaryProperties==can)return;
            }
            else TemporaryViewError="";
            // Read only in Idling / command API context, never in mouse hover.
            _stripDirty=false;
            var snap=Snapshot(app);
            _stripSnapshot=snap;
            _view?.Apply(snap,null);
        }
        internal VisPaneView CreateStripView(int group, bool full, double width, double height,
            System.Windows.Media.Brush surface,System.Windows.Media.Brush ink,System.Windows.Media.Brush muted,
            System.Windows.Media.Brush accent,System.Windows.Media.Brush selected,System.Windows.Media.Brush border)
        {
            if(_disposed||!Permissions.Allowed("VisPane"))throw new InvalidOperationException("Видимость недоступна.");
            var next=new VisPaneView(this,FluentTheme.RevitDark(),true,full,width,height,surface,ink,muted,accent,selected,border);
            _view?.Detach();_view=next;
            next.SelectStripGroup(group);
            next.SeedStrip(_stripDirty?new VisSnapshot{Problem="Обновление вида…"}:_stripSnapshot);
            return next;
        }
        internal void ShowStripSettings(System.Windows.Forms.IWin32Window owner)
        {
            var snap=_stripSnapshot;
            if(snap==null||_stripDirty)return;
            if(VisSettings.ShowDialog(owner,snap.Links.Select(x=>x.Name),snap.Model.Select(x=>x.Name),snap.Annot.Select(x=>x.Name)))
                _stripDirty=true;
        }
        internal void ReleaseStripView(VisPaneView view)
        {
            if(view==null)return;
            view.Detach();
            if(ReferenceEquals(_view,view))_view=null;
        }
        public bool HasPane => _paneRegistered||CommandStripSession.Enabled;

        public void ShowPane(UIApplication app)
        {
            if (_disposed) return;
            if(CommandStripSession.Enabled){CommandStripSession.Show(app,false);return;}
            if (!(AppDomain.CurrentDomain.GetData(PaneHostKey + ".Show") is Action show))
            {
                TaskDialog.Show("Фильтры и видимость", "PaneHost недоступен. Требуется перезапуск Revit.");
                return;
            }
            show();
        }

        /// <summary>Прочитать состояние вида и показать в панели.</summary>
        public void Refresh()
        {
            if (_disposed) return;
            if (!Bridge.TryRun(app =>
            {
                if (_disposed) return;
                var snap = Snapshot(app);
                var view = _view;
                view?.Post(() => view.Apply(snap, null));
            }, out var reason)) Reject(reason);
        }

        /// <summary>Выполнить действие с видом (в контексте Revit API), затем показать новое состояние; message — текст для строки состояния.</summary>
        public void Do(VisSnapshot expected, Func<UIApplication, string> action, Action<string> completed=null)
        {
            if (_disposed) return;
            if (!Bridge.TryRun(app =>
            {
                if (_disposed) return;
                string msg;
                try
                {
                    var doc = app.ActiveUIDocument?.Document;
                    var active = ActiveView(app);
                    if (expected == null || !expected.ViewOk || doc == null || active == null ||
                        expected.SourceDocument == null || !expected.SourceDocument.Equals(doc) ||
                        !string.Equals(expected.SourceViewUid, active.UniqueId, StringComparison.Ordinal))
                        msg = "Активная модель или вид изменились. Список обновлён; повторите действие.";
                    else if (!Permissions.Allowed("VisPane")) msg="Недостаточно прав.";
                    else msg = action(app);
                }
                catch (Exception ex) { msg = ex.Message; CrashLog.Write(ex, "видимость: действие"); }
                var snap = Snapshot(app);
                if(CommandStripSession.Enabled){_stripSnapshot=snap;_stripDirty=false;}
                var view = _view;
                view?.Post(() => view.Apply(snap, msg));
                if(CommandStripSession.Enabled)StripLocal.Log("VIS action "+(msg==null?"OK":"rejected/error")+" viewId="+(ActiveView(app)?.Id.Value.ToString()??"none"));
                completed?.Invoke(msg);
            }, out var reason)){Reject(reason);completed?.Invoke(reason);}
        }

        void Reject(string reason)
        {
            // Drop stale rows; a fresh snapshot is required before another model action.
            _stripDirty=true;
            var view = _view;
            view?.Post(() => { if (!_disposed) view.Apply(new VisSnapshot { Problem = reason }, null); });
        }

        // ------------------------------------------------------------ чтение состояния

        static View ActiveView(UIApplication app) => app.ActiveUIDocument?.ActiveGraphicalView;

        static bool Supported(View v) =>
            v != null && !v.IsTemplate && (v is ViewPlan || v is ViewSection || v is View3D || v.ViewType == ViewType.Elevation || v.ViewType == ViewType.Detail);

        private static void ReadTemporaryState(Document doc,View view,out bool active,out bool can)
        {
            active=false;can=false;
            if(doc==null||!Supported(view))return;
            try
            {
                active=view.IsTemporaryViewPropertiesModeEnabled();
                can=!doc.IsReadOnly&&(active||view.CanEnableTemporaryViewPropertiesMode());
            }
            catch{can=false;}
        }

        public static VisSnapshot Snapshot(UIApplication app)
        {
            var s = new VisSnapshot();
            try
            {
                var doc = app.ActiveUIDocument?.Document;
                var v = ActiveView(app);
                if (doc == null || v == null) { s.Problem = "Нет открытой модели."; return s; }
                s.ViewName = v.Name;
                s.SourceDocument=doc;s.SourceViewUid=v.UniqueId;
                if (!Supported(v)) { s.Problem = "Откройте план, разрез, фасад или 3D-вид."; return s; }
                s.SourceDocument = doc; s.SourceViewUid = v.UniqueId;
                s.ViewOk = true;
                s.Workshared = doc.IsWorkshared;
                s.IsTemp = TempOf(v) != null;
                ReadTemporaryState(doc,v,out s.TemporaryPropertiesActive,out s.CanChangeTemporaryProperties);
                if (v.ViewTemplateId != ElementId.InvalidElementId) s.Template = doc.GetElement(v.ViewTemplateId)?.Name ?? "";

                // связи
                bool linksCatHidden = false;
                try { linksCatHidden = v.GetCategoryHidden(new ElementId(BuiltInCategory.OST_RvtLinks)); } catch { }
                var wt = doc.IsWorkshared ? doc.GetWorksetTable() : null;
                var insts = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>().ToList();
                var counts = new Dictionary<string, int>();
                foreach (var inst in insts.OrderBy(i => doc.GetElement(i.GetTypeId())?.Name ?? i.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(i=>i.Id.Value))
                {
                    string name = doc.GetElement(inst.GetTypeId())?.Name ?? inst.Name;
                    counts[name] = counts.TryGetValue(name, out int c) ? c + 1 : 1;
                    var it = new VisItem { Id = inst.Id.Value, Name = counts[name] > 1 ? $"{name} (#{counts[name]})" : name };
                    try { it.On = !linksCatHidden && !inst.IsHidden(v); } catch { it.On = !linksCatHidden; }
                    if (wt != null)
                    {
                        it.WsId = inst.WorksetId.IntegerValue;
                        try { it.WsName = wt.GetWorkset(inst.WorksetId)?.Name ?? ""; } catch { }
                        try { it.WsOn = v.IsWorksetVisible(inst.WorksetId); } catch { }
                    }
                    s.Links.Add(it);
                }

                // категории, как в «Переопределении видимости/графики»
                foreach (Category c in doc.Settings.Categories)
                {
                    if (c == null || c.Parent != null) continue;
                    bool model = c.CategoryType == CategoryType.Model, annot = c.CategoryType == CategoryType.Annotation;
                    if (!model && !annot) continue;
                    try { if (!c.get_AllowsVisibilityControl(v)) continue; } catch { continue; }
                    if (c.Id.Value == (long)BuiltInCategory.OST_RvtLinks) continue;     // связи — на вкладке «Связи»
                    var it = new VisItem { Id = c.Id.Value, Name = c.Name };
                    try { it.On = !v.GetCategoryHidden(c.Id); } catch { }
                    (model ? s.Model : s.Annot).Add(it);
                }
                s.Model = s.Model.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                s.Annot = s.Annot.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

                // фильтры вида
                foreach (var id in v.GetFilters())
                {
                    var it = new VisItem { Id = id.Value, Name = doc.GetElement(id)?.Name ?? id.ToString() };
                    try { it.On = v.GetFilterVisibility(id); } catch { }
                    s.Filters.Add(it);
                }
            }
            catch (Exception ex) { s.ViewOk=false; s.Problem = "Не удалось прочитать вид: " + ex.Message; CrashLog.Write(ex, "видимость: чтение вида"); }
            return s;
        }

        // ------------------------------------------------------------ изменения (по одной операции на щелчок)

        static string InView(UIApplication app, string name, Action<Document, View> change)
        {
            var doc = app.ActiveUIDocument?.Document;
            var v = ActiveView(app);
            if (doc == null || !Supported(v)) return "Откройте план, разрез, фасад или 3D-вид.";
            using (var t = new Transaction(doc, name))
            {
                try
                {
                    if(t.Start()!=TransactionStatus.Started)return "Не удалось начать транзакцию на виде «"+v.Name+"».";
                    change(doc,v);
                    var status=t.Commit();
                    return status==TransactionStatus.Committed?null:"Изменение не подтверждено: "+status;
                }
                catch (Exception ex)
                {
                    if(t.GetStatus()==TransactionStatus.Started)t.RollBack();
                    CrashLog.Write(ex,"видимость: транзакция");
                    return "Вид «"+v.Name+"»: "+ex.Message;
                }
            }
        }

        public static string ToggleCategory(UIApplication app, long id) =>
            InView(app, "Видимость категории", (doc, v) => { var cid = new ElementId(id); v.SetCategoryHidden(cid, !v.GetCategoryHidden(cid)); });

        public static string ToggleFilter(UIApplication app, long id) =>
            InView(app, "Видимость фильтра", (doc, v) => { var fid = new ElementId(id); v.SetFilterVisibility(fid, !v.GetFilterVisibility(fid)); });

        public static string ToggleLink(UIApplication app, long id) =>
            InView(app, "Видимость связи", (doc, v) =>
            {
                var lid = new ElementId(id);
                var inst = doc.GetElement(lid);
                if (inst == null) return;
                var cat = new ElementId(BuiltInCategory.OST_RvtLinks);
                bool catHidden = v.GetCategoryHidden(cat);
                bool visible = !catHidden && !inst.IsHidden(v);
                if (visible) v.HideElements(new List<ElementId> { lid });
                else
                {
                    if (catHidden) v.SetCategoryHidden(cat, false);
                    if (inst.IsHidden(v)) v.UnhideElements(new List<ElementId> { lid });
                }
            });

        public static string ToggleWorkset(UIApplication app, long wsId) =>
            InView(app, "Рабочий набор связи на виде", (doc, v) =>
            {
                if (!doc.IsWorkshared) return;
                var ws = new WorksetId((int)wsId);
                v.SetWorksetVisibility(ws, v.IsWorksetVisible(ws) ? WorksetVisibility.Hidden : WorksetVisibility.Visible);
            });

        // ------------------------------------------------------------ полупрозрачность (временный вид)

        static readonly Guid TempSchemaGuid = new Guid("E2B7A95C-41D6-4C8E-9F3A-6D0B2C8E7A14");

        /// <summary>Временный вид плагина — UniqueId исходного вида; иначе null.</summary>
        static string TempOf(View v)
        {
            try
            {
                var s = Schema.Lookup(TempSchemaGuid);
                if (s == null) return null;
                var e = v.GetEntity(s);
                if (!e.IsValid()) return null;
                var of = e.Get<string>("Of");
                return string.IsNullOrEmpty(of) ? null : of;
            }
            catch { return null; }
        }

        // Recovery only for views created by older releases. Never create or delete views here.
        public static string ReturnFromLegacyView(UIApplication app)
        {
            var uidoc=app.ActiveUIDocument;
            var doc=uidoc?.Document;
            var view=uidoc?.ActiveGraphicalView;
            if(view==null)return "Нет активного вида.";
            var source=TempOf(view);
            if(source==null)return "Активный вид не является прежним временным видом.";
            var original=doc.GetElement(source) as View;
            if(original==null)return "Исходный вид не найден. Откройте нужный вид вручную.";
            uidoc.ActiveView=original;
            return "Открыт исходный вид. Прежняя копия сохранена; при необходимости удалите её вручную.";
        }
    }
}
