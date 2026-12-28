using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;

namespace NumTag.Core.Data;

/// <summary>Таблица данных: заголовки + строки.</summary>
public class DataTable
{
    public List<string> Headers { get; } = new();
    public List<string[]> Rows { get; } = new();

    public int RowCount => Rows.Count;

    /// <summary>Значение колонки в строке (безопасно, с ignorcase).</summary>
    public string GetValue(int rowIndex, string column)
    {
        var idx = GetColumnIndex(column);
        if (idx < 0 || rowIndex < 0 || rowIndex >= Rows.Count) return string.Empty;
        var row = Rows[rowIndex];
        return idx < row.Length ? row[idx] : string.Empty;
    }

    public int GetColumnIndex(string column)
    {
        for (var i = 0; i < Headers.Count; i++)
            if (string.Equals(Headers[i], column?.Trim(), StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    public Dictionary<string, string> GetRowDict(int rowIndex)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rowIndex < 0 || rowIndex >= Rows.Count) return dict;
        var row = Rows[rowIndex];
        for (var i = 0; i < Headers.Count && i < row.Length; i++)
        {
            // При дубликатах заголовков приоритет у первого столбца — так же, как в GetValue.
            if (!dict.ContainsKey(Headers[i]))
                dict[Headers[i]] = row[i];
        }
        return dict;
    }
}

/// <summary>Результат валидации источника данных.</summary>
public class DataSourceValidation
{
    public bool IsValid { get; set; }
    public int RowCount { get; set; }
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public static DataSourceValidation Valid(int rowCount) => new() { IsValid = true, RowCount = rowCount };
}

/// <summary>
/// Абстракция источника данных (XLSX/CSV).
/// </summary>
public interface IDataSource
{
    DataTable Load();
}

public class XlsxDataSource : IDataSource
{
    private readonly string _path;

    public XlsxDataSource(string path) => _path = path;

    public DataTable Load()
    {
        using var workbook = new XLWorkbook(_path);
        var table = new DataTable();

        // Первый лист, на котором реально есть данные. Пустые титульные листы не мешают импорту.
        IXLWorksheet? ws = null;
        int lastRowNum = 0, lastColNum = 0;
        foreach (var candidate in workbook.Worksheets)
        {
            var lastRow = candidate.LastRowUsed();
            var lastCol = candidate.LastColumnUsed();
            if (lastRow is null || lastCol is null) continue;
            var maxRow = lastRow.RowNumber();
            var maxCol = Math.Min(lastCol.ColumnNumber(), 1024);
            if (!HasAnyContent(candidate, 1, maxRow, 1, maxCol)) continue;
            ws = candidate;
            lastRowNum = maxRow;
            lastColNum = maxCol;
            break;
        }
        if (ws is null) return table;

        // Строка заголовков — первая непустая строка листа (пустые строки сверху пропускаются).
        var headerRowNum = 0;
        for (var r = 1; r <= lastRowNum && headerRowNum == 0; r++)
        {
            for (var c = 1; c <= lastColNum; c++)
            {
                if (GetCellText(ws.Cell(r, c)).Length > 0)
                {
                    headerRowNum = r;
                    break;
                }
            }
        }
        if (headerRowNum == 0) return table;

        // Пустая ячейка в строке заголовков НЕ обрывает импорт: просто пропускаем эту колонку,
        // а все непустые заголовки (и соответствующие им колонки данных) сохраняем.
        var columns = new List<(int Column, string Header)>();
        for (var c = 1; c <= lastColNum; c++)
        {
            var header = GetCellText(ws.Cell(headerRowNum, c));
            if (header.Length > 0)
                columns.Add((c, header));
        }
        if (columns.Count == 0) return table;

        foreach (var (_, header) in columns)
            table.Headers.Add(header);

        for (var r = headerRowNum + 1; r <= lastRowNum; r++)
        {
            var cells = new string[columns.Count];
            var hasData = false;
            for (var i = 0; i < columns.Count; i++)
            {
                cells[i] = GetCellText(ws.Cell(r, columns[i].Column));
                if (!string.IsNullOrWhiteSpace(cells[i])) hasData = true;
            }
            if (hasData) table.Rows.Add(cells);
        }

        return table;
    }

    private static bool HasAnyContent(IXLWorksheet ws, int firstRow, int lastRow, int firstCol, int lastCol)
    {
        for (var r = firstRow; r <= lastRow; r++)
            for (var c = firstCol; c <= lastCol; c++)
                if (GetCellText(ws.Cell(r, c)).Length > 0) return true;
        return false;
    }

