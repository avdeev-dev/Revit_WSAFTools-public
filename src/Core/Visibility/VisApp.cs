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
        public string Name = "", UniqueId = "";
        public bool On;                 // настройка видимости типа связи или рабочего набора на виде
        public bool Closed;             // рабочий набор закрыт; не меняем состояние открытия
        public long WsId;
        public string WsName = "";
        public bool WsOn;               // для связей — рабочий набор включён на виде
    }

    /// <summary>Состояние активного вида для панели (читается в контексте Revit API).</summary>
    internal sealed class VisSnapshot
    {
        public bool ViewOk, Workshared, IsTemp, TemporaryPropertiesActive, CanChangeTemporaryProperties;
        internal bool MeasurementView;
        public string ViewName = "", Template = "", Problem = "";
        // Identity only; the WPF thread never reads Revit objects. Rechecked inside ExternalEvent.
        internal Document SourceDocument;
        internal string SourceViewUid;
        public List<VisItem> Links = new List<VisItem>(), Worksets = new List<VisItem>(),
            Model = new List<VisItem>(), Annot = new List<VisItem>(), Filters = new List<VisItem>();
    }

    /// <summary>
    /// Служба панели «Фильтры и видимость»: чтение состояния вида и изменения — только через внешнее событие Revit (панель немодальная),
    /// подписка на смену вида и изменения модели (обновить панель). Один экземпляр на сеанс; при обновлении ядра прежний отписывается.
    /// </summary>
    internal sealed class VisApp : IDisposable
    {
        const string InstanceKey = "VKiPT.VisApp";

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

        private bool _measurementPending;
        // UI-thread only; active exclusively inside the accepted Revit callback.
        internal static bool MeasurementShortcutActive{get;private set;}
        internal static bool MeasurementShortcutsVisible()=>MeasurementShortcutPolicy.Visible(
            CommandStripSession.Enabled,CommandStripSession.MainMode,Permissions.Allowed("Measurement3D"));
        internal bool MeasurementShortcutReady()=>MeasurementShortcutPolicy.CanStart(
            MeasurementShortcutsVisible(),!_disposed&&!_stripDirty&&_stripSnapshot?.MeasurementView==true,_measurementPending);
        internal string RunMeasurementShortcut(int mode,bool settings,Func<bool> stillRequested)
        {
            if(!MeasurementShortcutPolicy.KnownMode(mode))
                return "Неизвестный режим быстрых измерений.";
            return RunMeasurementAction(stillRequested,app=>MeasurementSession.RunShortcut(app,mode,settings));
        }
        internal string ClearMeasurementShortcut(Func<bool> stillRequested)
            =>RunMeasurementAction(stillRequested,MeasurementSession.ClearShortcut);
        private string RunMeasurementAction(Func<bool> stillRequested,Action<UIApplication> action)
        {
            if(!MeasurementShortcutReady()||stillRequested==null||!stillRequested())
                return "Измерения доступны на активном 3D-виде проекта в режиме «ВКиПТ».";
            var expected=_stripSnapshot;_measurementPending=true;
            bool SameContext(UIApplication app)
            {
                var doc=app.ActiveUIDocument?.Document;
                var view=ActiveView(app);
                return doc!=null&&!doc.IsFamilyDocument&&view is View3D&&!view.IsTemplate&&
                    Equals(expected.SourceDocument,doc)&&expected.SourceViewUid==view.UniqueId;
            }
            if(!Bridge.TryRun(app=>{
                try
                {
                    if(_disposed||!stillRequested()||!MeasurementShortcutsVisible()||!SameContext(app))
                        throw new InvalidOperationException("Модель, вид или режим изменились. Повторите действие.");
                    // Read-only picking and clearing temporary graphics do not
                    // change the document layout. Keep validated rows in place.
                    // Native input may pump messages; suppress strip refresh and
                    // dispatch only inside this callback, not native layout safety hooks.
                    MeasurementShortcutActive=true;
                    if(!SameContext(app))throw new InvalidOperationException("Активный вид изменился. Повторите действие.");
                    action(app);
                }
                catch(Autodesk.Revit.Exceptions.OperationCanceledException){}
                catch(Exception ex)
                {
                    CrashLog.Write(ex,"мультилента: измерения 3D");
                    TaskDialog.Show("Измерения 3D",ex.Message);
                }
                finally{MeasurementShortcutActive=false;_measurementPending=false;CommandStripSession.RequestAdaptiveIdle();}
            },out var reason)){_measurementPending=false;return reason;}
            return null;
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
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _uiapp.ViewActivated -= _onView; } catch { }
            try { _uiapp.Application.DocumentChanged -= _onDoc; } catch { }
            try { _view?.Detach(); } catch { }
            try { Bridge.Dispose(); } catch (Exception ex) { CrashLog.Write(ex, "видимость: освобождение ExternalEvent"); }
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
            {
                _stripDirty=true;
                _view?.ReloadSettings();
            }
        }
        internal void ReleaseStripView(VisPaneView view)
        {
            if(view==null)return;
            view.Detach();
            if(ReferenceEquals(_view,view))_view=null;
        }
        public bool HasPane => CommandStripSession.Enabled;

        public void ShowPane(UIApplication app)
        {
            if (_disposed) return;
            CommandStripSession.Show(app,false);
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
            view?.Post(() => { if (!_disposed) view.Apply(new VisSnapshot { Problem = reason }, reason); });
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
                s.MeasurementView=v is View3D&&!v.IsTemplate&&!doc.IsFamilyDocument;
                if (!Supported(v)) { s.Problem = "Откройте план, разрез, фасад или 3D-вид."; return s; }
                s.SourceDocument = doc; s.SourceViewUid = v.UniqueId;
                s.ViewOk = true;
                s.Workshared = doc.IsWorkshared;
                s.IsTemp = TempOf(v) != null;
                ReadTemporaryState(doc,v,out s.TemporaryPropertiesActive,out s.CanChangeTemporaryProperties);
                if (v.ViewTemplateId != ElementId.InvalidElementId) s.Template = doc.GetElement(v.ViewTemplateId)?.Name ?? "";

                // связи: состояние верхней строки VG, а не дочернего экземпляра.
                bool linksCatHidden = false;
                try { linksCatHidden = v.GetCategoryHidden(new ElementId(BuiltInCategory.OST_RvtLinks)); } catch { }
                var counts = new Dictionary<string, int>();
                foreach (var link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>()
                    .Where(x => !x.IsNestedLink).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Id.Value))
                {
                    string name = link.Name;
                    counts[name] = counts.TryGetValue(name, out int c) ? c + 1 : 1;
                    var it = new VisItem { Id = link.Id.Value, UniqueId=link.UniqueId, Name = counts[name] > 1 ? $"{name} (#{counts[name]})" : name };
                    it.On = !link.IsHidden(v);
                    if (linksCatHidden) it.WsName = "Категория связанных файлов скрыта на виде.";
                    s.Links.Add(it);
                }

                // All user worksets in the host model, not just worksets that contain link instances.
                if(doc.IsWorkshared)
                {
                    foreach(Workset workset in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                    {
                        var item=new VisItem{Id=workset.Id.IntegerValue,Name=workset.Name,Closed=!workset.IsOpen};
                        item.On=WorksetOn(doc,v,workset.Id);
                        s.Worksets.Add(item);
                    }
                    s.Worksets=s.Worksets.OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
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
                    var filter=doc.GetElement(id);
                    var it = new VisItem { Id = id.Value, UniqueId=filter?.UniqueId??"", Name = filter?.Name ?? id.ToString() };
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
            if (doc.IsReadOnly) return "Модель доступна только для чтения.";
            string viewName=v.Name;
            using (var t = new Transaction(doc, name))
            {
                try
                {
                    if(t.Start()!=TransactionStatus.Started)return "Не удалось начать транзакцию на виде «"+viewName+"».";
                    var guard=ModelEditSafety.Attach(t);
                    change(doc,v);
                    var status=t.Commit();
                    return status==TransactionStatus.Committed?null:"Изменение не подтверждено: "+status+" "+guard.Reason;
                }
                catch (Exception ex)
                {
                    string rollback="";
                    try
                    {
                        if(t.GetStatus()==TransactionStatus.Started&&t.RollBack()!=TransactionStatus.RolledBack)
                            rollback=" Revit не подтвердил откат.";
                    }
                    catch(Exception recovery){rollback=" Revit не подтвердил откат.";CrashLog.Write(recovery,"видимость: откат");}
                    CrashLog.Write(ex,"видимость: транзакция");
                    return "Вид «"+viewName+"»: "+ex.Message+rollback;
                }
            }
        }

        public static string ToggleCategory(UIApplication app, long id) =>
            InView(app, "Видимость категории", (doc, v) => { var cid = new ElementId(id); v.SetCategoryHidden(cid, !v.GetCategoryHidden(cid)); });

        public static string ToggleFilter(UIApplication app, long id) =>
            InView(app, "Видимость фильтра", (doc, v) => { var fid = new ElementId(id); v.SetFilterVisibility(fid, !v.GetFilterVisibility(fid)); });

        public static string ToggleLink(UIApplication app, long id, bool visible) =>
            InView(app, "Видимость связанного файла", (doc, v) =>
            {
                var lid = new ElementId(id);
                var link = doc.GetElement(lid) as RevitLinkType;
                if (link == null || link.IsNestedLink) throw new InvalidOperationException("Связанный файл больше недоступен.");
                if (link.IsHidden(v) == visible)
                {
                    if (visible) v.UnhideElements(new List<ElementId> { lid });
                    else v.HideElements(new List<ElementId> { lid });
                }
                if (link.IsHidden(v) == visible)
                    throw new InvalidOperationException("Revit не изменил видимость типа связи. Проверьте шаблон вида.");
            });

        static bool WorksetOn(Document doc, View v, WorksetId id)
        {
            var state = v.GetWorksetVisibility(id);
            if (state == WorksetVisibility.Visible) return true;
            if (state == WorksetVisibility.Hidden) return false;
            return WorksetDefaultVisibilitySettings.GetWorksetDefaultVisibilitySettings(doc).IsWorksetVisible(id);
        }

        public static string ToggleWorkset(UIApplication app, long wsId, bool visible) =>
            InView(app, "Рабочий набор на виде", (doc, v) =>
            {
                if (!doc.IsWorkshared) throw new InvalidOperationException("Модель не является совместно используемой.");
                var ws = new WorksetId(checked((int)wsId));
                if (doc.GetWorksetTable().GetWorkset(ws) == null) throw new InvalidOperationException("Рабочий набор больше недоступен.");
                var desired = visible ? WorksetVisibility.Visible : WorksetVisibility.Hidden;
                if (v.GetWorksetVisibility(ws) != desired) v.SetWorksetVisibility(ws, desired);
                if (v.GetWorksetVisibility(ws) != desired)
                    throw new InvalidOperationException("Revit не изменил видимость рабочего набора. Проверьте шаблон вида.");
            });


        // A single reversible transaction over the exact filtered list the user
        // saw. Do() validates the active view and original document first.
        // Do not change global workset settings, link instances, templates,
        // unrelated categories, or filter definitions.
        internal static string SetGroupVisibility(UIApplication app,VisSnapshot expected,int group,long[] keys,bool visible)
            =>InView(app,visible?"Включить видимость группы":"Выключить видимость группы",(doc,v)=>{
                if(expected==null||keys==null||keys.Length==0)
                    throw new InvalidOperationException("Нет пунктов для изменения.");
                List<VisItem> source=group==0?expected.Model:group==1?expected.Annot:group==2?expected.Filters:
                    group==3?expected.Links:group==4?expected.Worksets:null;
                if(source==null)throw new InvalidOperationException("Неизвестный раздел видимости.");
                var entries=source.ToDictionary(x=>x.Id);
                var targets=keys.Distinct().Select(key=>{
                    if(!entries.TryGetValue(key,out var item))throw new InvalidOperationException("Список изменился. Обновите меню.");
                    return item;
                }).ToArray();
                if(group==3)
                {
                    var all=targets.Select(item=>{
                        var link=doc.GetElement(new ElementId(item.Id)) as RevitLinkType;
                        if(link==null||link.IsNestedLink||link.UniqueId!=item.UniqueId)
                            throw new InvalidOperationException("Связанный файл больше недоступен. Обновите список.");
                        return link;
                    }).ToList();
                    var ids=all.Where(link=>link.IsHidden(v)==visible).Select(link=>link.Id).ToList();
                    if(ids.Count>0){if(visible)v.UnhideElements(ids);else v.HideElements(ids);}
                    if(all.Any(link=>link.IsHidden(v)==visible))
                        throw new InvalidOperationException("Не все связи изменены. Проверьте шаблон вида.");
                    return;
                }
                var existingFilters=group==2?new HashSet<ElementId>(v.GetFilters()):null;
                foreach(var item in targets)
                {
                    if(group==4)
                    {
                        if(!doc.IsWorkshared)throw new InvalidOperationException("Модель без рабочих наборов.");
                        var id=new WorksetId(checked((int)item.Id));
                        var workset=doc.GetWorksetTable().GetWorkset(id);
                        if(workset==null||workset.Kind!=WorksetKind.UserWorkset||workset.Name!=item.Name)
                            throw new InvalidOperationException("Рабочий набор изменился. Обновите список.");
                        // Keep inherited settings if already in the desired state.
                        if(WorksetOn(doc,v,id)!=visible)
                            v.SetWorksetVisibility(id,visible?WorksetVisibility.Visible:WorksetVisibility.Hidden);
                        if(WorksetOn(doc,v,id)!=visible)
                            throw new InvalidOperationException("Revit не изменил видимость рабочего набора «"+item.Name+"».");
                    }
                    else if(group==2)
                    {
                        var id=new ElementId(item.Id);
                        if(!existingFilters.Contains(id)||doc.GetElement(id)?.UniqueId!=item.UniqueId)
                            throw new InvalidOperationException("Фильтр вида изменился. Обновите список.");
                        if(v.GetFilterVisibility(id)!=visible)v.SetFilterVisibility(id,visible);
                        if(v.GetFilterVisibility(id)!=visible)
                            throw new InvalidOperationException("Revit не изменил видимость фильтра «"+item.Name+"».");
                    }
                    else
                    {
                        var id=new ElementId(item.Id);
                        var category=Category.GetCategory(doc,id);
                        if(category==null||category.Parent!=null||category.CategoryType!=(group==0?CategoryType.Model:CategoryType.Annotation)||
                           item.Id==(long)BuiltInCategory.OST_RvtLinks||!category.get_AllowsVisibilityControl(v))
                            throw new InvalidOperationException("Категория больше недоступна: «"+item.Name+"».");
                        if(v.GetCategoryHidden(id)==visible)v.SetCategoryHidden(id,!visible);
                        if(v.GetCategoryHidden(id)==visible)
                            throw new InvalidOperationException("Revit не изменил видимость категории «"+item.Name+"».");
                    }
                }
            });

        // Experimental quick visibility. Collect only on explicit popup refresh/action, never on Idling.
        internal sealed class QuickVisibilityRow
        {
            internal string Name, UniqueId;
            internal long Id;
            internal int Count;
            internal bool On;
        }

        internal sealed class QuickVisibilityData
        {
            internal VisSnapshot Context;
            internal bool TemporaryActive, SystemsFilterActive;
            internal string ProjectScope;
            internal Dictionary<string,bool> ExtraProfileStates;
            internal Dictionary<string,int> WorksetProfileStates;
            internal List<QuickVisibilityRow> Rows = new List<QuickVisibilityRow>();
        }

        static void RequireQuickVisibility()
        {
            if (!CommandStripSession.Enabled || !Permissions.Allowed("VisPane"))
                throw new InvalidOperationException("Быстрая видимость недоступна: мультилента отключена или нет прав.");
        }

        // The filter contains only host element IDs, not linked instances.
        static readonly Guid QuickSystemsSchemaId=new Guid("D86C7829-39B2-4F6A-BF0C-B77A7925D038");
        static Schema QuickSystemsSchema()
        {
            var schema=Schema.Lookup(QuickSystemsSchemaId);
            if(schema!=null)return schema;
            var b=new SchemaBuilder(QuickSystemsSchemaId);
            b.SetSchemaName("WFAS_QuickSystemsFilter");b.SetReadAccessLevel(AccessLevel.Public);b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField("OwnerView",typeof(string));return b.Finish();
        }
        static List<SelectionFilterElement> OwnSystemFilters(Document doc,View v)
        {
            var schema=Schema.Lookup(QuickSystemsSchemaId);
            if(schema==null)return new List<SelectionFilterElement>();
            return v.GetFilters().Select(doc.GetElement).OfType<SelectionFilterElement>()
                .Where(x=>x.GetEntity(schema).IsValid()).ToList();
        }
        static void RemoveOwnSystemFilters(Document doc,View v)
        {
            var owned=OwnSystemFilters(doc,v);
            if(owned.Count==0)return;
            var ids=owned.Select(f=>f.Id).ToList();
            bool temporary=v.IsTemporaryViewPropertiesModeEnabled();
            foreach(var id in ids)v.RemoveFilter(id);
            doc.Regenerate();
            if(ids.Any(new HashSet<ElementId>(v.GetFilters()).Contains))
                throw new InvalidOperationException("Revit не снял прежний фильтр систем.");
            if(temporary||v.IsTemporaryViewPropertiesModeEnabled())return;

            // Re-read after the view writes. A copied or legacy filter may have the
            // schema without this view as its owner: detach it, keep its definition.
            var schema=Schema.Lookup(QuickSystemsSchemaId);
            var candidates=ids.Where(id=>{
                var filter=doc.GetElement(id) as SelectionFilterElement;
                if(filter==null||schema==null)return false;
                try
                {
                    var entity=filter.GetEntity(schema);
                    return entity.IsValid()&&entity.Get<string>("OwnerView")==v.UniqueId;
                }
                catch{return false;}
            }).ToList();
            if(candidates.Count==0)return;
            var shared=VisibilityOperationIndex.SharedReferences(candidates,
                new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                    .Where(other=>other.Id!=v.Id&&other.AreGraphicsOverridesAllowed())
                    .Select(other=>(Func<IEnumerable<ElementId>>)(()=>other.GetFilters())));
            var deletable=candidates.Where(id=>!shared.Contains(id)).ToList();
            if(deletable.Count==0)return;
            // Delete once, not as sequential writes over a stale reference index.
            // Any cascade or missing ID aborts the enclosing InView transaction.
            if(!VisibilityOperationIndex.ExactDeletion(deletable,doc.Delete(deletable)))
                throw new InvalidOperationException("Удаление фильтров систем затронуло другие элементы. Изменения отменены.");
        }
        static void RequireEditableSystemFilters(Document doc,View v)
        {
            if(v.IsTemporaryHideIsolateActive())
                throw new InvalidOperationException("На виде уже включена временная изоляция Revit. Сначала отключите её штатной кнопкой Revit.");
            if(!v.AreGraphicsOverridesAllowed())throw new InvalidOperationException("На виде недоступны фильтры.");
            var template=doc.GetElement(v.ViewTemplateId) as View;
            var parameter=new ElementId(BuiltInParameter.VIS_GRAPHICS_FILTERS);
            if(template!=null&&template.GetTemplateParameterIds().Contains(parameter)&&
                !template.GetNonControlledTemplateParameterIds().Contains(parameter)&&!v.IsTemporaryViewPropertiesModeEnabled())
                throw new InvalidOperationException("Фильтры контролирует шаблон вида. Включите «Временный вид» либо разрешите фильтры в настройках шаблона.");
        }
        static readonly BuiltInCategory[] QuickSystemCategories={
            BuiltInCategory.OST_PipeCurves,BuiltInCategory.OST_PipeFitting,
            BuiltInCategory.OST_PipeAccessory,BuiltInCategory.OST_PipeInsulations,
            BuiltInCategory.OST_PlumbingFixtures,BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_FlexPipeCurves
        };
        static IEnumerable<string> SystemTokens(string value)=>(value??"").Split(new[]{',',';', '/', '\n','\r'},StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>x.Trim()).Where(x=>x.Length>0);
        // A single, read-only membership scan over one document and view. Cache only
        // completed strings (no Connector, MEPSystem, Document/event state) and create
        // a new reader after regeneration/reset and for every later API callback.
        sealed class SystemHintScan
        {
            readonly Document doc;
            readonly VisibilityOperationMemo<ElementId,HashSet<string>> sourceNames=new VisibilityOperationMemo<ElementId,HashSet<string>>();
            readonly VisibilityOperationMemo<ElementId,HashSet<string>> systemNames=new VisibilityOperationMemo<ElementId,HashSet<string>>();
            readonly VisibilityOperationMemo<ElementId,string[]> typeNames=new VisibilityOperationMemo<ElementId,string[]>();
            internal SystemHintScan(Document doc){this.doc=doc;}
            internal HashSet<string> SystemHints(Element e)
            {
                if(e is InsulationLiningBase insulation)
                {
                    var host=insulation.HostElementId;
                    return sourceNames.Get(host,()=>ReadSource(doc.GetElement(host)));
                }
                return sourceNames.Get(e.Id,()=>ReadSource(e));
            }
            static IEnumerable<string> Abbreviation(Element x)=>SystemTokens(x?.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString());
            HashSet<string> ReadSource(Element source)
            {
                var result=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
                if(source==null)return result;
                result.UnionWith(Abbreviation(source));
                var manager=source is MEPCurve curve?curve.ConnectorManager:(source as FamilyInstance)?.MEPModel?.ConnectorManager;
                if(manager!=null)
                    foreach(Connector connector in manager.Connectors)
                    {
                        if(connector.Domain!=Domain.DomainPiping||connector.ConnectorType==ConnectorType.Logical)continue;
                        var system=connector.MEPSystem;
                        if(system==null)continue;
                        var id=system.Id;
                        // Invalid/transient IDs are not safe memo keys for distinct systems.
                        result.UnionWith(id==ElementId.InvalidElementId?ReadSystem(system):systemNames.Get(id,()=>ReadSystem(system)));
                    }
                return result;
            }
            HashSet<string> ReadSystem(MEPSystem system)
            {
                var names=new HashSet<string>(Abbreviation(system),StringComparer.CurrentCultureIgnoreCase);
                var id=system.GetTypeId();
                names.UnionWith(id==ElementId.InvalidElementId?ReadType(id):typeNames.Get(id,()=>ReadType(id)));
                return names;
            }
            string[] ReadType(ElementId id)
            {
                var type=doc.GetElement(id);
                return Abbreviation(type).Concat(SystemTokens(type?.get_Parameter(BuiltInParameter.RBS_SYSTEM_ABBREVIATION_PARAM)?.AsString())).ToArray();
            }
        }
        static List<Element> QuickSystemElements(Document doc,View v,bool includeOwnHidden)
        {
            var filter=new ElementMulticategoryFilter(QuickSystemCategories.ToList());
            var elements=new FilteredElementCollector(doc,v.Id).WhereElementIsNotElementType().WherePasses(filter).ToElements().ToList();
            if(includeOwnHidden)
                foreach(var id in OwnSystemFilters(doc,v).SelectMany(x=>x.GetElementIds()).Distinct())
                    if(doc.GetElement(id) is Element e&&e.Category!=null&&QuickSystemCategories.Any(c=>(long)c==e.Category.Id.Value))
                        elements.Add(e);
            return elements.GroupBy(x=>x.Id).Select(x=>x.First()).Where(e=>e.Category?.Id.Value!=(long)BuiltInCategory.OST_MechanicalEquipment||
                ((e as FamilyInstance)?.MEPModel?.ConnectorManager?.Connectors.Cast<Connector>().Any(c=>c.Domain==Domain.DomainPiping)??false)).ToList();
        }
        static Dictionary<string,List<ElementId>> CollectQuickSystems(Document doc, View v)
        {
            var result=new Dictionary<string,List<ElementId>>(StringComparer.CurrentCultureIgnoreCase);
            var scan=new SystemHintScan(doc);
            foreach(var e in QuickSystemElements(doc,v,true))
                foreach(var name in scan.SystemHints(e))
                {
                    if(!result.TryGetValue(name,out var ids))result[name]=ids=new List<ElementId>();
                    ids.Add(e.Id);
                }
            return result;
        }

        internal void ReadQuickVisibility(bool systems, Action<QuickVisibilityData,string> completed)
        {
            if (_disposed) { completed(null,"Служба видимости закрыта."); return; }
            if (!Bridge.TryRun(app=>{
                QuickVisibilityData data=null;
                string error=null;
                try
                {
                    RequireQuickVisibility();
                    if (_disposed) throw new InvalidOperationException("Служба видимости закрыта.");
                    var doc=app.ActiveUIDocument?.Document;
                    var v=ActiveView(app);
                    if (doc==null || !Supported(v)) throw new InvalidOperationException("Откройте план, разрез или 3D-вид.");
                    if (doc.IsReadOnly) throw new InvalidOperationException("Модель доступна только для чтения.");
                    data=new QuickVisibilityData { Context=new VisSnapshot {
                        SourceDocument=doc, SourceViewUid=v.UniqueId, ViewName=v.Name, ViewOk=true
                    }};
                    if (systems)
                    {
                        data.TemporaryActive=v.IsTemporaryHideIsolateActive();
                        data.SystemsFilterActive=OwnSystemFilters(doc,v).Count>0;
                        if(!data.TemporaryActive)
                            data.Rows=CollectQuickSystems(doc,v).Select(x=>new QuickVisibilityRow{
                                Name=x.Key,Count=x.Value.Count
                            }).OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
                    }
                    else
                    {
                        data.ProjectScope=doc.ProjectInformation?.UniqueId;
                        data.Rows=new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>()
                            .Where(x=>!x.IsNestedLink).OrderBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase)
                            .ThenBy(x=>x.Id.Value).Select(x=>new QuickVisibilityRow {
                                Name=x.Name, Id=x.Id.Value, UniqueId=x.UniqueId, On=!x.IsHidden(v)
                            }).ToList();
                        try { data.ExtraProfileStates=ReadExtraProfileStates(doc,v); }
                        catch(Exception ex) { CrashLog.Write(ex,"профили: категории и фильтры недоступны"); }
                        try { data.WorksetProfileStates=ReadWorksetProfileStates(doc,v); }
                        catch(Exception ex) { data.WorksetProfileStates=null;CrashLog.Write(ex,"профили: рабочие наборы недоступны"); }
                    }
                }
                catch(Exception ex) { data=null; error=ex.Message; CrashLog.Write(ex,"быстрая видимость: чтение"); }
                completed(data,error);
            },out var reason)) completed(null,reason);
        }

        internal void ApplyQuickSystems(QuickVisibilityData expected, string[] selected, bool isolate, bool reset, Action<string> completed)
        {
            if (_disposed) { completed("Служба видимости закрыта."); return; }
            Do(expected?.Context, app=>{
                RequireQuickVisibility();
                return InView(app,"WFAS: фильтр видимости систем",(doc,v)=>{
                    RequireEditableSystemFilters(doc,v);
                    if((OwnSystemFilters(doc,v).Count>0)!=expected.SystemsFilterActive)
                        throw new InvalidOperationException("Состояние фильтра изменилось. Обновите список.");
                    RemoveOwnSystemFilters(doc,v);
                    if(reset)return;
                    var names=new HashSet<string>(selected??Array.Empty<string>(),StringComparer.CurrentCultureIgnoreCase);
                    if(names.Count==0)throw new InvalidOperationException("Выберите хотя бы одну систему.");
                    doc.Regenerate();
                    var elements=QuickSystemElements(doc,v,false);
                    var scan=new SystemHintScan(doc);
                    var membership=elements.Select(e=>new{Element=e,Names=scan.SystemHints(e)}).ToList();
                    var available=new HashSet<string>(membership.SelectMany(x=>x.Names),StringComparer.CurrentCultureIgnoreCase);
                    if(!names.IsSubsetOf(available))
                        throw new InvalidOperationException("Состав систем изменился. Обновите список.");
                    var ids=membership.Where(x=>isolate?!x.Names.Overlaps(names):x.Names.Overlaps(names))
                        .Select(x=>x.Element.Id).Distinct().ToList();
                    if(ids.Any(id=>doc.GetElement(id).GroupId!=ElementId.InvalidElementId))
                        throw new InvalidOperationException("В выборке есть элементы группы. Фильтр не применён, чтобы не скрыть группу целиком.");
                    if(ids.Count==0)return;
                    string caption=string.Join(", ",names.OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase));
                    foreach(char c in new[]{'\\',':','{','}','[',']','|',';','<','>','?','~'})caption=caption.Replace(c,'_');
                    if(caption.Length>100)caption=caption.Substring(0,100);
                    string prefix=(isolate?"3_ВК_Только система ":"3_ВК_Скрыть система ")+caption;
                    var existing=new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(FilterElement)).Cast<FilterElement>().Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
                    string name=prefix;int suffix=2;
                    while(existing.Contains(name))name=prefix+" ("+suffix++ +")";
                    var filter=SelectionFilterElement.Create(doc,name);
                    var entity=new Entity(QuickSystemsSchema());entity.Set<string>("OwnerView",v.UniqueId);filter.SetEntity(entity);
                    filter.SetElementIds(ids);v.AddFilter(filter.Id);v.SetFilterVisibility(filter.Id,false);
                    if(v.GetFilterVisibility(filter.Id))throw new InvalidOperationException("Revit не применил фильтр систем.");
                });
            },completed);
        }

        internal void ApplyQuickLinks(QuickVisibilityData expected, long[] selected, bool visible, Action<string> completed)
        {
            if (_disposed) { completed("Служба видимости закрыта."); return; }
            Do(expected?.Context, app=>{
                RequireQuickVisibility();
                return InView(app,"WFAS: видимость группы связей",(doc,v)=>{
                    if (selected==null || selected.Length==0) throw new InvalidOperationException("Выберите связанные файлы.");
                    var ids=new List<ElementId>();
                    foreach(var key in selected.Distinct())
                    {
                        var id=new ElementId(key);
                        var link=doc.GetElement(id) as RevitLinkType;
                        if (link==null || link.IsNestedLink || !expected.Rows.Any(x=>x.Id==key&&x.UniqueId==link.UniqueId)) throw new InvalidOperationException("Связанный файл больше недоступен. Обновите список.");
                        if (link.IsHidden(v)==visible) ids.Add(id);
                    }
                    if (ids.Count>0)
                    {
                        if (visible) v.UnhideElements(ids); else v.HideElements(ids);
                    }
                    foreach(var key in selected)
                    {
                        var link=doc.GetElement(new ElementId(key)) as RevitLinkType;
                        if (link==null || link.IsHidden(v)==visible)
                            throw new InvalidOperationException("Revit не применил видимость группы. Проверьте шаблон вида.");
                    }
                });
            },completed);
        }




        // Only top-level categories that Revit allows on this view and already attached
        // filters. No creation/removal of filters or changes to graphics/template definitions.
        static Dictionary<string,bool> ReadExtraProfileStates(Document doc,View v)
        {
            var states=new Dictionary<string,bool>(StringComparer.Ordinal);
            foreach(Category c in doc.Settings.Categories)
            {
                if(c==null||c.Parent!=null||
                    (c.CategoryType!=CategoryType.Model&&c.CategoryType!=CategoryType.Annotation)||
                    c.Id.Value==(long)BuiltInCategory.OST_RvtLinks||!c.get_AllowsVisibilityControl(v))continue;
                states.Add("C:"+c.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),!v.GetCategoryHidden(c.Id));
            }
            foreach(var id in v.GetFilters())
            {
                var f=doc.GetElement(id);
                if(f==null)throw new InvalidOperationException("Фильтр вида недоступен.");
                states.Add("F:"+f.UniqueId,v.GetFilterVisibility(id));
            }
            return states;
        }


        static int WorksetVisibilityCode(WorksetVisibility state)
        {
            switch(state)
            {
                case WorksetVisibility.Visible:return 0;
                case WorksetVisibility.Hidden:return 1;
                case WorksetVisibility.UseGlobalSetting:return 2;
                default:throw new InvalidOperationException("Неизвестное состояние видимости рабочего набора.");
            }
        }
        static WorksetVisibility WorksetVisibilityFromCode(int state)
        {
            switch(state)
            {
                case 0:return WorksetVisibility.Visible;
                case 1:return WorksetVisibility.Hidden;
                case 2:return WorksetVisibility.UseGlobalSetting;
                default:throw new InvalidOperationException("Повреждено сохранённое состояние рабочего набора.");
            }
        }
        static Dictionary<string,int> ReadWorksetProfileStates(Document doc,View v)
        {
            if(!doc.IsWorkshared)return null;
            var result=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach(Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                result.Add(ws.Id.IntegerValue.ToString(System.Globalization.CultureInfo.InvariantCulture),WorksetVisibilityCode(v.GetWorksetVisibility(ws.Id)));
            return result;
        }

        internal void ApplyLinkProfile(QuickVisibilityData expected, LinkVisibilityPreset profile, Func<bool> stillRequested, Action<string> completed)
        {
            if (_disposed) { completed("Служба видимости закрыта."); return; }
            Do(expected?.Context,app=>{
                RequireQuickVisibility();
                if(!stillRequested())return "Запрос отменён.";
                return InView(app,"WFAS: профиль видимости",(doc,v)=>{
                    if(profile==null || !profile.Profile || string.IsNullOrEmpty(profile.Scope) ||
                        profile.Scope!=expected.ProjectScope || profile.Scope!=doc.ProjectInformation?.UniqueId)
                        throw new InvalidOperationException("Профиль относится к другой модели.");
                    if(!v.IsTemporaryViewPropertiesModeEnabled())
                        throw new InvalidOperationException("Включите «Временный вид» перед применением профиля.");
                    var links=new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>()
                        .Where(x=>!x.IsNestedLink).ToDictionary(x=>x.UniqueId,StringComparer.Ordinal);
                    bool extended=profile.States.Keys.Any(x=>x.StartsWith("C:",StringComparison.Ordinal)||x.StartsWith("F:",StringComparison.Ordinal));
                    var extra=extended?ReadExtraProfileStates(doc,v):new Dictionary<string,bool>(StringComparer.Ordinal);
                    if(!LinkVisibilityPresets.ExactMembers(profile,links.Keys.Concat(extra.Keys)))
                        throw new InvalidOperationException("Часть сохранённых связей, категорий или фильтров недоступна на этом виде. Операция отменена.");
                    var worksets=new Dictionary<string,WorksetId>(StringComparer.Ordinal);
                    if(profile.WorksetStates.Count>0)
                    {
                        if(!doc.IsWorkshared)throw new InvalidOperationException("Профиль содержит рабочие наборы, но модель больше не является совместной.");
                        foreach(Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                            worksets.Add(ws.Id.IntegerValue.ToString(System.Globalization.CultureInfo.InvariantCulture),ws.Id);
                        if(!LinkVisibilityPresets.ExactWorksets(profile,worksets.Keys))
                            throw new InvalidOperationException("Часть сохранённых рабочих наборов отсутствует. Операция отменена.");
                    }
                    // Unknown/new members are deliberately left unchanged.
                    var hide=new List<ElementId>();
                    var show=new List<ElementId>();
                    foreach(var state in profile.States)
                    {
                        if(links.TryGetValue(state.Key,out var link))
                        {
                            if(link.IsHidden(v)==state.Value)(state.Value?show:hide).Add(link.Id);
                        }
                        else if(state.Key.StartsWith("C:",StringComparison.Ordinal))
                        {
                            if(extra[state.Key]!=state.Value)
                                v.SetCategoryHidden(new ElementId(long.Parse(state.Key.Substring(2),System.Globalization.CultureInfo.InvariantCulture)),!state.Value);
                        }
                        else if(state.Key.StartsWith("F:",StringComparison.Ordinal))
                        {
                            var filter=doc.GetElement(state.Key.Substring(2));
                            if(filter==null)throw new InvalidOperationException("Фильтр больше недоступен.");
                            if(extra[state.Key]!=state.Value)v.SetFilterVisibility(filter.Id,state.Value);
                        }
                        else throw new InvalidOperationException("Неизвестный тип сохранённого состояния.");
                    }
                    if(hide.Count>0)v.HideElements(hide);
                    if(show.Count>0)v.UnhideElements(show);
                    foreach(var state in profile.WorksetStates)
                    {
                        var id=worksets[state.Key];
                        var desired=WorksetVisibilityFromCode(state.Value);
                        if(v.GetWorksetVisibility(id)!=desired)v.SetWorksetVisibility(id,desired);
                    }
                    var verified=extended?ReadExtraProfileStates(doc,v):extra;
                    if(profile.States.Any(x=>links.TryGetValue(x.Key,out var link)?link.IsHidden(v)==x.Value:
                        !verified.TryGetValue(x.Key,out var actual)||actual!=x.Value))
                        throw new InvalidOperationException("Revit не применил профиль полностью. Операция отменена.");
                    if(profile.WorksetStates.Any(x=>WorksetVisibilityCode(v.GetWorksetVisibility(worksets[x.Key]))!=x.Value))
                        throw new InvalidOperationException("Revit не применил видимость рабочих наборов полностью. Операция отменена.");
                });
            },completed);
        }


        internal sealed class QuickViewRow
        {
            internal string UniqueId, Name, Kind;
        }

        internal sealed class QuickViewData
        {
            internal VisSnapshot Context;
            internal string ProjectScope;
            internal List<QuickViewRow> Rows = new List<QuickViewRow>();
        }

        internal void ReadQuickViews(Action<QuickViewData,string> completed)
        {
            if (_disposed) { completed(null,"Служба видимости закрыта."); return; }
            if (!Bridge.TryRun(app=>{
                QuickViewData data=null; string error=null;
                try
                {
                    RequireQuickVisibility();
                    if (_disposed) throw new InvalidOperationException("Служба видимости закрыта.");
                    var doc=app.ActiveUIDocument?.Document;
                    var v=ActiveView(app);
                    if (doc==null || v==null) throw new InvalidOperationException("Откройте модель.");
                    data=new QuickViewData{ProjectScope=doc.ProjectInformation?.UniqueId,Context=new VisSnapshot{
                        SourceDocument=doc,SourceViewUid=v.UniqueId,ViewName=v.Name,ViewOk=true}};
                    data.Rows=new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                        .Where(x=>Supported(x)&&(!(x is View3D three)||!three.IsPerspective))
                        .Select(x=>new QuickViewRow{UniqueId=x.UniqueId,Name=x.Name,Kind=QuickViewKind(x)})
                        .OrderBy(x=>x.Kind,StringComparer.CurrentCultureIgnoreCase)
                        .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
                }
                catch(Exception ex){data=null;error=ex.Message;CrashLog.Write(ex,"мультилента: виды");}
                completed(data,error);
            },out var reason)) completed(null,reason);
        }

        static string QuickViewKind(View v)
        {
            if(v is View3D)return "3D";
            if(v.ViewType==ViewType.Elevation)return "Фасад";
            if(v.ViewType==ViewType.Detail)return "Узел";
            if(v is ViewSection)return "Разрез";
            if(v is ViewPlan)return "План";
            return v.ViewType.ToString();
        }

        internal void OpenQuickView(QuickViewData expected, QuickViewRow row, Func<bool> stillRequested, Action<string> completed)
        {
            if (_disposed) { completed("Служба видимости закрыта."); return; }
            if (!Bridge.TryRun(app=>{
                string error=null;
                try
                {
                    RequireQuickVisibility();
                    if(_disposed||!stillRequested())throw new InvalidOperationException("Запрос отменён.");
                    var ui=app.ActiveUIDocument;var doc=ui?.Document;var active=ActiveView(app);
                    if(expected?.Context==null||doc==null||active==null||
                       !Equals(expected.Context.SourceDocument,doc)||expected.Context.SourceViewUid!=active.UniqueId||
                       expected.ProjectScope!=doc.ProjectInformation?.UniqueId)
                        throw new InvalidOperationException("Модель или вид изменились. Обновите список.");
                    if(row==null||!expected.Rows.Contains(row))throw new InvalidOperationException("Вид не найден.");
                    var target=doc.GetElement(row.UniqueId) as View;
                    if(!Supported(target)||(target is View3D three&&three.IsPerspective))
                        throw new InvalidOperationException("Вид удалён или недоступен.");
                    if(doc.IsModifiable)throw new InvalidOperationException("Завершите текущую операцию Revit.");
                    if(active.Id!=target.Id)
                    {
                        CommandStripSession.PauseAdaptiveForContext();
                        ui.RequestViewChange(target);
                    }
                }
                catch(Exception ex){error=ex.Message;CrashLog.Write(ex,"мультилента: переход к виду");}
                completed(error);
            },out var reason)) completed(reason);
        }

        internal sealed class QuickSelectionData
        {
            internal VisSnapshot Context;
            internal long[] Ids=Array.Empty<long>();
            internal string[] Systems=Array.Empty<string>();
            internal string[] Lines=Array.Empty<string>();
            internal bool CanSelectSystems;
            internal QuickCommandData Commands;
        }

        static string QuickSystemName(Element e) =>
            e?.get_Parameter(BuiltInParameter.RBS_DUCT_PIPE_SYSTEM_ABBREVIATION_PARAM)?.AsString()?.Trim();

        static string FormatQuickMm(double value) =>
            UnitUtils.ConvertFromInternalUnits(value,UnitTypeId.Millimeters).ToString("0.#",System.Globalization.CultureInfo.CurrentCulture)+" мм";


        static bool QuickBoxCandidate(FamilyInstance fi,BoxCorrectOptions options)
        {
            if(fi==null||fi.Category==null||fi.Category.Id.Value!=(long)BuiltInCategory.OST_GenericModel)return false;
            if(!string.IsNullOrWhiteSpace(options.Symbol)&&
                (fi.Symbol==null||fi.Symbol.FamilyName+" : "+fi.Symbol.Name!=options.Symbol))return false;
            bool WritableLength(string name)
            {
                var p=string.IsNullOrWhiteSpace(name)?null:fi.LookupParameter(name.Trim());
                return p!=null&&!p.IsReadOnly&&p.StorageType==StorageType.Double;
            }
            return WritableLength(options.PW)&&WritableLength(options.PD)&&WritableLength(options.PH);
        }

        static bool IsQuickPipeNetworkElement(Element e)
        {
            if(e?.Category==null)return false;
            long id=e.Category.Id.Value;
            return id==(long)BuiltInCategory.OST_PipeCurves||id==(long)BuiltInCategory.OST_PipeFitting||
                id==(long)BuiltInCategory.OST_PipeAccessory;
        }

        static bool IsQuickPipeTag(Element e)
        {
            if(e?.Category==null)return false;
            long id=e.Category.Id.Value;
            return id==(long)BuiltInCategory.OST_PipeTags||id==(long)BuiltInCategory.OST_PipeFittingTags||
                id==(long)BuiltInCategory.OST_PipeAccessoryTags||id==(long)BuiltInCategory.OST_MultiCategoryTags||
                id==(long)BuiltInCategory.OST_GenericModelTags||id==(long)BuiltInCategory.OST_MechanicalEquipmentTags||
                id==(long)BuiltInCategory.OST_PlumbingFixtureTags;
        }

        static QuickCommandData ReadContextCommands(UIApplication app,VisSnapshot context,long[] selected,Element[] elements)
        {
            var result=new QuickCommandData{Context=context,ExpectedSelectionIds=selected};
            bool pipes=elements.Any(IsQuickPipeNetworkElement);
            BoxCorrectOptions options=null;
            try { options=BoxCorrectOptions.Load(); } catch(Exception ex) { CrashLog.Write(ex,"контекст: настройки боксов"); }
            int boxes=options==null?0:elements.OfType<FamilyInstance>().Count(x=>QuickBoxCandidate(x,options));
            bool tags=elements.Any(IsQuickPipeTag);
            var allowed=new HashSet<string>(VKiPT.Utilities.Shared.QuickContextPolicy.ForSelection(pipes,boxes>0,boxes>=2,tags),StringComparer.Ordinal);
            if(allowed.Count==0)return result;
            foreach(var group in QuickCommandButtons(app).Where(x=>allowed.Contains(x.Item3.Name)).GroupBy(x=>x.Item3.Name,StringComparer.Ordinal))
            {
                if(group.Count()!=1)continue;
                var row=DescribeQuickCommand(app,group.First());
                if(row.Available)result.Rows.Add(row);
            }
            return result;
        }

        internal void ReadQuickSelection(Action<QuickSelectionData,string> completed)
        {
            if(_disposed){completed(null,"Служба видимости закрыта.");return;}
            if(!Bridge.TryRun(app=>{
                QuickSelectionData data=null;string error=null;
                try
                {
                    RequireQuickVisibility();
                    if(_disposed)throw new InvalidOperationException("Служба видимости закрыта.");
                    var ui=app.ActiveUIDocument;var doc=ui?.Document;var view=ActiveView(app);
                    if(doc==null||!Supported(view))throw new InvalidOperationException("Откройте план, разрез или 3D-вид.");
                    var ids=ui.Selection.GetElementIds().ToArray();
                    data=new QuickSelectionData{Context=new VisSnapshot{SourceDocument=doc,SourceViewUid=view.UniqueId,ViewName=view.Name,ViewOk=true},
                        Ids=ids.Select(x=>x.Value).OrderBy(x=>x).ToArray()};
                    var lines=new List<string>{"Выбрано элементов: "+ids.Length};
                    if(ids.Length>5000)
                        lines.Add("Для подробной информации выделите не более 5000 элементов.");
                    else
                    {
                        var elements=ids.Select(doc.GetElement).Where(x=>x!=null).ToArray();
                        data.Commands=ReadContextCommands(app,data.Context,data.Ids,elements);
                        foreach(var g in elements.GroupBy(x=>x.Category?.Name??"Без категории").OrderByDescending(x=>x.Count()).Take(12))
                            lines.Add(g.Key+": "+g.Count());
                        var pipes=elements.OfType<Autodesk.Revit.DB.Plumbing.Pipe>().ToArray();
                        var names=elements.Select(QuickSystemName).Where(x=>!string.IsNullOrWhiteSpace(x))
                            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(x=>x,StringComparer.CurrentCultureIgnoreCase).ToArray();
                        data.Systems=names;
                        if(names.Length>0)lines.Add("Системы: "+string.Join(", ",names.Take(20))+(names.Length>20?"…":""));
                        data.CanSelectSystems=elements.Length>0&&names.Length>0&&elements.All(e=>
                            !string.IsNullOrWhiteSpace(QuickSystemName(e))&&e.Category!=null&&
                            (e.Category.Id.Value==(long)BuiltInCategory.OST_PipeCurves||
                             e.Category.Id.Value==(long)BuiltInCategory.OST_PipeFitting||
                             e.Category.Id.Value==(long)BuiltInCategory.OST_PipeAccessory));
                        if(pipes.Length>0)
                        {
                            var diameters=pipes.Select(x=>x.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM))
                                .Where(x=>x!=null&&x.StorageType==StorageType.Double)
                                .Select(x=>FormatQuickMm(x.AsDouble())).Distinct().Take(20).ToArray();
                            if(diameters.Length>0)lines.Add("Диаметры труб: "+string.Join("; ",diameters));
                        }
                        if(elements.Length==1 && pipes.Length==1 && pipes[0].Location is LocationCurve lc)
                        {
                            var a=lc.Curve.GetEndPoint(0);var b=lc.Curve.GetEndPoint(1);
                            lines.Add("Z оси, внутреннее начало: "+FormatQuickMm(a.Z)+" → "+FormatQuickMm(b.Z));
                            var horizontal=Math.Sqrt(Math.Pow(b.X-a.X,2)+Math.Pow(b.Y-a.Y,2));
                            lines.Add(horizontal>1e-9?"Модуль уклона: "+(Math.Abs(b.Z-a.Z)/horizontal*100).ToString("0.###")+" %":"Вертикальный участок");
                        }
                    }
                    data.Lines=lines.ToArray();
                }
                catch(Exception ex){data=null;error=ex.Message;CrashLog.Write(ex,"мультилента: выделение");}
                completed(data,error);
            },out var reason)) completed(null,reason);
        }

        internal void ExpandQuickSelection(QuickSelectionData expected, Func<bool> stillRequested, Action<string> completed)
        {
            if(_disposed){completed("Служба видимости закрыта.");return;}
            if(!Bridge.TryRun(app=>{
                string error=null;
                try
                {
                    RequireQuickVisibility();
                    if(_disposed||!stillRequested())throw new InvalidOperationException("Запрос отменён.");
                    var ui=app.ActiveUIDocument;var doc=ui?.Document;var v=ActiveView(app);
                    if(expected?.Context==null||doc==null||!Supported(v)||
                        !Equals(expected.Context.SourceDocument,doc)||expected.Context.SourceViewUid!=v.UniqueId||
                        !ui.Selection.GetElementIds().Select(x=>x.Value).OrderBy(x=>x).SequenceEqual(expected.Ids))
                        throw new InvalidOperationException("Вид или выделение изменились. Обновите сведения.");
                    if(!expected.CanSelectSystems||v.IsTemporaryHideIsolateActive())
                        throw new InvalidOperationException("Недоступно для текущего выделения или временной изоляции.");
                    var names=expected.Ids.Select(id=>QuickSystemName(doc.GetElement(new ElementId(id))))
                        .Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
                    if(!new HashSet<string>(names,StringComparer.CurrentCultureIgnoreCase).SetEquals(expected.Systems))
                        throw new InvalidOperationException("Системы изменились. Обновите сведения.");
                    var fresh=CollectQuickSystems(doc,v);
                    if(names.Any(x=>!fresh.ContainsKey(x)))throw new InvalidOperationException("Система недоступна на виде.");
                    var hiddenIds=new HashSet<ElementId>(OwnSystemFilters(doc,v).Where(x=>!v.GetFilterVisibility(x.Id)).SelectMany(x=>x.GetElementIds()));
                    var ids=names.SelectMany(x=>fresh[x]).Distinct().Where(id=>!hiddenIds.Contains(id)).Take(5001).ToList();
                    if(ids.Count==0||ids.Count>5000)throw new InvalidOperationException("Для безопасного выделения требуется от 1 до 5000 элементов.");
                    ui.Selection.SetElementIds(ids);
                }
                catch(Exception ex){error=ex.Message;CrashLog.Write(ex,"мультилента: выделение систем");}
                completed(error);
            },out var reason)) completed(reason);
        }

        internal sealed class QuickCommandRow
        {
            internal string Id, Panel, Parent, Caption, Description, ClassName, Reason;
            internal bool Available;
        }

        internal sealed class QuickCommandData
        {
            internal VisSnapshot Context;
            internal long[] ExpectedSelectionIds;
            internal List<QuickCommandRow> Rows = new List<QuickCommandRow>();
        }

        const string QuickCommandTab = "ВКиПТ Утилиты";

        // Inspect only live, registered WFAS ribbon controls in the current mode.
        // No private Loader reflection, no direct IExternalCommand.Execute, no fallback
        // to a different command if Revit does not recognize the exact identity.
        static bool QuickCommandAllowed(PushButton button)
        {
            if (button == null || !button.Visible || !Permissions.ButtonAllowed(button.Name) ||
                string.IsNullOrEmpty(button.Name) || !button.Name.StartsWith("VKiPT_",StringComparison.Ordinal) ||
                string.IsNullOrEmpty(button.ClassName) || !button.ClassName.StartsWith("VKiPT.Utilities.Loader.",StringComparison.Ordinal))
                return false;
            if (!(AppDomain.CurrentDomain.GetData("VKiPT.ButtonAllowed") is Func<string,bool> allowed) || !allowed(button.Name))
                return false;
            var key=VKiPT.Utilities.Shared.FeatureKeys.Normalize(button.ClassName);
            return Permissions.Allowed(key) &&
                !VKiPT.Utilities.Shared.FeatureKeys.Service.Contains(key) &&
                !new[]{"Tasks","VisPane","MultiStripSettings","About","Rollback","UpdateCheck",
                    "FeatureAccess","QatSettings","RibbonSettings","LogSend"}.Contains(key,StringComparer.OrdinalIgnoreCase);
        }

        static IEnumerable<Tuple<string,string,PushButton>> QuickCommandButtons(UIApplication app)
        {
            foreach (var panel in app.GetRibbonPanels(QuickCommandTab))
            {
                if (!panel.Visible) continue;
                foreach (var item in panel.GetItems())
                {
                    if (!item.Visible) continue;
                    if (item is PulldownButton menu)
                    {
                        if (!menu.Enabled) continue;
                        foreach (var child in menu.GetItems())
                            if (QuickCommandAllowed(child)) yield return Tuple.Create(panel.Name,menu.Name,child);
                    }
                    else if (item is PushButton push && QuickCommandAllowed(push))
                        yield return Tuple.Create(panel.Name,"",push);
                }
            }
        }

        static RevitCommandId ResolveQuickCommand(QuickCommandRow row)
        {
            // Exact journal-style command identifiers from the registered tab/panel/button/class.
            // A menu child may have its own parent in the journal path. Refuse ambiguity.
            var prefix="CustomCtrl_%CustomCtrl_%"+QuickCommandTab+"%"+row.Panel+"%";
            var tail=row.Id+":"+row.ClassName;
            var candidates=new List<string>{prefix+tail};
            if (!string.IsNullOrEmpty(row.Parent)) candidates.Add(prefix+row.Parent+"%"+tail);
            var found=new Dictionary<uint,RevitCommandId>();
            foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
            {
                try
                {
                    var id=RevitCommandId.LookupCommandId(candidate);
                    if (id!=null) found[id.Id]=id;
                }
                catch (Exception) { /* absent in this Revit build */ }
            }
            return found.Count==1?found.Values.First():null;
        }

        static QuickCommandRow DescribeQuickCommand(UIApplication app, Tuple<string,string,PushButton> entry)
        {
            var button=entry.Item3;
            var row=new QuickCommandRow {
                Id=button.Name, Panel=entry.Item1, Parent=entry.Item2,
                ClassName=button.ClassName,
                Caption=(button.ItemText??button.Name).Replace("\r","").Replace("\n"," ").Trim(),
                Description=button.ToolTip??""
            };
            if (AppDomain.CurrentDomain.GetData("VKiPT.RibbonTips") is Dictionary<string,string> tips &&
                tips.TryGetValue(row.Id,out var tip) && !string.IsNullOrWhiteSpace(tip)) row.Description=tip;
            if (!button.Enabled || !button.IsEnabledByContext)
            {
                row.Reason="Команда недоступна в текущем контексте Revit.";
                return row;
            }
            var id=ResolveQuickCommand(row);
            if (id==null)
            {
                row.Reason="Revit не распознал точный идентификатор команды. Запустите её с обычной ленты.";
                return row;
            }
            try { row.Available=app.CanPostCommand(id); }
            catch(Exception) { row.Available=false; }
            if (!row.Available) row.Reason="Revit сейчас не разрешает запуск этой команды.";
            return row;
        }

        internal void ReadQuickCommands(Action<QuickCommandData,string> completed)
        {
            if (_disposed) { completed(null,"Служба видимости закрыта."); return; }
            if (!Bridge.TryRun(app=>{
                QuickCommandData result=null;
                string error=null;
                try
                {
                    RequireQuickVisibility();
                    if (_disposed) throw new InvalidOperationException("Служба видимости закрыта.");
                    var doc=app.ActiveUIDocument?.Document;
                    var v=ActiveView(app);
                    if (doc==null || !Supported(v)) throw new InvalidOperationException("Откройте графический вид.");
                    result=new QuickCommandData { Context=new VisSnapshot {
                        SourceDocument=doc, SourceViewUid=v.UniqueId, ViewName=v.Name, ViewOk=true
                    }};
                    foreach (var group in QuickCommandButtons(app).GroupBy(x=>x.Item3.Name,StringComparer.Ordinal))
                    {
                        // An ambiguous native name is not offered for execution.
                        if (group.Count()!=1) continue;
                        result.Rows.Add(DescribeQuickCommand(app,group.First()));
                    }
                }
                catch (Exception ex) { result=null;error=ex.Message;CrashLog.Write(ex,"мультилента: каталог команд"); }
                completed(result,error);
            },out var reason)) completed(null,reason);
        }

        internal void PostQuickCommand(QuickCommandData expected, QuickCommandRow row, Func<bool> stillRequested, Action<string> completed)
        {
            if (_disposed) { completed("Служба видимости закрыта."); return; }
            if (!Bridge.TryRun(app=>{
                string error=null;
                try
                {
                    RequireQuickVisibility();
                    if (_disposed || !stillRequested()) throw new InvalidOperationException("Запрос отменён.");
                    var doc=app.ActiveUIDocument?.Document;
                    var v=ActiveView(app);
                    if (expected?.Context==null || doc==null || !Supported(v) ||
                        !Equals(expected.Context.SourceDocument,doc) ||
                        expected.Context.SourceViewUid!=v.UniqueId)
                        throw new InvalidOperationException("Модель или вид изменились. Обновите список.");
                    if (row==null || !expected.Rows.Contains(row)) throw new InvalidOperationException("Команда не найдена.");
                    if(expected.ExpectedSelectionIds!=null&&
                        !app.ActiveUIDocument.Selection.GetElementIds().Select(x=>x.Value).OrderBy(x=>x).SequenceEqual(expected.ExpectedSelectionIds))
                        throw new InvalidOperationException("Выделение изменилось. Обновите контекст перед запуском команды.");
                    var matches=QuickCommandButtons(app).Where(x=>x.Item3.Name==row.Id &&
                        x.Item1==row.Panel && x.Item2==row.Parent && x.Item3.ClassName==row.ClassName).ToList();
                    if (matches.Count!=1) throw new InvalidOperationException("Кнопка больше недоступна в текущем режиме.");
                    var fresh=DescribeQuickCommand(app,matches[0]);
                    if (!fresh.Available) throw new InvalidOperationException(fresh.Reason);
                    var id=ResolveQuickCommand(fresh);
                    if (id==null || !app.CanPostCommand(id))
                        throw new InvalidOperationException("Revit сейчас не разрешает запуск этой команды.");
                    if(!CommandStripSession.SuspendAdaptiveForNativeOperation())throw new InvalidOperationException("Не удалось безопасно снять мультиленту. Перезапустите Revit.");
                    app.PostCommand(id);
                    // Posting is not proof of successful command execution in Revit.
                    StripLocal.Log("Quick command posted: "+row.Id);
                }
                catch (Exception ex) { error=ex.Message;CrashLog.Write(ex,"мультилента: запуск команды"); }
                completed(error);
            },out var reason)) completed(reason);
        }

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
            CommandStripSession.PauseAdaptiveForContext();
            uidoc.ActiveView=original;
            return "Открыт исходный вид. Прежняя копия сохранена; при необходимости удалите её вручную.";
        }
    }
}
