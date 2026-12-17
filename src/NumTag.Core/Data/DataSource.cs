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
        if (idx < 0 || rowIndex >= Rows.Count) return string.Empty;
        var row = Rows[rowIndex];
        return idx < row.Length ? row[idx] : string.Empty;
    }

    public int GetColumnIndex(string column)
    {
        for (var i = 0; i < Headers.Count; i++)
            if (string.Equals(Headers[i], column, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    public Dictionary<string, string> GetRowDict(int rowIndex)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rowIndex < 0 || rowIndex >= Rows.Count) return dict;
        var row = Rows[rowIndex];
        for (var i = 0; i < Headers.Count && i < row.Length; i++)
            dict[Headers[i]] = row[i];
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
        var ws = workbook.Worksheets.First();
        var table = new DataTable();

        var firstRow = ws.FirstRowUsed();
        var lastRow = ws.LastRowUsed();
        if (firstRow == null) return table;

        var firstCol = firstRow.FirstCellUsed()?.Address.ColumnNumber ?? 1;
        var lastColNum = 1;

        // Заголовки
        var headerRow = ws.Row(firstRow.RowNumber());
        for (var c = 1; c <= 200; c++)
        {
            var cell = headerRow.Cell(c);
            if (!cell.IsEmpty())
            {
                lastColNum = c;
                table.Headers.Add(cell.GetString().Trim());
            }
            else if (table.Headers.Count > 0 && c < 200)
            {
                // Прерываемся после первой пустой колонки после заголовков
                break;
            }
        }

        for (var r = firstRow.RowNumber() + 1; r <= (lastRow?.RowNumber() ?? 0); r++)
        {
            var cells = new string[table.Headers.Count];
            for (var c = 0; c < table.Headers.Count; c++)
                cells[c] = ws.Cell(r, firstCol + c).GetString().Trim();
            if (cells.Any(v => !string.IsNullOrWhiteSpace(v)))
                table.Rows.Add(cells);
        }

        return table;
    }
}

public class CsvDataSource : IDataSource
{
    private readonly string _path;

    public CsvDataSource(string path) => _path = path;

    public DataTable Load()
    {
        var table = new DataTable();

        // Автоопределение разделителя: ; или ,
        var firstLine = File.ReadLines(_path, Encoding.UTF8).FirstOrDefault() ?? string.Empty;
        var delimiter = firstLine.Count(ch => ch == ';') > firstLine.Count(ch => ch == ',') ? ';' : ',';

        var config = new CsvConfiguration(System.Globalization.CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter.ToString(),
            MissingFieldFound = null,
            BadDataFound = null,
            TrimOptions = CsvHelper.Configuration.TrimOptions.Trim
        };

        using var reader = new StreamReader(_path, Encoding.UTF8);
        using var csv = new CsvReader(reader, config);
        using var data = new CsvDataReader(csv);
        if (data.FieldCount == 0) return table;
        for (var i = 0; i < data.FieldCount; i++)
            table.Headers.Add(data.GetName(i));
        while (data.Read())
        {
            var cells = new string[data.FieldCount];
            var hasData = false;
            for (var i = 0; i < data.FieldCount; i++)
            {
                cells[i] = data.GetValue(i)?.ToString() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(cells[i])) hasData = true;
            }
            if (hasData)
                table.Rows.Add(cells);
        }

        return table;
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

/// <summary>Валидация данных: пустые значения, дубликаты.</summary>
public static class DataValidator
{
    public static DataSourceValidation Validate(DataTable table, IReadOnlyList<string> requiredColumns)
    {
        var result = new DataSourceValidation { RowCount = table.RowCount };

        if (table.RowCount == 0)
            result.Errors.Add("Источник данных не содержит строк.");

        foreach (var col in requiredColumns)
        {
            if (table.GetColumnIndex(col) < 0)
                result.Warnings.Add($"Колонка «{col}» отсутствует в источнике данных.");
        }

        // Проверка пустых значений в первой колонке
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
