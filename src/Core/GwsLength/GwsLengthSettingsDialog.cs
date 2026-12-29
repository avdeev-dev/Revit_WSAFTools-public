using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Autodesk.Revit.DB;
using Panel = System.Windows.Controls.Panel;
using Grid = System.Windows.Controls.Grid;
using VKiPT.Utilities;

namespace VKiPT.Utilities.GwsLength
{
    internal sealed class GwsLengthSettingsDialog
    {
        readonly Document hostDoc;
        readonly IList<GwsModelSource> sources;
        readonly GwsLengthSettings settings;
        readonly FluentDialog dialog;
        readonly Dictionary<string, CheckBox> arChecks = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        readonly Dictionary<string, CheckBox> krChecks = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        readonly List<GwsFamilyEditor> familyEditors = new List<GwsFamilyEditor>();
        readonly StackPanel familyList = new StackPanel();
        readonly StackPanel root = new StackPanel();
        readonly ContentControl pageHost = new ContentControl();
        readonly UIElement[] pages = new UIElement[4];
        readonly FluentNumberField searchRadius, maxLength, shaftHeight, slabGap, obstacleGap, gridStep, shaftRiseStart;
        readonly CheckBox useShaftInitialDrop, showCompliantRoutes;
        readonly FluentNumberField washbasinDrop, sinkDrop, bathDrop, showerDrop;
        readonly FluentNumberField roomProbe, floorProbe, floorDepth, slabSearch;
        readonly CheckBox drawAll, walls, structuralColumns, columns, genericModels, slabs;
        readonly TextBox materialKeywords;
        TextBlock schemeShaftText, schemeGapText, schemeDropText, schemeInitialDropText, schemeFormula, initialDropPreview;
        System.Windows.Shapes.Polyline schemeShaftRoute;
        bool familyListDirty = true;

        internal GwsLengthSettingsDialog(IntPtr owner, Document hostDoc, IList<GwsModelSource> sources, GwsLengthSettings settings)
        {
            this.hostDoc = hostDoc;
            this.sources = sources ?? new List<GwsModelSource>();
            this.settings = settings;
            dialog = new FluentDialog(owner, "Расчёт длины ГВС от шахты — настройки", 860, 760, 720, 600);
            BuildSourcesPage();
            pages[1] = BuildFamiliesPage();
            BuildCalculationPage(out searchRadius, out maxLength, out shaftHeight, out slabGap,
                out obstacleGap, out gridStep, out washbasinDrop, out sinkDrop, out bathDrop, out showerDrop,
                out roomProbe, out floorProbe, out floorDepth, out slabSearch, out drawAll, out walls, out structuralColumns, out columns, out genericModels, out slabs, out materialKeywords, out useShaftInitialDrop, out shaftRiseStart, out showCompliantRoutes);
            pages[3] = BuildSchemePage();
            shaftHeight.Box.TextChanged += (s, e) => UpdateSchemeShaft();
            shaftRiseStart.Box.TextChanged += (s, e) => UpdateSchemeShaft();
            useShaftInitialDrop.Checked += (s, e) => UpdateSchemeShaft();
            useShaftInitialDrop.Unchecked += (s, e) => UpdateSchemeShaft();
            slabGap.Box.TextChanged += (s, e) => UpdateSchemeGap();
            BindDefaultDrop(washbasinDrop, v => settings.WashbasinDropMm = v);
            BindDefaultDrop(sinkDrop, v => settings.SinkDropMm = v);
            BindDefaultDrop(bathDrop, v => settings.BathDropMm = v);
            BindDefaultDrop(showerDrop, v => settings.ShowerTrayDropMm = v);
            UpdateSchemeShaft(); UpdateSchemeGap(); UpdateSchemeDrop();
            BuildShell();
        }

        internal bool ShowDialog() => dialog.ShowDialog() == true;

