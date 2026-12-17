using System.Collections.ObjectModel;

namespace NumTag.App.Localization;

/// <summary>
/// Простая локализация: словари ключ -> строка для RU/EN.
/// </summary>
public static class Loc
{
    private static readonly Dictionary<string, string> Ru = new()
    {
        ["App.Title"] = "NumTag Studio — Номерок Мастер",
        ["Menu.File"] = "Файл",
        ["Menu.New"] = "Новый проект",
        ["Menu.Open"] = "Открыть...",
        ["Menu.Save"] = "Сохранить",
        ["Menu.SaveAs"] = "Сохранить как...",
        ["Menu.Export"] = "Экспорт",
        ["Menu.Help"] = "Справка",
        ["Menu.About"] = "О программе",
        ["Tab.Template"] = "Номерок",
        ["Tab.Data"] = "Данные",
        ["Tab.Layout"] = "Раскладка",
        ["Tab.Export"] = "Экспорт",
        ["Tab.Layers"] = "Слои",
        ["Shape"] = "Форма",
        ["Width"] = "Ширина",
        ["Height"] = "Высота",
        ["CornerRadius"] = "Радиус скругления",
        ["Hole"] = "Отверстие",
        ["Hole.Kind"] = "Тип",
        ["Hole.Diameter"] = "Диаметр",
        ["Hole.Position"] = "Позиция",
        ["Text"] = "Текст",
        ["Font"] = "Шрифт",
        ["FontSize"] = "Размер шрифта",
        ["Bold"] = "Жирный",
        ["Italic"] = "Курсив",
        ["Numbering"] = "Нумерация",
        ["Prefix"] = "Префикс",
        ["Suffix"] = "Суффикс",
        ["StartNumber"] = "Стартовый номер",
        ["Step"] = "Шаг",
        ["LeadingZeros"] = "Ведущие нули",
        ["Template"] = "Шаблон текста",
        ["Logo"] = "Логотип",
        ["Logo.Path"] = "Файл",
        ["Logo.Size"] = "Размер",
        ["DataSource"] = "Источник данных",
        ["Browse"] = "Обзор...",
        ["TagCount"] = "Количество номерков",
        ["Sheet"] = "Лист",
        ["Format"] = "Формат",
        ["Orientation"] = "Ориентация",
        ["Margin"] = "Поля",
        ["Spacing"] = "Расстояние",
        ["Rotation"] = "Поворот",
        ["Export"] = "Экспортировать",
        ["CutMarks"] = "Метки реза",
        ["Preview"] = "Предпросмотр",
        ["Layers"] = "Слои",
        ["LayerName"] = "Имя слоя",
        ["LayerColor"] = "Цвет",
        ["Support"] = "Поддержка",
        ["Status"] = "Статус",
        ["Add"] = "Добавить",
        ["Remove"] = "Удалить",
        ["Apply"] = "Применить",
        ["Close"] = "Закрыть",
        ["Units"] = "Единицы",
        ["Mm"] = "мм",
        ["Inches"] = "дюймы",
        ["Theme"] = "Тема",
        ["Language"] = "Язык",
        ["Help.Title"] = "Справка NumTag Studio",
        ["Error.FileNotFound"] = "Файл не найден",
        ["Error.Export"] = "Ошибка экспорта",
        ["Validation.EmptyValue"] = "Пустое значение",
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["App.Title"] = "NumTag Studio",
        ["Menu.File"] = "File",
        ["Menu.New"] = "New project",
        ["Menu.Open"] = "Open...",
        ["Menu.Save"] = "Save",
        ["Menu.SaveAs"] = "Save as...",
        ["Menu.Export"] = "Export",
        ["Menu.Help"] = "Help",
        ["Menu.About"] = "About",
        ["Tab.Template"] = "Tag",
        ["Tab.Data"] = "Data",
        ["Tab.Layout"] = "Layout",
        ["Tab.Export"] = "Export",
        ["Tab.Layers"] = "Layers",
        ["Shape"] = "Shape",
        ["Width"] = "Width",
        ["Height"] = "Height",
        ["CornerRadius"] = "Corner radius",
        ["Hole"] = "Hole",
        ["Hole.Kind"] = "Type",
        ["Hole.Diameter"] = "Diameter",
        ["Hole.Position"] = "Position",
        ["Text"] = "Text",
        ["Font"] = "Font",
        ["FontSize"] = "Font size",
        ["Bold"] = "Bold",
        ["Italic"] = "Italic",
        ["Numbering"] = "Numbering",
        ["Prefix"] = "Prefix",
        ["Suffix"] = "Suffix",
        ["StartNumber"] = "Start number",
        ["Step"] = "Step",
        ["LeadingZeros"] = "Leading zeros",
        ["Template"] = "Text template",
        ["Logo"] = "Logo",
        ["Logo.Path"] = "File",
        ["Logo.Size"] = "Size",
        ["DataSource"] = "Data source",
        ["Browse"] = "Browse...",
        ["TagCount"] = "Tag count",
        ["Sheet"] = "Sheet",
        ["Format"] = "Format",
        ["Orientation"] = "Orientation",
        ["Margin"] = "Margins",
        ["Spacing"] = "Spacing",
        ["Rotation"] = "Rotation",
        ["Export"] = "Export",
        ["CutMarks"] = "Cut marks",
        ["Preview"] = "Preview",
        ["Layers"] = "Layers",
        ["LayerName"] = "Layer name",
        ["LayerColor"] = "Color",
        ["Support"] = "Support",
        ["Status"] = "Status",
        ["Add"] = "Add",
        ["Remove"] = "Remove",
        ["Apply"] = "Apply",
        ["Close"] = "Close",
        ["Units"] = "Units",
        ["Mm"] = "mm",
        ["Inches"] = "inches",
        ["Theme"] = "Theme",
        ["Language"] = "Language",
        ["Help.Title"] = "NumTag Studio Help",
        ["Error.FileNotFound"] = "File not found",
        ["Error.Export"] = "Export error",
        ["Validation.EmptyValue"] = "Empty value",
    };

    public static string Language { get; private set; } = "ru";

    public static void SetLanguage(string lang)
    {
        Language = lang == "en" ? "en" : "ru";
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static event EventHandler? LanguageChanged;

    public static string S(string key) =>
        (Language == "en" ? En : Ru).TryGetValue(key, out var v) ? v : key;

    public static string S(string key, params object[] args) =>
        string.Format(S(key), args);
}
