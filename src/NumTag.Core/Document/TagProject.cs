using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using NumTag.Core.Geometry;
using NumTag.Core.Units;

namespace NumTag.Core.Document;

/// <summary>Формат листа.</summary>
public enum SheetFormat
{
    A4,
    A3,
    A5,
    Letter,
    Custom
}

/// <summary>Ориентация листа.</summary>
public enum SheetOrientation
{
    Portrait,
    Landscape
}

/// <summary>Как раскладывать бирки на листе.</summary>
public enum LayoutMode
{
    /// <summary>Простая сетка (rows x cols) с шагом.</summary>
    Grid,
    /// <summary>Автоупаковка: выбирает ориентацию сетки, дающую больше бирок на листе.</summary>
    AutoNest
}

/// <summary>Настройки листа.</summary>
public class SheetSettings : ObservableObject
{
    private SheetFormat _format = SheetFormat.Custom;
    private SheetOrientation _orientation = SheetOrientation.Portrait;
    private double _customWidthMm = 1220.0;
    private double _customHeightMm = 610.0;
    private double _marginMm = 10.0;
    private double _bleedMm = 2.0;
    private bool _showCutMarks;
    private double _cutMarkLengthMm = 5.0;
    private bool _centerContent = true;

    public SheetFormat Format { get => _format; set => SetProperty(ref _format, value); }
    public SheetOrientation Orientation { get => _orientation; set => SetProperty(ref _orientation, value); }
    public double CustomWidthMm { get => _customWidthMm; set => SetProperty(ref _customWidthMm, value); }
    public double CustomHeightMm { get => _customHeightMm; set => SetProperty(ref _customHeightMm, value); }
    public double MarginMm { get => _marginMm; set => SetProperty(ref _marginMm, value); }
    public double BleedMm { get => _bleedMm; set => SetProperty(ref _bleedMm, value); }
    public bool ShowCutMarks { get => _showCutMarks; set => SetProperty(ref _showCutMarks, value); }
    public double CutMarkLengthMm { get => _cutMarkLengthMm; set => SetProperty(ref _cutMarkLengthMm, value); }
    public bool CenterContent { get => _centerContent; set => SetProperty(ref _centerContent, value); }

    /// <summary>Размер листа в мм с учётом формата и ориентации.</summary>
    public (double W, double H) GetSizeMm()
    {
        (double w, double h) = Format switch
        {
            SheetFormat.A4 => (210.0, 297.0),
            SheetFormat.A3 => (297.0, 420.0),
            SheetFormat.A5 => (148.0, 210.0),
            SheetFormat.Letter => (215.9, 279.4),
            _ => (CustomWidthMm, CustomHeightMm)
        };
        if (Orientation == SheetOrientation.Landscape && Format != SheetFormat.Custom)
            (w, h) = (h, w);
        return (w, h);
    }
}

/// <summary>Настройки раскладки.</summary>
public class LayoutSettings : ObservableObject
{
    private LayoutMode _mode = LayoutMode.Grid;
    private double _spacingX = 3.0;
    private double _spacingY = 3.0;
    private double _rotation = 0;             // градусов, произвольный угол
    private bool _autoRotate90;               // автоповорот 90° при упаковке
    private bool _resetNumberingPerSheet;
    private int _copiesPerRow;
    private bool _useCopiesPerRow;
    private string _cutLayerName = "CUT";

    public LayoutMode Mode { get => _mode; set => SetProperty(ref _mode, value); }
    public double SpacingX { get => _spacingX; set => SetProperty(ref _spacingX, value); }
    public double SpacingY { get => _spacingY; set => SetProperty(ref _spacingY, value); }
    public double Rotation { get => _rotation; set => SetProperty(ref _rotation, value); }
    public bool AutoRotate90 { get => _autoRotate90; set => SetProperty(ref _autoRotate90, value); }
    public bool ResetNumberingPerSheet { get => _resetNumberingPerSheet; set => SetProperty(ref _resetNumberingPerSheet, value); }
    public int CopiesPerRow { get => _copiesPerRow; set => SetProperty(ref _copiesPerRow, value); }
    public bool UseCopiesPerRow { get => _useCopiesPerRow; set => SetProperty(ref _useCopiesPerRow, value); }