        void BuildShell()
        {
            root.Margin = new Thickness(0);
            root.Children.Add(dialog.Text("Проверка ГВС в пределах одной квартиры. Сначала выберите связи АР/КР и семейства сантехнического оборудования.", 12, dialog.Muted));
            var tabs = new FluentChoice(dialog, new[] { "Источники", "Приборы", "Расчёт", "Схема" }, 0);
            tabs.Margin = new Thickness(0, 8, 0, 8);
            root.Children.Add(tabs);
            var border = new Border { Background = dialog.Card, BorderBrush = dialog.BorderBrushSoft, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Child = pageHost };
            root.Children.Add(border);
            pageHost.Content = pages[0];
            tabs.Changed += index =>
            {
                if (index == 1 && familyListDirty) RefreshFamilies();
                pageHost.Content = pages[index];
            };
            dialog.SetBody(dialog.Scroll(root));
            dialog.SetActions("Сохранить и продолжить", Commit);
        }

        void BuildSourcesPage()
        {
            var page = new StackPanel();
            page.Children.Add(dialog.Text("Выберите экземпляры связанных моделей. Связи АР используются для помещений, сантехнических приборов и УЧП; связи КР — для низа перекрытий и конструктивных препятствий.", 12, dialog.Muted));
            page.Children.Add(SectionTitle("Модели АР"));
            page.Children.Add(dialog.Text("Помещения и параметризация лотов, сантехническое оборудование, верх пола.", 11, dialog.Muted));
            var ar = new StackPanel();
            foreach (var src in sources)
            {
                bool selected = settings.ArSourceKeys.Count > 0
                    ? settings.ArSourceKeys.Contains(src.Key)
                    : LooksLike(src.DisplayName, "АР", "AR");
                var cb = dialog.Check(src.DisplayName, selected);
                cb.ToolTip = src.Doc?.Title ?? src.DisplayName;
                arChecks[src.Key] = cb;
                cb.Checked += (s, e) => familyListDirty = true;
                cb.Unchecked += (s, e) => familyListDirty = true;
                ar.Children.Add(cb);
            }
            if (sources.Count == 0) ar.Children.Add(dialog.Text("Загруженные связанные модели не найдены.", 12, dialog.Muted));
            var arScroll = dialog.Scroll(ar); arScroll.MaxHeight = 180; page.Children.Add(dialog.Panel(arScroll));

            page.Children.Add(SectionTitle("Модели КР"));
            page.Children.Add(dialog.Text("Нижняя грань перекрытия и железобетонные стены, колонны и пилоны.", 11, dialog.Muted));
            var kr = new StackPanel();
            foreach (var src in sources)
            {
                bool selected = settings.KrSourceKeys.Count > 0
                    ? settings.KrSourceKeys.Contains(src.Key)
                    : LooksLike(src.DisplayName, "КР", "KR");
                var cb = dialog.Check(src.DisplayName, selected);
                cb.ToolTip = src.Doc?.Title ?? src.DisplayName;
                krChecks[src.Key] = cb;
                kr.Children.Add(cb);
            }
            if (sources.Count == 0) kr.Children.Add(dialog.Text("Нет доступных связей КР.", 12, dialog.Muted));
            var krScroll = dialog.Scroll(kr); krScroll.MaxHeight = 180; page.Children.Add(dialog.Panel(krScroll));
            page.Children.Add(dialog.Text("Если одна и та же модель вставлена несколько раз, каждая связь показывается отдельно и учитывает собственную трансформацию.", 11, dialog.Muted));
            pages[0] = page;
        }

        UIElement BuildFamiliesPage()
        {
            var page = new DockPanel();
            var top = new StackPanel();
            top.Children.Add(dialog.Text("Семейства собираются из выбранных моделей АР по категории Revit «Сантехническое оборудование». Отметьте только те, которым требуется ГВС.", 12, dialog.Muted));
            top.Children.Add(dialog.Text("Для каждого семейства задаются тип прибора и высота подключения от УЧП. Высоту можно изменить индивидуально.", 11, dialog.Muted));
            DockPanel.SetDock(top, Dock.Top);
            page.Children.Add(top);
            page.Children.Add(familyList); // The shell already provides vertical scrolling.
            return page;
        }

