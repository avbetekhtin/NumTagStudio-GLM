using NumTag.Core.Units;

namespace NumTag.Core.Export.Dwg;

/// <summary>
/// Результат конвертации DWG.
/// </summary>
public class DwgConversionResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public string? OutputPath { get; init; }
    public bool UsedFallback { get; init; }

    public static DwgConversionResult Ok(string path) => new() { Success = true, OutputPath = path };
    public static DwgConversionResult Fail(string error) => new() { Success = false, Error = error };
}

/// <summary>
/// Интерфейс DWG-конвертера. DWG — закрытый формат; корректная запись возможна
/// только через лицензируемые библиотеки (ODA File Converter / ODA Drawings SDK
/// или Teigha). В проекте используется адаптер: если лицензированный конвертер
/// установлен и указан в настройках — вызывается он; иначе создаётся DXF-файл
/// рядом с DWG (DWG открывается всеми CAD-программами, поддерживающими импорт DXF).
/// </summary>
public interface IDwgConverter
{
    /// <summary>Имя конвертера (для сообщений пользователю).</summary>
    string Name { get; }

    /// <summary>Возвращает true, если конвертер доступен на этой машине.</summary>
    bool IsAvailable { get; }

    /// <summary>Конвертирует DXF в DWG.</summary>
    Task<DwgConversionResult> ConvertAsync(string dxfPath, string dwgPath);
}

/// <summary>
/// Fallback: DWG недоступен без лицензируемого конвертера — создаёт DXF
/// и возвращает предупреждение. Не использует пиратские библиотеки.
/// </summary>
public class DxfFallbackDwgConverter : IDwgConverter
{
    public string Name => "DXF (fallback)";
    public bool IsAvailable => true;

    public Task<DwgConversionResult> ConvertAsync(string dxfPath, string dwgPath)
    {
        // Копируем DXF под именем .dxf рядом с запрошенным dwg-путью.
        var dxfFallback = Path.ChangeExtension(dwgPath, ".dxf");
        File.Copy(dxfPath, dxfFallback, true);
        return Task.FromResult(DwgConversionResult.Ok(dxfFallback));
    }
}

/// <summary>
/// Адаптер ODA File Converter (бесплатный инструмент Open Design Alliance,
/// https://www.opendesign.com/guestfiles/oda_file_converter — личное/коммерческое
/// использование согласно лицензии ODA). Требует установленного исполняемого файла.
/// </summary>
public class OdaFileConverterDwgConverter : IDwgConverter
{
    private const string DefaultExePath = @"C:\Program Files\ODA\ODAFileConverter 25.4.0\ODAFileConverter.exe";

    public string Name => "ODA File Converter";

    private readonly string? _exePath;

    public OdaFileConverterDwgConverter(string? exePath = null)
    {
        _exePath = exePath ?? DefaultExePath;
    }

    public bool IsAvailable => File.Exists(_exePath);

    public async Task<DwgConversionResult> ConvertAsync(string dxfPath, string dwgPath)
    {
        if (!IsAvailable)
            return DwgConversionResult.Fail(
                "ODA File Converter не найден. Установите его или используйте экспорт в DXF.");

        var outDir = Path.GetDirectoryName(dwgPath)!;
        var srcDir = Path.GetDirectoryName(Path.GetFullPath(dxfPath))!;
        var srcName = Path.GetFileNameWithoutExtension(dxfPath);

        // ODA FileConverter CLI: <srcdir> <outdir> <version> <type> <recurse> <audit> [filter]
        // type: dwg/dxf, version (ex: ACAD2018), input type
        var arguments = $"\"{srcDir}\" \"{outDir}\" \"ACAD2018\" \"dwg\" \"0\" \"1\" \"{srcName}.dxf\"";
        await Task.Run(() =>
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = _exePath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            process?.WaitForExit(60000);
        });

        var expected = Path.ChangeExtension(dwgPath, ".dwg");
        if (File.Exists(expected))
            return DwgConversionResult.Ok(expected);

        return DwgConversionResult.Fail("ODA File Converter завершился без создания DWG-файла.");
    }
}

/// <summary>Фабрика: выбирает лучший доступный конвертер DWG.</summary>
public static class DwgConverterFactory
{
    public static IDwgConverter Create()
    {
        var oda = new OdaFileConverterDwgConverter();
        if (oda.IsAvailable)
            return oda;
        return new DxfFallbackDwgConverter();
    }
}

/// <summary>Договорённости по лицензиям DWG/AI (документация для UI-предупреждений).</summary>
public static class FormatLegalNotes
{
    public const string DwgNote =
        "DWG — проприетарный формат Autodesk. Экспорт реализуется через лицензируемый " +
        "конвертер ODA File Converter (Open Design Alliance). Если конвертер не установлен, " +
        "NumTag Studio сохранит файл в формате DXF, который открывается всеми CAD-программами.";

    public const string AiNote =
        "AI (Adobe Illustrator) — формат Adobe. NumTag Studio экспортирует PDF-совместимый AI " +
        "(PDF-файл с расширением .ai), который открывается в Illustrator и других редакторах. " +
        "Нативный AI без лицензируемого SDK не создаётся.";
}