    [JsonIgnore]
    public bool IsNestMode => Mode == LayoutMode.AutoNest;
}

/// <summary>
/// Проект NumTag (.ntag): шаблон бирки + лист + раскладка + слои + источник данных.
/// Источник данных, логотип и пользовательский шрифт встраиваются в ZIP-контейнер.
/// </summary>
public class TagProject : ObservableObject
{
    public const string CurrentVersion = "1.0";

    private const string ProjectEntryName = "project.json";
    private const string LogoEntryPrefix = "assets/logo";
    private const string FontEntryPrefix = "assets/font";
    private const string DataEntryPrefix = "assets/data";

    public string Version { get; set; } = CurrentVersion;

    public UnitSystem Units { get; set; } = UnitSystem.Millimeters;

    public TagTemplate Template { get; set; } = new();
    public SheetSettings Sheet { get; set; } = new();
    public LayoutSettings Layout { get; set; } = new();
    public ObservableCollection<TagLayer> Layers { get; set; } = LayerDefaults.CreateDefault();

    /// <summary>Путь к XLSX/CSV, кэшированному из встроенного или внешнему источнику.</summary>
    public string? DataSourcePath { get; set; }

    /// <summary>Сопоставление полей шаблона с колонками источника (зарезервировано).</summary>
    public Dictionary<string, string> FieldMapping { get; set; } = new(); // placeholder -> column

    /// <summary>Количество бирок к генерации (если источник данных не задан).</summary>
    public int TagCount { get; set; } = 48;