        void RefreshFamilies()
        {
            if (familyEditors.Count > 0) settings.Families = familyEditors.Select(x => x.Read()).ToList();
            familyList.Children.Clear();
            familyEditors.Clear();
            var found = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var src in SelectedArSources())
            {
                try
                {
                    foreach (Element e in new FilteredElementCollector(src.Doc)
                        .OfCategory(BuiltInCategory.OST_PlumbingFixtures).WhereElementIsNotElementType())
                    {
                        string family = null;
                        if (e is FamilyInstance fi) family = fi.Symbol?.Family?.Name;
                        if (string.IsNullOrWhiteSpace(family))
                            family = e.get_Parameter(BuiltInParameter.ELEM_FAMILY_PARAM)?.AsString();
                        if (!string.IsNullOrWhiteSpace(family)) found.Add(family.Trim());
                    }
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("WFAS GWS family scan: " + ex); }
            }

            var saved = settings.Families.GroupBy(x => x.FamilyName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
            foreach (string family in found)
            {
                GwsFamilyRule rule;
                if (!saved.TryGetValue(family, out rule))
                {
                    FixtureKind kind = GwsLengthSettings.InferKind(family);
                    rule = new GwsFamilyRule { FamilyName = family, Enabled = false, Kind = kind, DropMm = settings.DefaultDrop(kind) };
                }
                familyEditors.Add(new GwsFamilyEditor(dialog, familyList, rule, settings));
            }
            if (found.Count == 0)
                familyList.Children.Add(dialog.Text("Семейства не найдены. Проверьте выбранные связи АР и наличие загруженных сантехнических приборов.", 12, dialog.Muted));
            familyListDirty = false;
        }

        void BuildCalculationPage(out FluentNumberField sr, out FluentNumberField ml, out FluentNumberField sh,
            out FluentNumberField sg, out FluentNumberField og, out FluentNumberField gs,
            out FluentNumberField wb, out FluentNumberField sk, out FluentNumberField bt, out FluentNumberField dr,
            out FluentNumberField rp, out FluentNumberField fp, out FluentNumberField fd, out FluentNumberField ss,
            out CheckBox all, out CheckBox useWalls, out CheckBox useStructuralColumns, out CheckBox useColumns,
            out CheckBox useGenericModels, out CheckBox useSlabs, out TextBox keywords,
            out CheckBox initialDropEnabled, out FluentNumberField initialDrop, out CheckBox compliant)
        {
            var page = new StackPanel();
            page.Children.Add(dialog.Text("Все расстояния задаются в миллиметрах. Круг радиусом 12 000 мм — только предварительный отбор; окончательная проверка учитывает полную длину и обход препятствий.", 12, dialog.Muted));
            var fields = new WrapPanel();
            sr = NumberCard(fields, "Радиус предварительного поиска", settings.SearchRadiusMm, 1000, 50000);
            ml = NumberCard(fields, "Максимальная длина трассы", settings.MaxRouteLengthMm, 1000, 50000);
            sh = NumberCard(fields, "Подключение к шахте от УЧП", settings.ShaftConnectionMm, 200, 5000);
            sg = NumberCard(fields, "Отступ от низа перекрытия", settings.SlabClearanceMm, 0, 500);
            og = NumberCard(fields, "Зазор от препятствий", settings.ObstacleClearanceMm, 0, 1000);
            gs = NumberCard(fields, "Шаг старого сеточного поиска (не используется)", settings.GridStepMm, 25, 500);
            page.Children.Add(SectionTitle("Основные параметры"));
            page.Children.Add(fields);

            page.Children.Add(SectionTitle("Разводка от водомерного узла"));
            var initial = new StackPanel();
            initialDropEnabled = dialog.Check("Учитывать опуск от водомерного узла", settings.UseShaftInitialDrop);
            initial.Children.Add(initialDropEnabled);
            var initialFields = new WrapPanel();
            initialDrop = NumberCard(initialFields, "Начало подъёма от УЧП, мм", settings.ShaftRiseStartMm, 0, 5000);
            initial.Children.Add(initialFields);
            initialDropPreview = dialog.Text("", 12, dialog.Ink);
            initial.Children.Add(initialDropPreview);
            initial.Children.Add(dialog.Text("Начало подъёма задаётся независимо от флажка. При включении в общую длину дополнительно входит разница между высотой узла и началом подъёма.", 11, dialog.Muted));
            page.Children.Add(dialog.Panel(initial));

            page.Children.Add(SectionTitle("Высота подключения сантехнических приборов от УЧП"));
            var drops = new WrapPanel();
            wb = NumberCard(drops, "Умывальник", settings.WashbasinDropMm, 100, 2500);
            sk = NumberCard(drops, "Раковина", settings.SinkDropMm, 100, 2500);
            bt = NumberCard(drops, "Ванна", settings.BathDropMm, 100, 2500);
            dr = NumberCard(drops, "Душевой поддон", settings.ShowerTrayDropMm, 100, 2500);
            page.Children.Add(drops);

            page.Children.Add(SectionTitle("Диапазоны геометрического поиска"));
            var ranges = new WrapPanel();
            rp = NumberCard(ranges, "Высота точки помещения над УЧП", settings.RoomProbeMm, 50, 1500);
            fp = NumberCard(ranges, "Смещение поиска пола вверх", settings.FloorProbeAboveMm, 50, 3000);
            fd = NumberCard(ranges, "Глубина поиска УЧП вниз", settings.FloorSearchDepthMm, 1000, 30000);
            ss = NumberCard(ranges, "Высота поиска перекрытия вверх", settings.SlabSearchHeightMm, 1000, 30000);
            page.Children.Add(ranges);

            page.Children.Add(SectionTitle("Обход препятствий"));
            var opts = new WrapPanel();
            useWalls = dialog.Check("Железобетонные стены", settings.UseWalls);
            useStructuralColumns = dialog.Check("Несущие колонны", settings.UseStructuralColumns);
            useColumns = dialog.Check("Колонны", settings.UseColumns);
            useGenericModels = dialog.Check("Обобщённые модели (пилоны)", settings.UseGenericModels);
            useSlabs = dialog.Check("Перекрытия", settings.UseSlabsAsObstacles);
            foreach (var cb in new[] { useWalls, useStructuralColumns, useColumns, useGenericModels, useSlabs }) opts.Children.Add(cb);
            page.Children.Add(opts);
            page.Children.Add(dialog.Text("Шахты распознаются по имени семейства, типа или экземпляра («шахт», «shaft») независимо от материала. Материал остальных препятствий (одно из слов в имени материала). Для колонн без назначенного материала используется категория как консервативный признак.", 11, dialog.Muted));
            keywords = dialog.Edit(settings.ConcreteKeywords, 240);
            page.Children.Add(keywords);
            page.Children.Add(SectionTitle("Отображение результатов"));
            compliant = dialog.Check("Показывать допустимые маршруты зелёным", settings.ShowCompliantRoutes);
            page.Children.Add(compliant);
            all = dialog.Check("Показывать все назначенные приборы (без дублирования шахт)", settings.DrawAllRoutes);
            page.Children.Add(all);
            page.Children.Add(dialog.Text("По умолчанию — трасса к самому дальнему назначенному прибору каждой шахты. Каждый неназначенный прибор отмечается выноской без ложной трассы. Зелёный — допустимо; красный — доказанное превышение от указанной шахты; оранжевый — неопределённость.",11,dialog.Muted));
            pages[2] = page;
        }

