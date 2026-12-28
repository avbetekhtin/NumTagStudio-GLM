using NumTag.Core.Units;

namespace NumTag.Core.Export.Dwg;

/// <summary>Результат конвертации DWG.</summary>
public class DwgConversionResult
{
    public bool Success { get; init; }
    public string? Error { get; init; }
    public string? OutputPath { get; init; }
    public bool UsedFallback { get; init; }

    public static DwgConversionResult Ok(string path, bool usedFallback = false)
        => new() { Success = true, OutputPath = path, UsedFallback = usedFallback };
    public static DwgConversionResult Fail(string error) => new() { Success = false, Error = error };
}

/// <summary>Интерфейс DWG-конвертера.</summary>
public interface IDwgConverter
{
    string Name { get; }
    bool IsAvailable { get; }
    Task<DwgConversionResult> ConvertAsync(string dxfPath, string dwgPath);
}

/// <summary>
/// Fallback: DWG недоступен без лицензируемого конвертера — создаёт DXF
/// рядом с запрошенным путём и сообщает, что результат является DXF.
/// </summary>
public class DxfFallbackDwgConverter : IDwgConverter
{
    public string Name => "DXF (fallback)";
    public bool IsAvailable => true;

    public Task<DwgConversionResult> ConvertAsync(string dxfPath, string dwgPath)
    {
        var dxfFallback = Path.ChangeExtension(dwgPath, ".dxf");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dxfFallback))!);
        // Копируем также сопровождающие файлы изображений, если они есть рядом с исходным DXF.
        var sourceFiles = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dxfPath))!,
            Path.GetFileNameWithoutExtension(dxfPath) + "_files");
        var targetFiles = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dxfFallback))!,
            Path.GetFileNameWithoutExtension(dxfFallback) + "_files");
        File.Copy(dxfPath, dxfFallback, true);
        if (Directory.Exists(sourceFiles))
        {
            Directory.CreateDirectory(targetFiles);
            foreach (var file in Directory.GetFiles(sourceFiles))
                File.Copy(file, Path.Combine(targetFiles, Path.GetFileName(file)), true);
        }
        return Task.FromResult(DwgConversionResult.Ok(dxfFallback, usedFallback: true));
    }
}

/// <summary>
/// Адаптер ODA File Converter. Ищет ODAFileConverter.exe в распространённых
/// каталогах установки (включая несколько версий) или по переменной окружения
/// NUMTAG_ODA_PATH, затем конвертирует DXF в DWG.
/// </summary>
public class OdaFileConverterDwgConverter : IDwgConverter
{
    private readonly string? _exePath;
    private static readonly Lazy<string?> DiscoveredPath = new(FindConverter);

    public string Name => "ODA File Converter";
    private string? EffectivePath => _exePath ?? DiscoveredPath.Value;
    public bool IsAvailable => !string.IsNullOrWhiteSpace(EffectivePath) && File.Exists(EffectivePath);

    public OdaFileConverterDwgConverter(string? exePath = null)
    {
        _exePath = exePath;
    }

    public static string? FindInstalledConverter() => DiscoveredPath.Value;

    private static string? FindConverter()
    {
        var env = Environment.GetEnvironmentVariable("NUMTAG_ODA_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        var roots = new List<string>();
        foreach (var baseDir in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
                 })
        {
            if (string.IsNullOrWhiteSpace(baseDir)) continue;
            roots.Add(Path.Combine(baseDir, "ODA"));
            try
            {
                if (!Directory.Exists(baseDir)) continue;
                // Не сканируем весь Program Files: берём только каталоги ODA*/ODAFileConverter*.
                foreach (var dir in Directory.GetDirectories(baseDir))
                {
                    var name = Path.GetFileName(dir);
                    if (name.StartsWith("ODA", StringComparison.OrdinalIgnoreCase))
                        roots.Add(dir);
                }
            }
            catch
            {
                // Нет доступа к каталогу — используем только известные пути.
            }
        }

        foreach (var root in roots)
        {
            try
            {
                if (!Directory.Exists(root)) continue;
                var candidates = Directory.GetFiles(root, "ODAFileConverter.exe", SearchOption.AllDirectories)
                    .OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (candidates.Count > 0) return candidates[0];
            }
            catch
            {
                // Нет доступа к каталогу — ищем дальше; отсутствие конвертера не ошибка.
            }
        }
        return null;
    }

    public async Task<DwgConversionResult> ConvertAsync(string dxfPath, string dwgPath)
    {
        if (!IsAvailable)
            return DwgConversionResult.Fail(
                "ODA File Converter не найден. Установите его или используйте экспорт в DXF.");

        var exePath = EffectivePath!;
        var srcFull = Path.GetFullPath(dxfPath);
        var srcDir = Path.GetDirectoryName(srcFull)!;
        var srcName = Path.GetFileNameWithoutExtension(srcFull);
        var outDir = Path.GetDirectoryName(Path.GetFullPath(dwgPath))!;
        Directory.CreateDirectory(outDir);

        // ODA File Converter CLI: <srcdir> <outdir> <version> <type> <recurse> <audit> [filter]
        var arguments = $"\"{srcDir}\" \"{outDir}\" \"ACAD2018\" \"DWG\" \"0\" \"1\" \"{srcName}.dxf\"";
        await Task.Run(() =>
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exePath,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (process is null) return;
            if (!process.WaitForExit(120000))
            {
                try { process.Kill(true); } catch { /* ignore */ }
                return;
            }
        });

        var expected = Path.Combine(outDir, srcName + ".dwg");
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
        return oda.IsAvailable ? oda : new DxfFallbackDwgConverter();
    }
}

/// <summary>Договорённости по лицензиям DWG/AI (документация для UI-предупреждений).</summary>
public static class FormatLegalNotes
{
    public const string DwgNote =
        "DWG — проприетарный формат Autodesk. Экспорт реализуется через лицензируемый " +
        "конвертер ODA File Converter (Open Design Alliance). Если конвертер не установлен, " +
        "NumTag Studio сохранит файл в формате DXF, который открывается CAD-программами.";

    public const string AiNote =
        "AI (Adobe Illustrator) — формат Adobe. NumTag Studio экспортирует PDF-совместимый AI " +
        "(PDF-файл с расширением .ai), который открывается в Illustrator и других редакторах. " +
        "Нативный AI без лицензируемого SDK не создаётся.";
}