    private static JsonSerializerSettings CreateSettings(bool indented)
    {
        return new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None,
            NullValueHandling = NullValueHandling.Ignore,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            Formatting = indented ? Formatting.Indented : Formatting.None
        };
    }

    /// <summary>Сериализация/десериализация проекта.</summary>
    public static TagProject Load(string path)
    {
        bool isZip;
        using (var probe = File.OpenRead(path))
            isZip = probe.Length >= 4 && probe.ReadByte() == 'P' && probe.ReadByte() == 'K';

        var project = isZip ? LoadZip(path) : LoadJson(path);
        Normalize(project);
        EnsureEmbeddedLogoOnDisk(project);
        if (project.Version != CurrentVersion)
        {
            Migrate(project);
            project.Version = CurrentVersion;
        }
        return project;
    }

    /// <summary>
    /// Старые JSON-проекты могли хранить логотип только в EmbeddedDataBase64 без пути.
    /// Извлекаем его в кэш, чтобы UI и экспорт работали с реальным файлом.
    /// </summary>
    private static void EnsureEmbeddedLogoOnDisk(TagProject project)
    {
        var logo = project.Template.Logo;
        if (string.IsNullOrEmpty(logo.EmbeddedDataBase64) ||
            (!string.IsNullOrEmpty(logo.SourcePath) && File.Exists(logo.SourcePath)))
            return;
        try
        {
            var bytes = Convert.FromBase64String(logo.EmbeddedDataBase64);
            var ext = logo.Format switch
            {
                LogoFormat.Svg => ".svg",
                LogoFormat.PdfVector => ".pdf",
                _ => ".png"
            };
            logo.SourcePath = CacheAsset(bytes, ext);
        }
        catch
        {
            // Некорректный base64 будет отражён валидацией при попытке сохранить/экспортировать.
        }
    }

    private static TagProject LoadJson(string path)
    {
        var json = File.ReadAllText(path);
        var project = JsonConvert.DeserializeObject<TagProject>(json, CreateSettings(false))
                      ?? throw new InvalidDataException("Не удалось прочитать файл проекта");
        return project;
    }

    public void Save(string path)
    {
        Normalize(this);
        var settings = CreateSettings(true);
        var clone = JsonConvert.DeserializeObject<TagProject>(JsonConvert.SerializeObject(this, settings), settings)
                    ?? throw new InvalidDataException("Не удалось подготовить проект к сохранению.");

        var assets = new List<(string EntryName, byte[] Bytes)>();

        // Логотип
        byte[]? logoBytes = null;
        if (!string.IsNullOrEmpty(Template.Logo.EmbeddedDataBase64))
            logoBytes = Convert.FromBase64String(Template.Logo.EmbeddedDataBase64);
        else if (!string.IsNullOrEmpty(Template.Logo.SourcePath) && File.Exists(Template.Logo.SourcePath))
            logoBytes = File.ReadAllBytes(Template.Logo.SourcePath);

        if (logoBytes is not null)
        {
            var logoExt = Template.Logo.Format switch
            {
                LogoFormat.Svg => ".svg",
                LogoFormat.PdfVector => ".pdf",
                _ => ".png"
            };
            var logoEntryName = LogoEntryPrefix + logoExt;
            clone.Template.Logo.SourcePath = logoEntryName;
            clone.Template.Logo.EmbeddedDataBase64 = null;
            assets.Add((logoEntryName, logoBytes));
        }

        // Пользовательский шрифт
        var fontFamily = Template.Text.FontFamily;
        if (!string.IsNullOrWhiteSpace(fontFamily) && File.Exists(fontFamily))
        {
            var fontBytes = File.ReadAllBytes(fontFamily);
            var fontExt = Path.GetExtension(fontFamily).Equals(".otf", StringComparison.OrdinalIgnoreCase)
                ? ".otf"
                : ".ttf";
            var fontEntryName = FontEntryPrefix + fontExt;
            clone.Template.Text.FontFamily = fontEntryName;
            assets.Add((fontEntryName, fontBytes));
        }

        // Источник данных
        if (!string.IsNullOrWhiteSpace(DataSourcePath) && File.Exists(DataSourcePath))
        {
            var dataExt = Path.GetExtension(DataSourcePath).ToLowerInvariant();
            if (dataExt is ".csv" or ".xlsx")
            {
                var dataEntryName = DataEntryPrefix + dataExt;
                assets.Add((dataEntryName, File.ReadAllBytes(DataSourcePath)));
                clone.DataSourcePath = null;
            }
        }

        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var tempPath = fullPath + ".tmp";
        if (File.Exists(tempPath)) File.Delete(tempPath);
        try
        {
            using (var archive = ZipFile.Open(tempPath, ZipArchiveMode.Create))
            {
                var projectEntry = archive.CreateEntry(ProjectEntryName, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(projectEntry.Open(), new UTF8Encoding(false)))
                    writer.Write(JsonConvert.SerializeObject(clone, settings));

                foreach (var (entryName, bytes) in assets)
                {
                    var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                    using var stream = entry.Open();
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            File.Move(tempPath, fullPath, true);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* ignore cleanup error */ }
            throw;
        }
    }

    private static TagProject LoadZip(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var projectEntry = archive.GetEntry(ProjectEntryName)
            ?? throw new InvalidDataException(".ntag не содержит project.json.");
        TagProject project;
        using (var reader = new StreamReader(projectEntry.Open(), Encoding.UTF8))
        {
            project = JsonConvert.DeserializeObject<TagProject>(reader.ReadToEnd(), CreateSettings(false))
                      ?? throw new InvalidDataException("Не удалось прочитать project.json.");
        }

        Normalize(project);

        // Логотип из assets/logo.* — извлекаем в локальный кэш и указываем реальный путь,
        // чтобы предпросмотр, размеры и экспорт работали одинаково после открытия проекта.
        var logoPath = project.Template.Logo.SourcePath;
        if (!string.IsNullOrWhiteSpace(logoPath))
        {
            var logoEntry = archive.GetEntry(logoPath.Replace('\\', '/'));
            if (logoEntry is not null)
            {
                using var stream = logoEntry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                var bytes = memory.ToArray();
                var ext = Path.GetExtension(logoPath);
                if (string.IsNullOrEmpty(ext)) ext = project.Template.Logo.Format == LogoFormat.Svg ? ".svg" : ".png";
                project.Template.Logo.EmbeddedDataBase64 = Convert.ToBase64String(bytes);
                project.Template.Logo.SourcePath = CacheAsset(bytes, ext);
            }
        }

        // Пользовательский шрифт из assets/font.*
        var fontFamily = project.Template.Text.FontFamily;
        if (!string.IsNullOrWhiteSpace(fontFamily) && fontFamily.Replace('\\', '/').StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
        {
            var fontEntry = archive.GetEntry(fontFamily.Replace('\\', '/'));
            if (fontEntry is not null)
            {
                using var stream = fontEntry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                var bytes = memory.ToArray();
                project.Template.Text.FontFamily = CacheAsset(bytes, Path.GetExtension(fontFamily));
            }
        }

        // Встроенный источник данных (CSV/XLSX)
        foreach (var ext in new[] { ".csv", ".xlsx" })
        {
            var dataEntry = archive.GetEntry(DataEntryPrefix + ext);
            if (dataEntry is null) continue;
            using var stream = dataEntry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            project.DataSourcePath = CacheAsset(memory.ToArray(), ext);
            break;
        }

        return project;
    }

    private static string CacheAsset(byte[] bytes, string extension)
    {
        var ext = extension.ToLowerInvariant();
        if (string.IsNullOrEmpty(ext) || ext.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ext = ".bin";
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root)) root = Path.GetTempPath();
        var dir = Path.Combine(root, "NumTagStudio", "cache");
        Directory.CreateDirectory(dir);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var target = Path.Combine(dir, hash + ext);
        if (!File.Exists(target))
            File.WriteAllBytes(target, bytes);
        return target;
    }

    private static void Normalize(TagProject project)
    {
        project.Template ??= new TagTemplate();
        project.Sheet ??= new SheetSettings();
        project.Layout ??= new LayoutSettings();
        project.Template.Hole ??= new HoleSettings();
        project.Template.Text ??= new TextSettings();
        project.Template.Number ??= new NumberFormat();
        project.Template.Logo ??= new LogoSettings();
        project.Template.CustomPoly ??= new CustomPolygon();
        project.Template.CustomPoly.Points ??= new CustomPolygon().Points;
        project.Layers ??= LayerDefaults.CreateDefault();
        if (project.Layers.Count == 0)
            project.Layers = LayerDefaults.CreateDefault();
        else
            project.Layers = DeduplicateLayers(project.Layers);

        // Старая версия при каждом сохранении/загрузке дописывала к пользовательскому
        // полигону ещё одну копию стандартных пяти точек. Восстанавливаем такие файлы.
        var points = project.Template.CustomPoly.Points;
        var defaultPoints = new CustomPolygon().Points;
        if (points.Count > defaultPoints.Count && points.Count % defaultPoints.Count == 0)
        {
            var repeatedDefaults = true;
            for (var i = 0; i < points.Count; i++)
            {
                var expected = defaultPoints[i % defaultPoints.Count];
                var actual = points[i];
                if (actual is null || actual.Length < 2 ||
                    Math.Abs(actual[0] - expected[0]) > 1e-9 || Math.Abs(actual[1] - expected[1]) > 1e-9)
                {
                    repeatedDefaults = false;
                    break;
                }
            }
            if (repeatedDefaults)
                project.Template.CustomPoly.Points = defaultPoints.Select(p => new[] { p[0], p[1] }).ToList();
        }
        project.FieldMapping ??= new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(project.Version))
            project.Version = CurrentVersion;
    }

    /// <summary>Убирает полностью совпадающие дубликаты слоёв, оставляя первый экземпляр.</summary>
    private static ObservableCollection<TagLayer> DeduplicateLayers(ObservableCollection<TagLayer> layers)
    {
        var result = new ObservableCollection<TagLayer>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var layer in layers)
        {
            if (layer is null) continue;
            var key = $"{layer.Kind}|{layer.Name}|{layer.ColorHex}|{layer.IsVisible}|{layer.IsLocked}";
            if (seen.Add(key)) result.Add(layer);
        }
        return result.Count > 0 ? result : LayerDefaults.CreateDefault();
    }

    private static void Migrate(TagProject p)
    {
        // Пока версия формата одна; точка расширения для будущих миграций.
    }
}