        UIElement BuildSchemePage()
        {
            var page = new StackPanel();
            page.Children.Add(dialog.Text("Расчётная схема. Красная линия — трасса ГВС; вертикальные участки включаются в общую длину, хотя на плане отображается её горизонтальная проекция.", 12, dialog.Muted));
            var canvas = new Canvas { Width = 700, Height = 330, Background = dialog.Surface, ClipToBounds = true };
            void AddLine(double x1, double y1, double x2, double y2, Brush brush, double thickness)
            {
                var l = new System.Windows.Shapes.Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = thickness };
                canvas.Children.Add(l);
            }
            TextBlock AddText(string text, double x, double y, Brush brush = null, double size = 12)
            {
                var t = dialog.Text(text, size, brush ?? dialog.Ink);
                Canvas.SetLeft(t, x); Canvas.SetTop(t, y); canvas.Children.Add(t); return t;
            }
            Brush red = SystemParameters.HighContrast ? dialog.Accent : new SolidColorBrush(System.Windows.Media.Color.FromRgb(220, 55, 55));
            Brush grey = SystemParameters.HighContrast ? dialog.Muted : new SolidColorBrush(System.Windows.Media.Color.FromRgb(135, 145, 155));
            AddLine(45, 70, 650, 70, grey, 3);
            AddLine(45, 265, 650, 265, grey, 3);
            AddLine(110, 70, 110, 265, grey, 2);
            AddLine(540, 70, 540, 265, grey, 2);
            schemeShaftRoute = new System.Windows.Shapes.Polyline { Stroke = red, StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round };
            canvas.Children.Add(schemeShaftRoute);
            AddLine(540, 95, 540, 205, red, 4);
            AddLine(100, 225, 120, 225, red, 3);
            AddLine(530, 205, 550, 205, red, 3);
            AddText("Перекрытие", 560, 55, dialog.Muted);
            AddText("УЧП", 560, 250, dialog.Muted);
            AddText("Шахта ГВС", 35, 285);
            AddText("Сантехнический прибор", 475, 285);
            schemeShaftText = AddText("", 155, 125, red);
            schemeInitialDropText = AddText("", 155, 168, red);
            AddText("Горизонтальный участок", 250, 72, red);
            schemeGapText = AddText("Отступ: " + settings.SlabClearanceMm.ToString("0", CultureInfo.CurrentCulture) + " мм", 550, 105, red);
            // Keep the schematic coordinates immutable, but scale the complete diagram
            // down to the actual viewport. Put the potentially very long values outside
            // the drawing so they cannot collide with the pipe or the floor label.
            var responsiveScheme = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            page.Children.Add(new Border { Background = dialog.Card, BorderBrush = dialog.BorderBrushSoft, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = responsiveScheme });
            schemeDropText = dialog.Text("Опуск: по типу прибора", 12, red);
            schemeDropText.Margin = new Thickness(3, 5, 3, 5);
            page.Children.Add(schemeDropText);
            schemeFormula = dialog.Text("", 12);
            page.Children.Add(schemeFormula);
            page.Children.Add(dialog.Text("Маршрут идёт по кратчайшим прямым отрезкам под любым углом. При препятствии ищется обход. Шахты категории «Обобщённые модели» из всех загруженных связей и основной модели обходятся независимо от выбора АР/КР. Если путь не найден, выводится только выноска.", 11, dialog.Muted));
            return page;
        }

