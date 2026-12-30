using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using VKiPT.Utilities.Shared;
using WFAS.ToolsRegistry;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace VKiPT.Utilities.Loader
{
    public class App : IExternalApplication
    {
        public const string TabName = "ВКиПТ Утилиты";

        public Result OnStartup(UIControlledApplication app)
        {
            try { app.CreateRibbonTab(TabName); } catch { /* вкладка уже есть */ }
            string asm = Assembly.GetExecutingAssembly().Location;
            AppDomain.CurrentDomain.SetData("VKiPT.LoaderVersion",Assembly.GetExecutingAssembly().GetName().Version.ToString(3));

            const bool commandStrip = true;
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.TestMode", false);
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.ExperimentalReady", false);
            Dark = IsDarkTheme();
            try { app.SelectionChanged += (s, e) => ModifyTabButton.OnSelection(e); } catch { /* Revit без события выделения */ }
            try { app.ThemeChanged += (s, e) => OnThemeChanged(app); } catch { /* Revit без событий темы — значки светлые */ }

            // The management panel is always visible and created first.
            var st = app.CreateRibbonPanel(TabName, SettingsPanel);
            var menuData = new PulldownButtonData("VKiPT_Management", "Настройки")
            {
                ToolTip = "Настройки ленты, панели быстрого доступа и диагностика.",
                Image = Icon("settings16.png"), LargeImage = Icon("settings32.png")
            };
            IconOf["VKiPT_Management"] = "settings";
            var management = st.AddStackedItems(
                new ComboBoxData("VKiPT_RibbonMode"),
                Button("VKiPT_UpdateCheck", "Обновить", asm, typeof(UpdateCheckCommand), "update",
                    "Проверить единую опубликованную версию продукта для установленного года Revit."),
                menuData);
            var mode = (ComboBox)management[0];
            var workMode = mode.AddItem(new ComboBoxMemberData("VKiPT_WorkMode", "ВКиПТ"));
            var testMode = mode.AddItem(new ComboBoxMemberData("VKiPT_TestMode", "Тест"));
            mode.Current = workMode;
            mode.ToolTip = "ВКиПТ — рабочие инструменты. Тест — функции со статусом Experimental.";
            var managementMenu = (PulldownButton)management[2];
            managementMenu.AddPushButton(Button("VKiPT_RibbonSettings", "Настройка ленты", asm, typeof(RibbonSettingsCommand), "ribbon", "Выбор видимых блоков и функций."));
            managementMenu.AddPushButton(Button("VKiPT_QatSettings", "Панель быстрого доступа", asm, typeof(QatSettingsCommand), "qat", "Выбор функций для панели быстрого доступа."));
            managementMenu.AddPushButton(Button("VKiPT_LogSend", "Диагностика", asm, typeof(LogSendCommand), "logs", "Создать локальный отчёт."));
            _viewNamingFallback = managementMenu.AddPushButton(Button("VKiPT_ViewNamingMenu", "Переименование видов/листов", asm, typeof(RenameViewsCommand), "rename",
                "Переименование видов и листов, нумерация листов. Резервный вход, если панель свёрнута."));
            if (!Update2Boundary.Active)
            {
                managementMenu.AddPushButton(Button("VKiPT_About", "О версии", asm, typeof(AboutCommand), "about", "Активное ядро и сеансовые службы."));
                managementMenu.AddPushButton(Button("VKiPT_Rollback", "Откат версии", asm, typeof(RollbackCommand), "rollback", "Восстановить проверенную резервную копию."));
            }

            RibbonPanel viewNaming = app.CreateRibbonPanel(TabName, ViewNamingPanel);
            var secMenu = viewNaming.AddItem(new PulldownButtonData("VKiPT_SectionMenu", "Разрезы")
            {
                ToolTip = "Построить разрез по двум точкам; вернуть заданный разрез в точку щелчка на плане (четыре настраиваемые кнопки).",
                LargeImage = Icon("section32.png"), Image = Icon("section16.png")
            }) as PulldownButton;
            IconOf["VKiPT_SectionMenu"] = "section";
            if (secMenu != null)
            {
                secMenu.AddPushButton(Button("VKiPT_Section", "Построить разрез", asm, typeof(SectionCommand), "section",
                    "Разрез по двум точкам: имя по маске, SMNX_Группа вида и SMNX_Комплект, скрытие связей, осей и уровней в связях, " + "полутона, рабочие наборы, марки; расстояние от самого низкого элемента до пола/потолка АР."));
                PushButtonData SR(int n, Type cmd) => Button("VKiPT_SecBack" + n, "Вернуть разрез " + n, asm, cmd, "secback",
                    "Щёлкните на плане — заданный разрез перенесётся в точку щелчка и на уровень этого плана. Разрез и подпись кнопки — в «Настройках разрезов».");
                secMenu.AddPushButton(SR(1, typeof(SectionReturn1Command)));
                secMenu.AddPushButton(SR(2, typeof(SectionReturn2Command)));
                secMenu.AddPushButton(SR(3, typeof(SectionReturn3Command)));
                secMenu.AddPushButton(SR(4, typeof(SectionReturn4Command)));
                secMenu.AddPushButton(Button("VKiPT_SecBackSettings", "Настройки разрезов…", asm, typeof(SectionReturnSettingsCommand), "settings",
                    "Для каждой из четырёх кнопок — подпись и разрез, который она возвращает в точку щелчка."));
            }
            // All three approved Work tools share one native panel; command IDs
            // and proxy targets remain stable for QAT, permissions and shortcuts.
            viewNaming.AddItem(Button(ViewNamingButton, "Переименование\nвидов/листов", asm, typeof(RenameViewsCommand), "rename",
                "Переименование видов и листов по маске, предпросмотр, изменение номеров листов. Предварительное выделение не обязательно."));
            viewNaming.AddItem(Button("VKiPT_SystemLegend", "Условные обозначения", asm, typeof(SystemLegendCommand), "legend",
                "Таблица условных обозначений трубопроводных систем выбранного на листе вида: обозначение, наименование, " + "линия цвета системы. Только существующие стили линий и типы текста проекта."));
            RibbonPanel links = app.CreateRibbonPanel(TabName, "Связанные файлы");
            links.AddItem(Button("VKiPT_Links", "Связанные\nфайлы", asm, typeof(LinkSettingsCommand), "links",
                    "Связи по разделам (АР, КР, ОВ…): скрыть/показать, полутона, режим отображения, " + "категории (оси, уровни, облака, марки) на активном или выбранных видах; рабочие наборы связей."));

            // ===== Сети: действия — столбик; изоляция, параметры, настройки — столбик; переключатели — столбик
            RibbonPanel net = app.CreateRibbonPanel(TabName, "Сети");
            RibbonPanel testNet = app.CreateRibbonPanel(TabName, "Сети — тест");
            testNet.AddItem(Button("VKiPT_NetworkAnalysis", "Анализ\nсетей", asm, typeof(NetworkAnalysisCommand), "network",
                "Граф физических соединений труб, фитингов и арматуры. Открытые концы и группы. Без изменения модели."));
            testNet.AddItem(Button("VKiPT_Risers", "Нумерация стояков", asm, typeof(RiserNumberingCommand), "risers",
                    "Нумерация стояков по системам: весь стояк по высоте, ответвления (к1-2.1, к1-2.2), " + "подъёмы/опуски, перезапись или дополнение текущей нумерации."));
            testNet.AddItem(Button("VKiPT_GwsLength", "Расчёт длины ГВС\nот шахты", asm, typeof(GwsLengthCommand), "risers",
                    "Экспериментальная проверка длины ГВС от выбранных шахт до сантехнических приборов в том же лоте. " +
                    "Учитываются УЧП, низ перекрытия КР, высоты подключения, предел 12 м и обход конструктивных препятствий."));
            var netActions=net.AddStackedItems(
                Button("VKiPT_CopyInsert", "Копировать с врезкой", asm, typeof(CopyInsertCommand), "copyinsert",
                "Копирование узла (тройник с заглушкой, арматура…) с врезкой в трубу по свободным соосным коннекторам: " + "в указанные места или по стояку на уровнях; тип системы и параметры — как у трубы."),
                Button("VKiPT_OffsetCopy", "Копировать со смещением", asm, typeof(OffsetCopyCommand), "offsetcopy",
                "Параллельная копия выделенной трассы труб (с поворотами и отводами): задайте смещение от оси и систему копий, затем щёлкните " +
                "с нужной стороны трассы. Углы и тройники пересчитываются — расстояние до исходной трассы одинаково на всех участках."),
                new PushButtonData("VKiPT_InheritElevation", "Наследовать отметку", asm, typeof(InheritElevationCommand).FullName));
            InheritElevation.Button=netActions[2] as PushButton;
            var netSet = new PulldownButtonData("VKiPT_NetSettings", "Настройки")
            {
                ToolTip = "Настройки автоизоляции (правила: тип трубы, диаметр, система) и мультипостроения.",
                LargeImage = Icon("settings32.png"), Image = Icon("settings16.png")
            };
            IconOf["VKiPT_NetSettings"] = "settings";
            net.AddStackedItems(
                Button("VKiPT_Insulation", "Изоляция труб", asm, typeof(InsulationCommand), "insulation",
                    "Добавление, замена и удаление изоляции трубопроводов, соединительных деталей и арматуры " + "по системам («Сокращение для системы») и размерам."),
                Button("VKiPT_FamilyParams", "Заполнить параметры", asm, typeof(FamilyParamCommand), "params",
                    "Заполнение параметров экземпляров и типов по категориям (и по семействам, типам, системам), " + "в том числе во вложенных общих семействах. Список ошибок — с причинами."));
            if (testNet.AddItem(netSet) is PulldownButton nsPd)
            {
                nsPd.AddPushButton(Button("VKiPT_AutoInsulation", "Настройки автоизоляции…", asm, typeof(AutoInsulationCommand), "settings",
                    "Заранее задать для типов и диаметров труб тип и толщину изоляции — новые трубы (и по желанию фитинги и арматура) " +
                    "получают изоляцию автоматически при моделировании. Правила хранятся в модели."));
                nsPd.AddPushButton(Button("VKiPT_MultiBuildSettings", "Настройки мультипостроения…", asm, typeof(MultiBuildSettingsCommand), "settings",
                    "Отметка достраиваемых труб (как у нового участка или с сохранением разницы), подключение к прежним трубам, радиус поиска."));
            }
            // переключатели (значок и подпись показывают «вкл/выкл»)
            var toggles = testNet.AddStackedItems(
                new PushButtonData("VKiPT_AutoInsToggle", "Автоизоляция", asm, typeof(AutoInsulationToggleCommand).FullName),
                new PushButtonData("VKiPT_MultiBuild", "Мультипостроение", asm, typeof(MultiBuildToggleCommand).FullName));
            AutoInsToggle.Button = toggles[0] as PushButton;
            AutoInsToggle.Init();
            MultiToggle.Button = toggles[1] as PushButton;
            MultiToggle.Init();
            RegisterButton("VKiPT_InheritElevation", typeof(InheritElevationCommand));
            RegisterButton("VKiPT_AutoInsToggle", typeof(AutoInsulationToggleCommand));
            RegisterButton("VKiPT_MultiBuild", typeof(MultiBuildToggleCommand));
            if (CanUse("InheritElevation")) InheritElevation.Init();
            // ===== Экспорт вида: PDF и DWG — одним щелчком; папки и настройки — в списке
            RibbonPanel ex = app.CreateRibbonPanel(TabName, "Экспорт вида");
            ex.AddStackedItems(
                Button("VKiPT_ViewPdf", "PDF вида", asm, typeof(ViewPdfCommand), "exportpdf",
                    "Экспорт выбранных видов: один PDF с заданным именем или отдельный файл для каждого вида. Папка и избранное — в окне экспорта."),
                Button("VKiPT_ViewDwg", "DWG вида", asm, typeof(ViewDwgCommand), "exportdwg",
                    "Экспорт выбранных видов в отдельные DWG. Папка и избранное — в окне экспорта."),
                Button("VKiPT_ViewExportSettings", "Настройки", asm, typeof(ViewExportSettingsCommand), "settings",
                    "Настройки PDF/DWG, папки, имена файлов и избранное."));
 
            // ===== Выравнивание: виды — в списке; поворот элементов — отдельной кнопкой
            RibbonPanel va = app.CreateRibbonPanel(TabName, "Выравнивание");
            var vaMenu = va.AddItem(new PulldownButtonData("VKiPT_ViewAlignMenu", "Выровнять\nвид")
            {
                ToolTip = "Выровнять план по оси или рамку 3D-вида по элементу.",
                LargeImage = Icon("alignplan32.png"), Image = Icon("alignplan16.png")
            }) as PulldownButton;
            IconOf["VKiPT_ViewAlignMenu"] = "alignplan";
            if (vaMenu != null)
            {
                vaMenu.AddPushButton(Button("VKiPT_AlignPlan", "Выровнять план", asm, typeof(AlignPlanCommand), "alignplan",
                "Показывает поворот плана относительно внутреннего начала Revit и поворачивает вид так, чтобы выбранная ось (основной " +
                "модели или связи) стала горизонтальной или вертикальной; или ортогонально внутреннему началу."));
                vaMenu.AddPushButton(Button("VKiPT_Align3D", "Выровнять 3D", asm, typeof(Align3DCommand), "align3d",
                "Выберите элемент на 3D-виде — рамка вида (и камера) повернётся по его длинной стороне; выключенная рамка включится вокруг элемента."));
            }
            va.AddItem(Button("VKiPT_AlignRotation", "Выровнять\nповорот", asm, typeof(AlignRotationCommand), "alignrot",
                "Щелчок — элемент (Ctrl+щелчок — добавить ещё), следующий щелчок — ось: элементы повернутся в плане параллельно оси, без смещения. " +
                "Трубы, оборудование, сантехприборы, обобщённые модели, соединительные детали и арматура трубопроводов."));
            // Pipe alignment and spacing tools are standalone small buttons in this panel.
            // QatSettingsCommand enumerates direct panel buttons, so every command can be
            // independently added to the Revit Quick Access Toolbar.
            va.AddStackedItems(
                Button("VKiPT_PipeAlignQuick", "Выровнять выделенные", asm, typeof(PipeAlignQuickCommand), "align",
                    "Выделите трубы или стояки и нажмите — выравнивание по связи сразу, по сохранённым настройкам."),
                Button("VKiPT_PipeAlign", "Выровнять по связи…", asm, typeof(PipeAlignCommand), "alignlink",
                    "Поиск и выравнивание труб и стояков относительно выбранной связанной модели."),
                Button("VKiPT_RotateAxis", "Поворот по оси", asm, typeof(RotateAxisCommand), "rotaxis",
                "Выделите элементы (например, тройник и трубу ответвления), задайте угол по часовой или против часовой и выберите присоединённую трубу — ось поворота. " +
                "Уклон оси учитывается; магистраль на оси не сдвигается, соединения сохраняются, по желанию поворачивается всё ответвление."));
            RibbonPanel gaps=app.CreateRibbonPanel(TabName,"Зазоры");
            var gapTools = gaps.AddStackedItems(
                Button("VKiPT_AutoPipeSpacing", "Автозазор", asm, typeof(AutoPipeSpacingCommand), "pipegap",
                    "Сразу выбрать трубы и выставить межосевое расстояние по последним сохранённым настройкам, без окна настроек."),
                Button("VKiPT_PipeSpacing", "Выставить зазор у труб", asm, typeof(PipeSpacingCommand), "pipegap",
                    "Равное межосевое расстояние труб в проекции активного плана; уклон труб сохраняется."));
            AutoGapButton=gapTools[0] as PushButton;
            var previewTools=gaps.AddStackedItems(
                Button("VKiPT_PipeGapPreview", "Отображение зазора", asm, typeof(PipeGapPreviewCommand), "gappreview",
                    "Живой зазор в проекции плана или разреза при перетаскивании предварительно выделенной трубы."),
                Button("VKiPT_PipeGapPreviewSettings", "Настройки отображения зазора…", asm, typeof(PipeGapPreviewSettingsCommand), "settings",
                    "Радиус поиска, чистый или межосевой зазор, связанные модели."));
            PipeGapPreview.Button = previewTools[0] as PushButton;
            PipeGapPreview.Init();

            // ===== Расстановка отверстий
            RibbonPanel op = app.CreateRibbonPanel(TabName, "Расстановка отверстий");
            op.AddItem(Button("VKiPT_Openings", "Расставить\nотверстия", asm, typeof(OpeningCommand), "openings",
                "Пересечения сетей основной модели со стенами, перекрытиями и фундаментами связей КР и с выбранными конструкциями АР → " +
                "боксы выбранного семейства: зазор от грани и доп. зазор по ЗнП, ориентация по конструкции, объединение близких отверстий, " +
                "шахты (рабочий набор «2_Шахты») — по пересечению шахты с конструкцией без зазора."));
            op.AddItem(Button("VKiPT_OpeningsCheck", "Проверить\nбоксы", asm, typeof(OpeningCheckCommand), "openingcheck",
                "Проверка уже расставленных боксов без повторной расстановки: боксы в перекрытиях — на стены АР снизу и сверху плиты; " +
                "боксы в стенах — на перекрытия по сторонам стены. Сдвиг, если трубы остаются внутри (фиолетовый), иначе «попадает» (красный)."));
            op.AddStackedItems(
                Button("VKiPT_BoxCorrect", "Корректировать боксы", asm, typeof(BoxCorrectCommand), "boxfix",
                    "Выделите боксы и нажмите: по сохранённым настройкам — общий габарит выбранных боксов (от крайней точки до крайней) " +
                    "с запасом по ЗнП; расширяется наибольший бокс или все боксы. Без окон."),
                Button("VKiPT_BoxCorrectSettings", "Корректировка боксов…", asm, typeof(BoxCorrectSettingsCommand), "settings",
                    "Тип бокса, вариант (расширить один бокс или все), запас по ЗнП, округление — затем выбор боксов и выполнение. Настройки — и для быстрой кнопки."));

            // ===== Оформление
            RibbonPanel of = app.CreateRibbonPanel(TabName, "Оформление");
            of.AddItem(Button("VKiPT_DocumentationAudit", "Проверка\nоформления", asm, typeof(DocumentationAuditCommand), "docaudit",
                "Проверить возможные наложения и дубли марок и текстов на активном плане. Без изменения модели."));
            of.AddStackedItems(
                Button("VKiPT_AutoTag", "Марки на виде", asm, typeof(AutoTagCommand), "autotag",
                    "Марки на активном плане: стояки, подъёмы/опуски, горизонтальные трубы (по длине / через N участков), арматура; " + "марки по типам труб, без наложений, пучки — «этажеркой», группы стояков — стопкой. Размеры не меняет."),
                Button("VKiPT_AutoDim", "Размеры на виде", asm, typeof(AutoDimCommand), "autodim",
                    "Размеры на активном плане до стен, колонн и осей (связи АР/КР и основная модель): группы стояков и пучки горизонтальных " + "труб — одной цепочкой; размер подъёма на линии трубы не дублируется. Марки не меняет."));
            var ta = of.AddItem(new PulldownButtonData("VKiPT_TagAlignMenu", "Выравнивание\nмарок")
            {
                ToolTip = "Выравнивание марок: друг под другом, друг за другом, между собой; обновить после сдвига труб; настройки.",
                LargeImage = Icon("alignstack32.png"), Image = Icon("alignstack16.png")
            }) as PulldownButton;
            IconOf["VKiPT_TagAlignMenu"] = "alignstack";
            if (ta != null)
            {
                ta.AddPushButton(Button("VKiPT_TagStack", "Друг под другом", asm, typeof(TagAlignStackCommand), "alignstack",
                    "Выделите марки и нажмите: столбик с одинаковым шагом, полки подряд, общая вертикальная выноска — как на рабочих чертежах."));
                ta.AddPushButton(Button("VKiPT_TagRow", "Друг за другом", asm, typeof(TagAlignRowCommand), "alignrow",
                    "Выделите марки и нажмите: общая выноска поперёк труб становится полкой первой марки, от неё вниз — стойка, остальные марки — под первой на своих полках."));
                ta.AddPushButton(Button("VKiPT_TagTogether", "Выровнять между собой", asm, typeof(TagAlignTogetherCommand), "aligntogether",
                    "Выделите марки и нажмите: марки — в линию или в столбец по марке-образцу; выноски — параллельно под одним углом " + "(45°, 60°, 90° или как у образца) от начала полки к элементу."));
                ta.AddPushButton(Button("VKiPT_TagUpdate", "Обновить марки", asm, typeof(TagAlignUpdateCommand), "alignupdate",
                    "Труба сдвинулась — выделите любую марку группы и нажмите: группа сдвинется вслед за трубой и выстроится заново. Ничего не выделено — обновятся все выровненные группы на виде."));
                ta.AddPushButton(Button("VKiPT_TagAlignSettings", "Настройки выравнивания", asm, typeof(TagAlignSettingsCommand), "settings",
                    "Зазор между марками, одинаковый шаг, порядок марок, выстраивать ли выноски."));
            }
            of.AddItem(Button("VKiPT_ViewsToSheet", "Виды на\nновый лист", asm, typeof(ViewsToSheetCommand), "tosheet",
                "Выделите виды в диспетчере проекта — разместить на новом листе."));
#if !REVIT2024
            _ctrlApp = app;
            app.Idling += RegisterContextMenuOnce;
#endif

            // Рыба для схем временно отключена; исходники и legacy proxy сохранены.

            // --- Блок 12: Фильтры видов (+ 10 быстрых кнопок)
            RibbonPanel vf = app.CreateRibbonPanel(TabName, "Фильтры видов");
            vf.AddItem(Button("VKiPT_ViewFilters", "Фильтры\nвидов", asm, typeof(VfCommand), "viewfilters",
                "Связи и категории на виде (полутон, прозрачность, заливка), 10 быстрых кнопок, создание фильтров видов."));
            var names = PresetNames();
            var presetTypes = new[] { typeof(VfPreset1Command), typeof(VfPreset2Command), typeof(VfPreset3Command), typeof(VfPreset4Command), typeof(VfPreset5Command),
                                      typeof(VfPreset6Command), typeof(VfPreset7Command), typeof(VfPreset8Command), typeof(VfPreset9Command), typeof(VfPreset10Command) };
            for (int i = 0; i < 10; i++) { IconOf["VKiPT_VF" + (i + 1)] = "vfpreset"; RegisterButton("VKiPT_VF" + (i + 1), presetTypes[i]); }
            IconOf["VKiPT_MyTasks"] = "tasks";
            PushButtonData P(int i) => new PushButtonData("VKiPT_VF" + (i + 1), names[i], asm, presetTypes[i].FullName)
            {
                ToolTip = $"Быстрая кнопка {i + 1}: применить сохранённые настройки к активному виду (ненастроенная — открыть настройку).",
                Image = Icon("vfpreset16.png")
            };
            vf.AddStackedItems(P(0), P(1), P(2));
            vf.AddStackedItems(P(3), P(4), P(5));
            vf.AddStackedItems(P(6), P(7), P(8));
            vf.AddItem(new PushButtonData("VKiPT_VF10", names[9], asm, presetTypes[9].FullName)
            {
                ToolTip = "Быстрая кнопка 10: применить сохранённые настройки к активному виду.",
                LargeImage = Icon("vfpreset32.png"), Image = Icon("vfpreset16.png")
            });


            // One shared Tools panel, direct compact controls. Existing button
            // identities are retained; there is no intermediate strip pulldown.
            RibbonPanel tk = app.CreateRibbonPanel(TabName, "Инструменты");
            tk.AddStackedItems(
                Button("VKiPT_Tasks","Лента задач",asm,typeof(TasksCommand),"tasks","Включить / выключить ленту задач."),
                Button("VKiPT_VisPane","Лента видимости",asm,typeof(VisPaneCommand),"vispane","Включить / выключить ленту видимости."));
            tk.AddStackedItems(
                Button("VKiPT_MultiStripSettings","Настройки мультиленты",asm,typeof(MultiStripSettingsCommand),"settings","Размер, положение, режим списков и видимые кнопки обеих лент."),
                Button("VKiPT_FindSelected","Найти выбранное",asm,typeof(FindSelectedCommand),"findsel","Выделите элемент (в том числе элемент связи) — активный вид приблизится к нему, вид не переключается."));
            tk.AddItem(Button("VKiPT_Measurement3D","Измерения\n3D",asm,typeof(Measurement3DCommand),"measure3d",
                "Измерения на 3D-виде: две точки, локальные размеры и высота от пола АР или плиты КР. Две точки и высота не меняют модель; режим размеров может создать штатную аннотацию Revit."));
            AppDomain.CurrentDomain.SetData("VKiPT.CommandStrip.Enabled",commandStrip);
            app.Idling += StartTasksAndCommandStripPump;
            if(!Update2Boundary.Active) app.Idling += HotUpdateQueue.OnIdle;
            else { Update2Boundary.Register(); app.Idling += Update2Boundary.OnIdle; }
            app.Idling += PipeGapPreview.OnIdle;
            app.ViewActivated += PipeGapPreview.ViewActivated;
            app.SelectionChanged += PipeGapPreview.SelectionChanged;
            app.ControlledApplication.DocumentClosing += PipeGapPreview.DocumentClosing;
            app.ControlledApplication.DocumentChanged += PipeGapPreview.DocumentChanged;


            mode.CurrentChanged += (s,e) =>
            {
                bool test = mode.Current != null && mode.Current.Name == testMode.Name;
                if (TestMode && !test) _stopExperimental = true;
                AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.ExperimentalReady", false);
                AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.TestMode", test);
                AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.ExperimentalReady", test && !_stopExperimental);
                ApplyHiddenPanels(app);
                QatFunctions.RefreshMode();
            };
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.Refresh", (Action)(() => ApplyHiddenPanels(app)));
            AppDomain.CurrentDomain.SetData(RibbonCaptionPolicy.ApplySlot,(Func<UIApplication,bool,string>)((ui,compact)=>RibbonTabCaption.Apply(app,ui,compact)));
            app.Idling += StopExperimentalOnIdle;
            InitializeToolsRegistry();
            ApplyHiddenPanels(app);
            AppDomain.CurrentDomain.SetData("VKiPT.ButtonAllowed", (Func<string, bool>)ButtonAllowed);
            RecordTips(app);
            OnThemeChanged(app);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication app)
        {
            try { (AppDomain.CurrentDomain.GetData("VKiPT.CommandStrip.Session") as IDisposable)?.Dispose(); }
            catch(Exception ex) { System.Diagnostics.Trace.WriteLine("VKiPT command strip shutdown: "+ex); }
            finally
            {
                AppDomain.CurrentDomain.SetData("VKiPT.CommandStrip.Session",null);
                AppDomain.CurrentDomain.SetData("VKiPT.CommandStrip.Enabled",null);
                AppDomain.CurrentDomain.SetData(CommandStripIdlePolicy.Key,null);
            }
            app.Idling -= StopExperimentalOnIdle;
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.Refresh", null);
            AppDomain.CurrentDomain.SetData(RibbonCaptionPolicy.ApplySlot,null);
            RibbonTabCaption.RestoreOnShutdown();
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.ExperimentalReady", false);
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.TestMode", false);
            app.Idling -= StartTasksAndCommandStripPump;
            _tasksStarted = false;
            app.Idling -= HotUpdateQueue.OnIdle;
            app.Idling -= Update2Boundary.OnIdle;
            Update2Boundary.Unregister();
            app.Idling -= PipeGapPreview.OnIdle;
            app.ViewActivated -= PipeGapPreview.ViewActivated;
            app.SelectionChanged -= PipeGapPreview.SelectionChanged;
            app.ControlledApplication.DocumentClosing -= PipeGapPreview.DocumentClosing;
            app.ControlledApplication.DocumentChanged -= PipeGapPreview.DocumentChanged;
            PipeGapPreview.Stop();
            try { if(AppDomain.CurrentDomain.GetData("VKiPT.Measure3D.Stop") is Action stopMeasure)stopMeasure(); }
            catch(Exception ex){System.Diagnostics.Trace.WriteLine("WFAS measure shutdown: "+ex);}
            foreach (string key in new[] { "VKiPT.TasksApp", "VKiPT.VisApp" })
            {
                try { (AppDomain.CurrentDomain.GetData(key) as IDisposable)?.Dispose(); }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine("VKiPT shutdown: " + ex); }
                finally { AppDomain.CurrentDomain.SetData(key, null); }
            }
            QatTasks.Shutdown();
            QatFunctions.Shutdown();      // убрать кнопки функций с панели быстрого доступа до сохранения настроек Revit          // убрать кнопку задач с панели быстрого доступа до сохранения настроек Revit
            return Result.Succeeded;
        }

        public const string SettingsPanel = "Настройки";
        const string ViewNamingPanel = "Листы и виды";
        const string ViewNamingButton = "VKiPT_ViewNamingV2";
        static PushButton _viewNamingFallback;

        /// <summary>Описание блоков — показывается в расширенной подсказке каждой кнопки блока (если подсказки включены).</summary>
        static readonly System.Collections.Generic.Dictionary<string, string> BlockInfo = new System.Collections.Generic.Dictionary<string, string>
        {
            [ViewNamingPanel] = "Разрезы, переименование видов и листов, нумерация листов и условные обозначения систем.",
            ["Связанные файлы"] = "Настройки связанных файлов.",
            ["Сети — тест"] = "Экспериментальные инструменты: анализ сетей, нумерация стояков, автоизоляция и мультипостроение.",
            ["Сети"] = "Работа с трубопроводными сетями: копирование узлов с врезкой, изоляция труб, заполнение параметров, наследование отметки и копирование со смещением.",
            ["Экспорт вида"] = "Выгрузка активного вида (или выделенных в диспетчере проекта видов) в PDF и DWG без размещения на листе; " +
                              "перед выгрузкой — окно выбора папки назначения.",
            ["Выравнивание"] = "Выравнивание труб по связям; поворот плана, рамки 3D-вида и элементов вокруг оси.",
            ["Расстановка отверстий"] = "Боксы отверстий в местах пересечения сетей с конструкциями связей КР и АР: зазоры (в т.ч. по ЗнП), ориентация по конструкции, объединение, шахты.",
            ["Оформление"] = "Оформление планов: марки и размеры на виде, выравнивание марок, размещение видов на листах и переименование.",
            ["Инструменты"] = "Ленты задач и видимости, настройки мультиленты, приближение к выбранным элементам и измерения в 3D-виде.",
            ["Зазоры"] = "Задание, автоматическое выставление и отображение межосевого расстояния труб.",
            ["Фильтры видов"] = "Видимость связей и категорий, 10 быстрых кнопок с настройками вида, быстрое создание фильтров видов.",
            ["Задачи"] = "Личные и общие задачи со сроками и напоминаниями, с привязкой к видам, листам и элементам модели.",
            ["Настройки"] = "Настройки плагина: какие блоки показывать на ленте, подсказки при наведении курсора, сведения о версии, обновления и путь к папке обновлений."
        };

        static string UiIni => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "ui.ini");

        /// <summary>Подсказки при наведении курсора включены (настройка «Настройка ленты» → ui.ini; по умолчанию — да).</summary>
        internal static bool TipsEnabled()
        {
            try
            {
                if (File.Exists(UiIni))
                    foreach (var l in File.ReadAllLines(UiIni, System.Text.Encoding.UTF8))
                        if (l.StartsWith("Tooltips\t")) return !l.EndsWith("0");
            }
            catch { }
            return true;
        }

        static bool CompactTabEnabled()
        {
            try
            {
                string path=UiIni;
                if(!File.Exists(path))path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities","ui.ini");
                return File.Exists(path)&&RibbonSettingsPolicy.CompactTabEnabled(File.ReadAllLines(path,System.Text.Encoding.UTF8));
            }
            catch{return false;}
        }

        /// <summary>Запомнить подсказку кнопки (для переключения подсказок из ядра без перезапуска).</summary>
        internal static void RememberTip(string itemName, string tip)
        {
            if (AppDomain.CurrentDomain.GetData("VKiPT.RibbonTips") is System.Collections.Generic.Dictionary<string, string> d) d[itemName] = tip ?? "";
        }

        /// <summary>
        /// Добавить к каждой кнопке описание её блока, запомнить исходные подсказки (ядро переключает их на ходу)
        /// и, если подсказки выключены, скрыть их.
        /// </summary>
        static void RecordTips(UIControlledApplication app)
        {
            var tips = new System.Collections.Generic.Dictionary<string, string>();
            var longs = new System.Collections.Generic.Dictionary<string, string>();
            bool on = TipsEnabled();
            try
            {
                foreach (var p in app.GetRibbonPanels(TabName))
                    foreach (var it in p.GetItems().SelectMany(x => x is PulldownButton pd ? new RibbonItem[] { x }.Concat(pd.GetItems()) : new[] { x }))
                    {
                        if (it.Name.StartsWith("VKiPT_MyTasks") || it.Name.StartsWith("VKiPT_TaskSlot")) continue;
                        try
                        {
                            if (string.IsNullOrEmpty(it.LongDescription) && BlockInfo.TryGetValue(p.Name, out var info)) it.LongDescription = info;
                            tips[it.Name] = it.ToolTip ?? "";
                            longs[it.Name] = it.LongDescription ?? "";
                            if (!on)
                            {
                                try { it.ToolTip = ""; } catch { try { it.ToolTip = " "; } catch { } }
                                it.LongDescription = "";
                            }
                        }
                        catch { }
                    }
            }
            catch { }
            AppDomain.CurrentDomain.SetData("VKiPT.RibbonTips", tips);
            AppDomain.CurrentDomain.SetData("VKiPT.RibbonLong", longs);
        }

        static bool _tasksStarted;

        /// <summary>
        /// Запускает фоновые службы один раз и обслуживает мультиленту из единственного Loader Idling hook.
        /// Hook остаётся активным до завершения Revit; Core не подписывается на Idling повторно.
        /// </summary>
        static void StartTasksAndCommandStripPump(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            if (!(sender is UIApplication uiapp)) return;
            if (!_tasksStarted)
            {
                _tasksStarted = true;
                if (CanUse("Tasks")) QatTasks.Init();              // кнопка «Задачи» на панели быстрого доступа (данные придут от службы задач)
                if (CanUse("PipeAlignQuick")) ModifyTabButton.Init();       // «Выровнять по связи» во вкладке «Изменить» (видна при выборе труб)
                InheritElevation.RefreshIcons();
                PipeGapPreview.RefreshIcons();
                AutoInsToggle.RefreshIcons();
                MultiToggle.RefreshIcons();
                RibbonTune.KeepText(TabName); // Revit не должен прятать подписи кнопок плагина при нехватке ширины
                QatFunctions.Init();          // выбранные функции плагина — на панели быстрого доступа
                // Apply the persisted optional display title only after the actual native tab is ready.
                try
                {
                    if(CompactTabEnabled()&&AppDomain.CurrentDomain.GetData(RibbonCaptionPolicy.ApplySlot) is Func<UIApplication,bool,string> caption)
                    {
                        var warning=caption(uiapp,true);if(!string.IsNullOrEmpty(warning))System.Diagnostics.Trace.WriteLine("WFAS ribbon caption: "+warning);
                    }
                }
                catch(Exception ex){System.Diagnostics.Trace.WriteLine("WFAS ribbon caption: "+ex);}
                try
                {
                    var core = CoreLoader.Get();
                    var t = core.GetType("VKiPT.Utilities.TasksHost", false);
                    t?.GetMethod("StartBackground")?.Invoke(null, new object[] { uiapp });
                }
                catch { /* программа задач запустится по кнопке «Задачи» */ }
            }
            // This existing Loader callback is the sole Command Strip pump.
            // Core must never subscribe to UIApplication.Idling from inside this event.
            try
            {
                var core = CoreLoader.Get();
                var t = core.GetType("VKiPT.Utilities.TasksHost", false);
                t?.GetMethod("RestoreCommandStrip")?.Invoke(null, new object[] { uiapp });
#if REVIT2024
                // Revit normally emits only one Idling per idle session. Request
                // prompt repeats solely for a short opening/validation deadline.
                // Core throttles work, and expiration or validation stops this.
                long now=System.Diagnostics.Stopwatch.GetTimestamp();
                if(AppDomain.CurrentDomain.GetData(CommandStripIdlePolicy.Key) is long due&&
                    CommandStripIdlePolicy.NeedsIdle(now,due,System.Diagnostics.Stopwatch.Frequency))
                    e.SetRaiseWithoutDelay();
#endif
            }
            catch (Exception ex) {
                AppDomain.CurrentDomain.SetData(CommandStripIdlePolicy.Key,null);
                System.Diagnostics.Trace.WriteLine("WFAS command strip restore: " + ex);
            }
        }