    /// <summary>
    /// Текст ячейки с учётом числового формата Excel. Для текстовых ячеек сохраняются
    /// ведущие нули, для числовых — формат отображения («000123» остаётся «000123»).
    /// </summary>
    private static string GetCellText(IXLCell cell)
    {
        if (cell.IsEmpty()) return string.Empty;
        try
        {
            if (cell.DataType == XLDataType.Text)
                return cell.GetString().Trim();
            return cell.GetFormattedString(CultureInfo.InvariantCulture).Trim();
        }
        catch
        {
            return cell.GetString().Trim();
        }
    }
}

public class CsvDataSource : IDataSource
{
    private readonly string _path;

    public CsvDataSource(string path) => _path = path;

    public DataTable Load()
    {
        var table = new DataTable();
        var bytes = File.ReadAllBytes(_path);
        var text = Decode(bytes);
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        if (text.Length == 0) return table;

        var delimiter = DetectDelimiter(text);

        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter.ToString(),
            HasHeaderRecord = true,
            MissingFieldFound = null,
            BadDataFound = args => throw new InvalidDataException(
                $"Некорректные данные CSV (строка {args.Context?.Parser?.Row ?? 0})."),
            TrimOptions = TrimOptions.Trim,
            IgnoreBlankLines = true
        };

        using var reader = new StringReader(text);
        using var csv = new CsvReader(reader, config);
        if (!csv.Read()) return table;
        csv.ReadHeader();
        var headerRecord = csv.HeaderRecord;
        if (headerRecord is null || headerRecord.Length == 0) return table;
        foreach (var h in headerRecord)
            table.Headers.Add((h ?? string.Empty).Trim());

        while (csv.Read())
        {
            var cells = new string[table.Headers.Count];
            var hasData = false;
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = (csv.GetField(i) ?? string.Empty).Trim();
                if (!string.IsNullOrWhiteSpace(cells[i])) hasData = true;
            }
            if (hasData) table.Rows.Add(cells);
        }

        return table;
    }

    private static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            return Encoding.UTF32.GetString(bytes, 4, bytes.Length - 4);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        // Без BOM: если файл является корректным UTF-8 — читаем как UTF-8,
        // иначе это типичный русский CSV из Excel в Windows-1251.
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }

    /// <summary>
    /// Определяет разделитель по первой записи, учитывая кавычки: символы внутри
    /// «"...;..."» не считаются разделителями. Поддерживаются , ; TAB |.
    /// </summary>
    private static char DetectDelimiter(string text)
    {
        var separators = new[] { ',', ';', '\t', '|' };
        var counts = new int[separators.Length];
        var inQuotes = false;
        var seenContent = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (!seenContent && (ch == '\r' || ch == '\n' || ch == ' '))
                continue;
            seenContent = true;

            if (ch == '"')
            {
                if (inQuotes && i + 1 < text.Length && text[i + 1] == '"')
                    i++;
                else
                    inQuotes = !inQuotes;
                continue;
            }

            if (!inQuotes)
            {
                if (ch == '\r' || ch == '\n') break;
                var idx = Array.IndexOf(separators, ch);
                if (idx >= 0) counts[idx]++;
            }
        }

        var best = 0;
        for (var i = 1; i < separators.Length; i++)
            if (counts[i] > counts[best]) best = i;
        return counts[best] > 0 ? separators[best] : ',';
    }
}

/// <summary>Фабрика источников данных по расширению файла.</summary>
public static class DataSourceFactory
{
    public static IDataSource Create(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => new XlsxDataSource(path),
            ".csv" => new CsvDataSource(path),
            _ => throw new NotSupportedException($"Формат файла не поддерживается: {ext}")
        };
    }
}

/// <summary>Валидация данных: пустые значения, обязательные колонки.</summary>
public static class DataValidator
{
    public static DataSourceValidation Validate(DataTable table, IReadOnlyList<string> requiredColumns)
    {
        var result = new DataSourceValidation { RowCount = table.RowCount };

        if (table.RowCount == 0)
            result.Errors.Add("Источник данных не содержит строк.");

        foreach (var col in requiredColumns.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (table.GetColumnIndex(col) < 0)
                result.Errors.Add($"Колонка «{col}» отсутствует в источнике данных.");
        }

        // Проверка пустых значений в первой колонке — предупреждение, не блокирующее экспорт.
        if (table.Headers.Count > 0)
        {
            var firstCol = table.Headers[0];
            var empties = 0;
            for (var i = 0; i < table.RowCount; i++)
                if (string.IsNullOrWhiteSpace(table.GetValue(i, firstCol)))
                    empties++;
            if (empties > 0)
                result.Warnings.Add($"{empties} строк с пустой первой колонкой.");
        }
        result.IsValid = result.Errors.Count == 0;
        return result;
    }
}