        void BindDefaultDrop(FluentNumberField field, Action<double> update)
        {
            field.Box.TextChanged += (s, e) =>
            {
                if (field.TryRead(out double value)) update(value);
                UpdateSchemeDrop();
            };
        }

        void UpdateSchemeShaft()
        {
            bool enabled = useShaftInitialDrop.IsChecked == true;
            double height = shaftHeight.TryRead(out double h) ? h : settings.ShaftConnectionMm;
            double riseStart = shaftRiseStart.TryRead(out double d) ? d : settings.ShaftRiseStartMm;
            double drop = enabled ? height-riseStart : 0;
            bool valid = !enabled || drop>=0;
            if(initialDropPreview!=null)
                initialDropPreview.Text = !valid ? "Начало подъёма выше водомерного узла; опуск невозможен." :
                    "Учитываемый опуск: "+drop.ToString("0",CultureInfo.CurrentCulture)+" мм";
            if (schemeShaftText != null)
                schemeShaftText.Text = "Водомерный узел: +" + height.ToString("0", CultureInfo.CurrentCulture) + " мм от УЧП";
            if (schemeInitialDropText != null)
                schemeInitialDropText.Text = "Начало подъёма: +" + riseStart.ToString("0", CultureInfo.CurrentCulture) + " мм\n" +
                    (!valid ? "Некорректная отметка начала подъёма" : "Учитываемый опуск: " + drop.ToString("0",CultureInfo.CurrentCulture)+" мм");
            if (schemeShaftRoute != null)
                schemeShaftRoute.Points = enabled && valid && drop > 0
                    ? new PointCollection { new System.Windows.Point(110,185), new System.Windows.Point(110,225), new System.Windows.Point(140,225), new System.Windows.Point(140,95), new System.Windows.Point(540,95) }
                    : new PointCollection { new System.Windows.Point(110,225), new System.Windows.Point(110,95), new System.Windows.Point(540,95) };
            if (schemeFormula != null)
                schemeFormula.Text = enabled
                    ? "Подъём = отметка трассы − (УЧП шахты + высота начала подъёма). Первоначальный опуск = высота узла − высота начала подъёма. Общая длина = первоначальный опуск + подъём + горизонталь + опуск к прибору."
                    : "Подъём = отметка трассы − (УЧП шахты + высота начала подъёма). Общая длина = подъём + горизонталь + опуск к прибору. Первоначальный опуск не учитывается.";
        }