#if !REVIT2024
        /// <summary>Меню правой кнопки (Revit 2025+): регистрируется в первом простое — нужен UIApplication.</summary>
        static UIControlledApplication _ctrlApp;
        static bool _ctxRegistered;

        static void RegisterContextMenuOnce(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            try { if (_ctrlApp != null) _ctrlApp.Idling -= RegisterContextMenuOnce; } catch { }
            if (_ctxRegistered || !(sender is UIApplication uiapp)) return;
            _ctxRegistered = true;
            try { uiapp.RegisterContextMenu(typeof(App).FullName, new ViewsContextMenu()); } catch { }
        }
#endif

        internal static bool TestMode => AppDomain.CurrentDomain.GetData("VKiPT.Ribbon.TestMode") is bool test && test;
        static bool _stopExperimental;
        static readonly HashSet<string> TestPanels = new HashSet<string>(StringComparer.Ordinal)
        { "Связанные файлы", "Сети — тест", "Расстановка отверстий", "Оформление" };
        static ToolRegistry _toolsRegistry;

        static void InitializeToolsRegistry()
        {
            _toolsRegistry = ToolsRegistryCatalog.Create(ButtonTargets.Values);
        }

        internal static bool IsTestFeature(string target)
        {
            ToolKind kind;
            return _toolsRegistry != null && _toolsRegistry.TryGetKind(FeatureKeys.Normalize(target), out kind) && kind == ToolKind.Experimental;
        }

        internal static bool IsRetiredFeature(string target)
        {
            ToolKind kind;
            return _toolsRegistry != null && (!_toolsRegistry.TryGetKind(FeatureKeys.Normalize(target), out kind) || kind == ToolKind.Retired);
        }

        private static bool MainOnlyMultiribbonControl(string id)
        {
            // Measurement keeps its native command identity after moving
            // from Test to the shared Tools panel; only Work can expose it.
            if(id=="VKiPT_Measurement3D")return true;
#if REVIT2024
            return id=="VKiPT_Tasks"||id=="VKiPT_VisPane"||id=="VKiPT_MultiStripSettings";
#else
            return false;
#endif
        }

        internal static bool ModeAllows(string id)
        {
            if(TestMode&&MainOnlyMultiribbonControl(id))return false;
            if (_toolsRegistry == null) return true;
            if (!ButtonTargets.TryGetValue(id, out var target)) return false;
            return _toolsRegistry.IsVisible(FeatureKeys.Normalize(target), TestMode ? ToolMode.Test : ToolMode.Work);
        }

        static void StopExperimentalOnIdle(object sender, Autodesk.Revit.UI.Events.IdlingEventArgs e)
        {
            if (!_stopExperimental || !(sender is UIApplication ui)) return;
            try
            {
                var core = CoreLoader.Get();
                var method = core.GetType("VKiPT.Utilities.TasksHost", true).GetMethod("StopExperimental");
                if(method==null) throw new InvalidOperationException("Experimental stop contract is absent.");
                method.Invoke(null, new object[]{ui});
                _stopExperimental=false;
                AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.ExperimentalReady", TestMode);
            }
            catch(Exception ex){System.Diagnostics.Trace.WriteLine("VKiPT experimental stop: "+ex);}
        }
        internal static bool ExperimentalReady => TestMode && !_stopExperimental;
        static HashSet<string> Hidden(string file)
        {
            try
            {
                string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"WFAS_Tools",file);
                if(!File.Exists(path))path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VKiPT_Utilities",file);
                return new HashSet<string>(File.Exists(path)?File.ReadAllLines(path,System.Text.Encoding.UTF8):new string[0],StringComparer.Ordinal);
            }
            catch{return new HashSet<string>(StringComparer.Ordinal);}
        }
        // Mode is independent of the user's saved per-panel/per-command selections.
        static void ApplyHiddenPanels(UIControlledApplication app)
        {
            var hidden=Hidden("ribbon_hidden.txt");
            var items=Hidden("ribbon_hidden_items.txt");
            // Shared migration preserves independent hiding of the old panels.
            VKiPT.Utilities.RibbonSettingsPolicy.Migrate(hidden,items,true);
            VKiPT.Utilities.RibbonSettingsPolicy.MigrateMeasurement(hidden,items);
            string namingState="Панель не найдена";
            try { if(_viewNamingFallback!=null)_viewNamingFallback.Visible=!TestMode; }
            catch(Exception ex){System.Diagnostics.Trace.WriteLine("WFAS naming fallback: "+ex);}
            foreach(var p in app.GetRibbonPanels(TabName))
            {
                if(p.Name==SettingsPanel)continue;
                if(p.Name==ViewNamingPanel)
                {
                    try
                    {
                        p.Visible=!TestMode;
                        var button=p.GetItems().FirstOrDefault(i=>i.Name==ViewNamingButton);
                        if(button!=null){button.Visible=true;button.Enabled=true;}
                        foreach(var it in p.GetItems().Where(i=>i.Name!=ViewNamingButton))
                        {
                            it.Visible=!hidden.Contains(p.Name)&&!items.Contains(it.Name);
                            if(it is PulldownButton pd)
                                foreach(var c in pd.GetItems())c.Visible=!items.Contains(c.Name);
                        }
                        namingState=$"Тест={TestMode}; панель={p.Visible}; кнопка={button?.Visible}; доступна={button?.Enabled}; меню={_viewNamingFallback?.Visible}";
                    }
                    catch(Exception ex){namingState=ex.ToString();}
                    continue;
                }
                // One shared utility panel in both modes. Experimental commands
                // elsewhere retain their own mode/permission gates.
                bool toolsPanel=p.Name=="Инструменты";
                try{p.Visible=(toolsPanel||TestPanels.Contains(p.Name)==TestMode)&&!hidden.Contains(p.Name);}catch{}
                foreach(var it in p.GetItems())
                {
                    try
                    {
                        it.Visible=!items.Contains(it.Name)&&(!TestMode||!MainOnlyMultiribbonControl(it.Name));
                    }catch{}
                    if(it is PulldownButton pd)
                        foreach(var c in pd.GetItems())try{c.Visible=!items.Contains(c.Name)&&(!TestMode||!MainOnlyMultiribbonControl(c.Name));}catch{}
                }
            }
            AppDomain.CurrentDomain.SetData("VKiPT.Ribbon.ViewNamingStatus",namingState);
            System.Diagnostics.Trace.WriteLine("WFAS ViewNaming: "+namingState);
        }

        /// <summary>Названия быстрых кнопок «Фильтров видов» (файл пишет ядро; при сохранении ядро переименовывает кнопки сразу).</summary>
        static string[] PresetNames()
        {
            var names = new string[10];
            for (int i = 0; i < 10; i++) names[i] = "Настройка " + (i + 1);
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "view_presets.ini");
                if (File.Exists(path))
                    foreach (var line in File.ReadAllLines(path, System.Text.Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p.Length >= 3 && p[0] == "Name" && int.TryParse(p[1], out int i) && i >= 1 && i <= 10 && p[2].Trim().Length > 0)
                            names[i - 1] = p[2].Trim();
                    }
            }
            catch { }
            return names;
        }

        static PushButtonData Button(string id, string text, string asm, Type cmd, string icon, string tip)
        {
            IconOf[id] = icon;
            RegisterButton(id, cmd);
            return new PushButtonData(id, text, asm, cmd.FullName)
            {
                ToolTip = tip,
                LargeImage = Icon(icon + "32.png"),
                Image = Icon(icon + "16.png")
            };
        }

        static readonly Dictionary<string, string> ButtonTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> DeniedButtons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static void RegisterButton(string id, Type command)
        {
            string target = command.Name;
            if (typeof(ProxyCommand).IsAssignableFrom(command))
                target = ((ProxyCommand)Activator.CreateInstance(command)).AccessTarget;
            ButtonTargets[id] = FeatureKeys.Normalize(target);
        }

        internal static bool CanUse(string target) => _toolsRegistry == null || _toolsRegistry.CanExecute(FeatureKeys.Normalize(target), TestMode ? ToolMode.Test : ToolMode.Work, ExperimentalReady);
        internal static bool ButtonAllowed(string id) => id!=null&&!id.StartsWith("VKiPT_Highlight",StringComparison.OrdinalIgnoreCase)&&id!="VKiPT_RibbonMode"&&!string.Equals(id,"VKiPT_Fish",StringComparison.OrdinalIgnoreCase)&&id!="VKiPT_Check"&&id!="VKiPT_Clear"&&id!="VKiPT_CheckSplit"&&id!="VKiPT_LowHeight"&&id!="VKiPT_AboveCeiling"&&(!Update2Boundary.Active||(id!="VKiPT_About"&&id!="VKiPT_Rollback"));

        // ------------------------------------------------------------ значки под тему Revit (светлая / тёмная)

        /// <summary>Какой значок у какой кнопки — чтобы сменить значки при переключении темы Revit.</summary>
        static readonly System.Collections.Generic.Dictionary<string, string> IconOf = new System.Collections.Generic.Dictionary<string, string>();
        internal static bool Dark;

        static bool IsDarkTheme()
        {
            try { return UIThemeManager.CurrentTheme == UITheme.Dark; } catch { return false; }
        }

        /// <summary>Тема Revit сменилась — перерисовать значки кнопок вкладки (контурные значки: светлые линии на тёмной ленте и наоборот).</summary>
        static void OnThemeChanged(UIControlledApplication app)
        {
            try
            {
                Dark = IsDarkTheme();
                foreach (var p in app.GetRibbonPanels(TabName))
                    foreach (var it in p.GetItems())
                    {
                        SetIcons(it,p.Name);
                        if (it is PulldownButton pd) foreach (var c in pd.GetItems()) SetIcons(c,p.Name);
                    }
                InheritElevation.RefreshIcons();
                PipeGapPreview.RefreshIcons();
                AutoInsToggle.RefreshIcons();
                MultiToggle.RefreshIcons();
            }
            catch { }
        }

        static void SetIcons(RibbonItem it,string group)
        {
            try
            {
                if (it is RibbonButton rb && IconOf.TryGetValue(it.Name, out var b))
                {
                    rb.LargeImage = Icon(b + "32.png",group);
                    rb.Image = Icon(b + "16.png",group);
                }
            }
            catch { }
        }

        /// <summary>Иконка из ресурсов DLL. При ошибке — кнопка просто будет без картинки.</summary>
        internal static PushButton AutoGapButton;
        internal static void StateIcons(PushButton button,string key,string group,bool active)
        {
            if(button==null)return;
            button.LargeImage=Icon(key+"32.png",group,active);
            button.Image=Icon(key+"16.png",group,active);
            RibbonTune.SetActiveState(TabName,button.Name,active,Dark);
        }
        internal static void SetAutoGapRunning(bool active)
        {
            try
            {
                if(AutoGapButton==null)return;
                StateIcons(AutoGapButton,"pipegap","Зазоры",active);
                AutoGapButton.ItemText=active?"Автозазор: вкл":"Автозазор";
            }
            catch{}
        }
        internal static ImageSource Icon(string file,string group=null,bool active=false)
        {
            try
            {
                var modern = FluentRibbonIcons.Get(file, Dark,group,active);
                if (modern != null) return modern;
            }
            catch { /* Preserve the original embedded PNG fallback. */ }
            file = FluentRibbonIcons.LegacyFile(file);
            if (Dark && file.EndsWith(".png"))
            {
                var d = LoadIcon(file.Substring(0, file.Length - 4) + "_d.png");
                if (d != null) return d;
            }
            return LoadIcon(file);
        }

        static ImageSource LoadIcon(string file)
        {
            try
            {
                using (Stream st = Assembly.GetExecutingAssembly().GetManifestResourceStream("Icons." + file))
                {
                    if (st == null) return null;
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.StreamSource = st;
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.EndInit();
                    img.Freeze();
                    return img;
                }
            }
            catch { return null; }
        }
    }

    /// <summary>Прокси: при каждом нажатии берёт актуальное ядро и вызывает нужную команду.</summary>
    public abstract class ProxyCommand : IExternalCommand
    {
        protected abstract string TargetType { get; }
        internal string AccessTarget => TargetType;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            if(TargetType=="VKiPT.Utilities.ClearHeightCommand"||TargetType=="VKiPT.Utilities.LowHeightCommand"||TargetType=="VKiPT.Utilities.AbCeilingCommand"){
                TaskDialog.Show(App.TabName,"Проверки высот и запотолочного пространства перенесены в PBCord.");return Result.Cancelled;
            }
            if(TargetType=="VKiPT.Utilities.FishCommand"||App.IsRetiredFeature(TargetType)){
                TaskDialog.Show(App.TabName,"Эта функция выведена из эксплуатации и недоступна в текущей версии WFAS_Tools.");
                return Result.Cancelled;
            }
            if(App.IsTestFeature(TargetType)&&!App.ExperimentalReady){TaskDialog.Show(App.TabName,"Инструмент доступен только в режиме «Тест». Дождитесь завершения переключения режима.");return Result.Cancelled;}
            if(Update2Boundary.Intercept(TargetType,out var updateResult))return updateResult;
            PipeGapPreview.Invalidate();
            bool autoGap=TargetType=="VKiPT.Utilities.AutoPipeSpacingCommand";
            if(autoGap)App.SetAutoGapRunning(true);
            try{using(HotUpdateQueue.EnterCommand())return ExecuteCore(data,ref message,elements);}
            finally{if(autoGap)App.SetAutoGapRunning(false);}
        }
        Result ExecuteCore(ExternalCommandData data,ref string message,ElementSet elements)
        {
            IExternalCommand cmd;
            Assembly core;
            try
            {
                core = CoreLoader.ForCommand(TargetType);
                Type t = core.GetType(TargetType, true);
                cmd = (IExternalCommand)Activator.CreateInstance(t);
            }
            catch (Exception ex)
            {
                TaskDialog.Show(App.TabName, "Не удалось загрузить ядро плагина:\n" + ex.Message +
                                             "\n\nПуть: " + CoreLoader.CorePath);
                try { File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WFAS_Tools", "update.log"), DateTime.Now + " | Ошибка загрузки ядра | " + ex.Message + Environment.NewLine); } catch { }
                return Result.Failed;
            }

            // ToolsRegistry determines lifecycle and mode availability; release channels do not determine command presence.
            try { return cmd.Execute(data, ref message, elements); }
            catch (Exception ex)
            {
                try { core.GetType("VKiPT.Utilities.CrashLog")?.GetMethod("Write")?.Invoke(null, new object[] { ex, TargetType }); } catch { }
                message = ex.Message;
                return Result.Failed;
            }
        }

        internal static bool Allowed(Assembly core, string type) => true;
    }

    [Transaction(TransactionMode.Manual)]
    public class CheckCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.ClearHeightCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class ClearCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.ClearMarksCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class InsulationCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.InsulationCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class RiserNumberingCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.RiserNumberingCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class FamilyParamCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.FamilyParamCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class LinkSettingsCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.LinkSettingsCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class PipeSpacingCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.PipeSpacingCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class AutoPipeSpacingCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.AutoPipeSpacingCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class PipeAlignCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.PipeAlignCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class SystemLegendCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.SystemLegendCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class SectionCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.SectionCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class Measurement3DCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.Measurement3DCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class NetworkAnalysisCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.NetworkAnalysisCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class GwsLengthCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.GwsLength.GwsLengthCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class FindSelectedCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.FindSelectedCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class RotateAxisCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.RotateAxisCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class FishCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.FishCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class LowHeightCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.LowHeightCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class AboveCeilingCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.AbCeilingCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class CopyInsertCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.CopyInsertCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class VfCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.VfCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset1Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset1Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset2Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset2Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset3Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset3Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset4Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset4Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset5Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset5Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset6Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset6Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset7Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset7Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset8Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset8Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset9Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset9Command"; }

    [Transaction(TransactionMode.Manual)]
    public class VfPreset10Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VfPreset10Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot1Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot1Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot2Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot2Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot3Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot3Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot4Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot4Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot5Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot5Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot6Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot6Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot7Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot7Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot8Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot8Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot9Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot9Command"; }

    [Transaction(TransactionMode.Manual)]
    public class TaskSlot10Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TaskSlot10Command"; }

    [Transaction(TransactionMode.Manual)]
    public class MultiStripSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.MultiStripSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class TasksCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.TasksCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class RibbonSettingsCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.RibbonSettingsCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class ViewsToSheetCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.ViewsToSheetCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class RenameViewsCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.RenameViewsCommand";
    }

    /// <summary>Пункты меню доступны, когда выделены виды или листы.</summary>
    public class ViewsSelectedAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication app, CategorySet cats)
        {
            var uidoc = app.ActiveUIDocument;
            if (uidoc == null) return false;
            try { return uidoc.Selection.GetElementIds().Any(id => uidoc.Document.GetElement(id) is View v && !v.IsTemplate); }
            catch { return false; }
        }
    }

