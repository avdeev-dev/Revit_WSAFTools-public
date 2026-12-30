using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace VKiPT.Utilities.Shared
{
    // Единые ключи для прокси-команд, окна прав, ленты и QAT.
    internal static class FeatureKeys
    {
        internal static string Normalize(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return "";
            string k = command.Trim();
            int dot = k.LastIndexOf('.');
            if (dot >= 0) k = k.Substring(dot + 1);
            if (k.EndsWith("Command", StringComparison.OrdinalIgnoreCase) && k.Length > 7) k = k.Substring(0, k.Length - 7);
            if (string.Equals(k, "Check", StringComparison.OrdinalIgnoreCase)) return "ClearHeight";
            if (string.Equals(k, "Clear", StringComparison.OrdinalIgnoreCase)) return "ClearMarks";
            if (string.Equals(k, "AboveCeiling", StringComparison.OrdinalIgnoreCase)) return "AbCeiling";
            if (string.Equals(k, "AutoInsulationToggle", StringComparison.OrdinalIgnoreCase)) return "AutoInsulation";
            if (string.Equals(k, "MultiBuildToggle", StringComparison.OrdinalIgnoreCase)) return "MultiBuild";
            if (Regex.IsMatch(k, @"^VfPreset(?:[1-9]|10)$", RegexOptions.IgnoreCase)) return "Vf";
            if (Regex.IsMatch(k, @"^TaskSlot(?:[1-9]|10)$", RegexOptions.IgnoreCase)) return "Tasks";
            if (Regex.IsMatch(k, @"^ExportFolder[1-8]$", RegexOptions.IgnoreCase)) return "ViewExportSettings";
            if (Regex.IsMatch(k, @"^SectionReturn[1-4]$", RegexOptions.IgnoreCase)) return "SectionReturn";
            if (string.Equals(k, "PipeGapPreviewSettings", StringComparison.OrdinalIgnoreCase)) return "PipeGapPreview";
            if (string.Equals(k, "AutoPipeSpacing", StringComparison.OrdinalIgnoreCase)) return "PipeSpacing";
            return k;
        }

        internal static readonly HashSet<string> Service = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FeatureAccess", "LogSend", "UpdateCheck", "UpdateSettings", "GitHubSettings", "About", "RibbonSettings", "QatSettings", "Rollback"
        };

        internal static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ClearHeight"] = "Проверить высоту",
            ["ClearMarks"] = "Удалить метки",
            ["LowHeight"] = "Занижение высот",
            ["AbCeiling"] = "Потолки и запотолочное",
            ["VisPane"] = "Фильтры и видимость",
            ["Section"] = "Построить разрез",
            ["SectionReturnSettings"] = "Настройки разрезов",
            ["LinkSettings"] = "Связанные файлы",
            ["RiserNumbering"] = "Нумерация стояков",
            ["NetworkAnalysis"] = "Анализ сетей",
            ["Measurement3D"] = "Измерения 3D",
            ["GwsLength"] = "Расчёт длины ГВС от шахты",
            ["CopyInsert"] = "Копировать с врезкой",
            ["PipeAlignQuick"] = "Выровнять выделенные",
            ["PipeAlign"] = "Выровнять по связи",
            ["PipeSpacing"] = "Выставить зазор у труб",
            ["PipeGapPreview"] = "Отображение зазора",
            ["Insulation"] = "Изоляция труб",
            ["FamilyParam"] = "Заполнить параметры",
            ["AutoInsulation"] = "Автоизоляция и её настройки",
            ["MultiBuildSettings"] = "Настройки мультипостроения",
            ["OffsetCopy"] = "Копировать со смещением",
            ["ViewPdf"] = "PDF вида",
            ["ViewDwg"] = "DWG вида",
            ["ViewExportSettings"] = "Настройки и избранные папки экспорта",
            ["AlignPlan"] = "Выровнять план",
            ["Align3D"] = "Выровнять 3D",
            ["ModelAngles"] = "Моделирование по углам модели",
            ["AlignRotation"] = "Выровнять поворот",
            ["Opening"] = "Расставить отверстия",
            ["OpeningCheck"] = "Проверить боксы",
            ["BoxCorrect"] = "Корректировать боксы",
            ["BoxCorrectSettings"] = "Корректировка боксов",
            ["AutoTag"] = "Марки на виде",
            ["DocumentationAudit"] = "Проверка оформления",
            ["AutoDim"] = "Размеры на виде",
            ["SystemLegend"] = "Условные обозначения",
            ["TagAlignStack"] = "Марки: друг под другом",
            ["TagAlignRow"] = "Марки: друг за другом",
            ["TagAlignTogether"] = "Марки: выровнять между собой",
            ["TagAlignUpdate"] = "Обновить марки",
            ["TagAlignSettings"] = "Настройки выравнивания",
            ["ViewsToSheet"] = "Виды на новый лист",
            ["RenameViews"] = "Переименование видов/листов",
            ["FindSelected"] = "Найти выбранное",
            ["RotateAxis"] = "Поворот по оси",
            ["Vf"] = "Фильтры видов (включая 10 быстрых кнопок)",
            ["Tasks"] = "Задачи (включая быстрые кнопки)",
            ["SectionReturn"] = "Вернуть разрез (4 быстрые кнопки)",
            ["MultiBuild"] = "Мультипостроение (переключатель)",
            ["InheritElevation"] = "Наследовать отметку",
        };
    }
}