        void UpdateSchemeGap()
        {
            if (schemeGapText != null && slabGap.TryRead(out double value))
                schemeGapText.Text = "Отступ: " + value.ToString("0", CultureInfo.CurrentCulture) + " мм";
        }

        void UpdateSchemeDrop()
        {
            if (schemeDropText == null) return;
            string Value(FluentNumberField f, double fallback) =>
                f.TryRead(out double value) ? value.ToString("0", CultureInfo.CurrentCulture) : fallback.ToString("0", CultureInfo.CurrentCulture);
            schemeDropText.Text = "Опуск: умыв. " + Value(washbasinDrop, settings.WashbasinDropMm) +
                " / раков. " + Value(sinkDrop, settings.SinkDropMm) +
                " / ванна " + Value(bathDrop, settings.BathDropMm) +
                " / душ " + Value(showerDrop, settings.ShowerTrayDropMm) + " мм";
        }

        FluentNumberField NumberCard(Panel host, string label, double value, double min, double max)
        {
            var panel = new StackPanel { Width = 195, Margin = new Thickness(3) };
            var field = new FluentNumberField(dialog, panel, label, value, min, max);
            host.Children.Add(dialog.Panel(panel));
            return field;
        }

        Border SectionTitle(string text)
        {
            var t = dialog.Text(text, 13, dialog.Ink); t.FontWeight = FontWeights.SemiBold;
            return new Border { Child = t, Margin = new Thickness(3, 10, 3, 4), Padding = new Thickness(2, 4, 2, 2) };
        }

        bool Commit()
        {
            var ar = SelectedArSources().Select(x => x.Key).Distinct(StringComparer.Ordinal).ToList();
            var kr = SelectedKrSources().Select(x => x.Key).Distinct(StringComparer.Ordinal).ToList();
            if (ar.Count == 0) { Warn("Выберите хотя бы одну связанную модель АР."); return false; }
            if (kr.Count == 0) { Warn("Выберите хотя бы одну связанную модель КР."); return false; }
            if (familyListDirty) RefreshFamilies();
            var selected = familyEditors.Select(x => x.Read()).Where(x => x != null).ToList();
            if (!selected.Any(x => x.Enabled)) { Warn("Отметьте хотя бы одно семейство сантехнического оборудования, которому требуется ГВС."); return false; }

            if (!searchRadius.Validate(dialog, out double sr) || !maxLength.Validate(dialog, out double ml) ||
                !shaftHeight.Validate(dialog, out double sh) || !slabGap.Validate(dialog, out double sg) ||
                !obstacleGap.Validate(dialog, out double og) || !gridStep.Validate(dialog, out double gs) ||
                !washbasinDrop.Validate(dialog, out double wb) || !sinkDrop.Validate(dialog, out double sk) ||
                !bathDrop.Validate(dialog, out double bt) || !showerDrop.Validate(dialog, out double dr) ||
                !roomProbe.Validate(dialog, out double rp) || !floorProbe.Validate(dialog, out double fp) ||
                !floorDepth.Validate(dialog, out double fd) || !slabSearch.Validate(dialog, out double ss))
                return false;

            bool initialEnabled = useShaftInitialDrop.IsChecked == true;
            if (!shaftRiseStart.Validate(dialog, out double riseStartMm)) return false;
            if (initialEnabled && riseStartMm > sh)
            { Warn("При учёте опуска начало подъёма не может быть выше водомерного узла."); return false; }

            settings.ArSourceKeys = ar;
            settings.KrSourceKeys = kr;
            settings.Families = selected;
            settings.SearchRadiusMm = sr; settings.MaxRouteLengthMm = ml;
            settings.ShaftConnectionMm = sh; settings.SlabClearanceMm = sg;
            settings.UseShaftInitialDrop = initialEnabled; settings.ShaftRiseStartMm = riseStartMm;
            settings.ObstacleClearanceMm = og; settings.GridStepMm = gs;
            settings.WashbasinDropMm = wb; settings.SinkDropMm = sk;
            settings.BathDropMm = bt; settings.ShowerTrayDropMm = dr;
            settings.RoomProbeMm = rp; settings.FloorProbeAboveMm = fp;
            settings.FloorSearchDepthMm = fd; settings.SlabSearchHeightMm = ss;
            settings.DrawAllRoutes = drawAll.IsChecked == true;
            settings.ShowCompliantRoutes = showCompliantRoutes.IsChecked == true;
            settings.UseWalls = walls.IsChecked == true;
            settings.UseStructuralColumns = structuralColumns.IsChecked == true;
            settings.UseColumns = columns.IsChecked == true;
            settings.UseGenericModels = genericModels.IsChecked == true;
            settings.UseSlabsAsObstacles = slabs.IsChecked == true;
            settings.ConcreteKeywords = materialKeywords.Text.Trim();
            settings.Normalize();
            return true;
        }