#if !REVIT2024
    /// <summary>Пункты в меню правой кнопки (диспетчер проекта и вид) — Revit 2025+.</summary>
    public class ViewsContextMenu : IContextMenuCreator
    {
        public void BuildContextMenu(ContextMenu menu)
        {
            string asm = typeof(App).Assembly.Location;
            var a = new CommandMenuItem("ВКиПТ: разместить на новом листе…", typeof(ViewsToSheetCommand).FullName, asm);
            a.SetAvailabilityClassName(typeof(ViewsSelectedAvailability).FullName);
            a.SetToolTip("Разместить выделенные виды на новом листе (рамка, формат, параметры листа)");
            if (App.TestMode && App.CanUse("ViewsToSheet")) menu.AddItem(a);
            var b = new CommandMenuItem("ВКиПТ: переименовать виды…", typeof(RenameViewsCommand).FullName, asm);
            b.SetAvailabilityClassName(typeof(ViewsSelectedAvailability).FullName);
            b.SetToolTip("Пакетное переименование выделенных видов по маске");
            if (!App.TestMode && App.CanUse("RenameViews")) menu.AddItem(b);
        }
    }
#endif

    [Transaction(TransactionMode.Manual)]
    public class TagAlignStackCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TagAlignStackCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class TagAlignRowCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TagAlignRowCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class AutoInsulationToggleCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.AutoInsulationToggleCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder1Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder1Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder2Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder2Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder3Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder3Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder4Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder4Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder5Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder5Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder6Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder6Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder7Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder7Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ExportFolder8Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ExportFolder8Command"; }

    [Transaction(TransactionMode.Manual)]
    public class ViewPdfCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ViewPdfCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class ViewDwgCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ViewDwgCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class ViewExportSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ViewExportSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class MultiBuildToggleCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.MultiBuildToggleCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class MultiBuildSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.MultiBuildSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class SectionReturn1Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.SectionReturn1Command"; }

    [Transaction(TransactionMode.Manual)]
    public class SectionReturn2Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.SectionReturn2Command"; }

    [Transaction(TransactionMode.Manual)]
    public class SectionReturn3Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.SectionReturn3Command"; }

    [Transaction(TransactionMode.Manual)]
    public class SectionReturn4Command : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.SectionReturn4Command"; }

    [Transaction(TransactionMode.Manual)]
    public class SectionReturnSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.SectionReturnSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class QatSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.QatSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class OffsetCopyCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.OffsetCopyCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class ModelAnglesCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.ModelAnglesCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class AlignRotationCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.AlignRotationCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class AlignPlanCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.AlignPlanCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class Align3DCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.Align3DCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class PipeAlignQuickCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.PipeAlignQuickCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class BoxCorrectCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.BoxCorrectCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class BoxCorrectSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.BoxCorrectSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class OpeningCheckCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.OpeningCheckCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class OpeningCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.OpeningCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class AutoInsulationCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.AutoInsulationCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class VisPaneCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.VisPaneCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class TagAlignTogetherCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TagAlignTogetherCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class TagAlignUpdateCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TagAlignUpdateCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class TagAlignSettingsCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.TagAlignSettingsCommand"; }

    [Transaction(TransactionMode.Manual)]
    public class AutoDimCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.AutoDimCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class DocumentationAuditCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.DocumentationAuditCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class AutoTagCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.AutoTagCommand";
    }

    [Transaction(TransactionMode.Manual)]
    public class PlanRegionTestCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.PlanRegionTestCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class UpdateCheckCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.UpdateCheckCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class RollbackCommand : ProxyCommand { protected override string TargetType => "VKiPT.Utilities.RollbackCommand"; }

    [Transaction(TransactionMode.ReadOnly)]
    public class UpdateSettingsCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.UpdateSettingsCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class GitHubSettingsCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.GitHubSettingsCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class LogSendCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.LogSendCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class FeatureAccessCommand : ProxyCommand
    {
        protected override string TargetType => "VKiPT.Utilities.FeatureAccessCommand";
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class AboutCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var td = new TaskDialog(App.TabName)
            {
                MainInstruction = "Ядро: " + CoreLoader.CoreVersion(),
                MainContent =
                    $"Загрузчик: v{Assembly.GetExecutingAssembly().GetName().Version}\n" +
                    $"Загрузок ядра за сеанс: {CoreLoader.LoadCount}" +
                    (CoreLoader.ReloadedLastTime ? " (только что подхвачена новая сборка)" : "") + "\n" +
                    $"Ядро сеансовых служб: {CoreLoader.SessionVersion}\n" +
                    $"Файл ядра: {CoreLoader.CorePath}\n" +
                    HotUpdateQueue.Notice + "\n\n" +
                    "Блоки: «Проверка высоты в чистоте», «Изоляция систем», «Нумерация стояков», «Заполнение параметров семейств», «Настройки связанных файлов», «Выравнивание труб по связям», «Условные обозначения систем», «Построение разреза», «Отображение занижения высот», «Потолки и запотолочное пространство», «Копировать с присоединением», «Фильтры видов», «Наследовать отметку», «Задачи», «Листы и виды», «Автомаркировка».\n" +
                    "Совместимые команды обновляются и откатываются без перезапуска. Загрузчик и сеансовые службы требуют полной установки.\n" +
                    CoreLoader.Notice + "\n" +
                    $"Пользователь Windows: {Environment.UserDomainName}\\{Environment.UserName}",
                CommonButtons = TaskDialogCommonButtons.Close
            };
            td.Show();
            return Result.Succeeded;
        }
    }
}
