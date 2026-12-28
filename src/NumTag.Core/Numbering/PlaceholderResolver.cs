using System.Text.RegularExpressions;
using NumTag.Core.Document;

namespace NumTag.Core.Numbering;

/// <summary>Значения переменных для одного номерка.</summary>
public class TagData
{
    /// <summary>Индекс номерка (0-based).</summary>
    public int Index { get; init; }

    /// <summary>Значение номера (с учётом start/step и сброса по листам).</summary>
    public long Number { get; set; }

    /// <summary>Значения колонок источника данных (ключ — имя колонки).</summary>
    public IReadOnlyDictionary<string, string> Row { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Номер листа (0-based), на который попал номерок.</summary>
    public int SheetIndex { get; set; }
}

/// <summary>
/// Разрешает плейсхолдеры в тексте номерка:
/// {{number}}, {{row.Колонка}}, {{index}}, {{date}}, {{time}}, {{sheet}}.
/// Имя колонки может содержать пробелы и знаки пунктуации (кроме фигурных скобок).
/// </summary>
public partial class PlaceholderResolver
{
    [GeneratedRegex(@"\{\{\s*([^{}\r\n]+?)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    /// <summary>Форматирует номер с ведущими нулями и префиксом/суффиксом из NumberFormat.</summary>
    public static string FormatNumber(long number, NumberFormat fmt)
    {
        var s = fmt.LeadingZeros > 0
            ? number.ToString(new string('0', Math.Min(fmt.LeadingZeros, 18)))
            : number.ToString();
        return $"{fmt.Prefix}{s}{fmt.Suffix}";
    }

    /// <summary>Полное значение текста номерка по шаблону.</summary>
    public static string Resolve(string template, TagData data, NumberFormat fmt, IFormatProvider? formatProvider = null)
    {
        if (string.IsNullOrWhiteSpace(template))
            template = "{{number}}";

        // Если плейсхолдеров нет — это обычный статический текст бирки.
        // Раньше он молча заменялся номером, что делало статический текст невозможным.
        if (!PlaceholderRegex().IsMatch(template))
            return template;

        var culture = formatProvider ?? System.Globalization.CultureInfo.CurrentCulture;
        return PlaceholderRegex().Replace(template, match =>
        {
            var key = match.Groups[1].Value.Trim();
            switch (key.ToLowerInvariant())
            {
                case "number":
                    return FormatNumber(data.Number, fmt);
                case "index":
                    return (data.Index + 1).ToString();
                case "date":
                    return DateTime.Now.ToString("dd.MM.yyyy", culture);
                case "time":
                    return DateTime.Now.ToString("HH:mm", culture);
                case "datetime":
                    return DateTime.Now.ToString("dd.MM.yyyy HH:mm", culture);
                case "sheet":
                    return (data.SheetIndex + 1).ToString();
                default:
                    if (key.StartsWith("row.", StringComparison.OrdinalIgnoreCase))
                    {
                        var col = key[4..].Trim();
                        return data.Row.TryGetValue(col, out var v) ? v : string.Empty;
                    }
                    // прямой ключ колонки без префикса
                    return data.Row.TryGetValue(key, out var v2) ? v2 : string.Empty;
            }
        });
    }

    /// <summary>Извлекает список колонок, на которые ссылается шаблон (для валидации/сопоставления).</summary>
    public static IReadOnlyList<string> ExtractColumnRefs(string template)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in PlaceholderRegex().Matches(template ?? string.Empty))
        {
            var key = m.Groups[1].Value.Trim();
            if (key.StartsWith("row.", StringComparison.OrdinalIgnoreCase))
                cols.Add(key[4..].Trim());
            else if (key.ToLowerInvariant() is not ("number" or "index" or "date" or "time" or "datetime" or "sheet"))
                cols.Add(key);
        }
        return cols.ToList();
    }
}