        IEnumerable<GwsModelSource> SelectedArSources() =>
            sources.Where(s => arChecks.TryGetValue(s.Key, out CheckBox cb) && cb.IsChecked == true);
        IEnumerable<GwsModelSource> SelectedKrSources() =>
            sources.Where(s => krChecks.TryGetValue(s.Key, out CheckBox cb) && cb.IsChecked == true);

        static bool LooksLike(string name, string cyrillic, string latin)
        {
            string s = (name ?? "").ToUpperInvariant();
            return s.Contains(cyrillic.ToUpperInvariant()) || s.Contains(latin.ToUpperInvariant());
        }

        void Warn(string message) => MessageBox.Show(dialog, message, dialog.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    internal sealed class GwsFamilyEditor
    {
        readonly CheckBox enabled;
        readonly ComboBox kind;
        readonly TextBox drop;
        readonly string family;
        readonly GwsLengthSettings settings;
        static readonly string[] Names = { "Умывальник", "Раковина", "Ванна", "Душевой поддон", "Другое" };

        internal GwsFamilyEditor(FluentDialog dialog, Panel parent, GwsFamilyRule rule, GwsLengthSettings settings)
        {
            family = rule.FamilyName;
            this.settings = settings;
            var row = new Grid { Margin = new Thickness(3, 4, 3, 4), MinHeight = 38 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            enabled = dialog.Check(family, rule.Enabled);
            row.Children.Add(enabled);
            var heightPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            kind = FluentTable.Combo(dialog,null);kind.Width=155;kind.Height=30;kind.Margin=new Thickness(4);
            foreach (string name in Names) kind.Items.Add(name);
            kind.SelectedIndex = Math.Max(0, Math.Min(4, (int)rule.Kind));
            drop = dialog.Edit(rule.DropMm.ToString(CultureInfo.CurrentCulture), 12);
            drop.Width = 78;
            drop.ToolTip = "Высота подключения от УЧП, мм";
            kind.SelectionChanged += (s, e) =>
            {
                if (kind.SelectedIndex >= 0)
                    drop.Text = settings.DefaultDrop((FixtureKind)kind.SelectedIndex).ToString(CultureInfo.CurrentCulture);
            };
            heightPanel.Children.Add(kind);
            var lbl = dialog.Text("мм", 11, dialog.Muted); lbl.VerticalAlignment = VerticalAlignment.Center; lbl.Margin = new Thickness(2);
            heightPanel.Children.Add(drop);
            heightPanel.Children.Add(lbl);
            Grid.SetColumn(heightPanel, 1);
            row.Children.Add(heightPanel);
            parent.Children.Add(dialog.Panel(row));
        }

        internal GwsFamilyRule Read()
        {
            if (!double.TryParse(drop.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double mm) &&
                !double.TryParse(drop.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out mm))
                mm = settings.DefaultDrop((FixtureKind)Math.Max(0, kind.SelectedIndex));
            if (double.IsNaN(mm) || double.IsInfinity(mm)) mm = settings.DefaultDrop((FixtureKind)Math.Max(0, kind.SelectedIndex));
            mm = Math.Max(100, Math.Min(2500, mm));
            return new GwsFamilyRule
            {
                FamilyName = family,
                Enabled = enabled.IsChecked == true,
                Kind = (FixtureKind)Math.Max(0, kind.SelectedIndex),
                DropMm = mm
            };
        }
    }
}
