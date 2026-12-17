using System.Collections.ObjectModel;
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
    /// <summary>Автоматическая упаковка бирок (учёт поворотов 90°).</summary>
    AutoNest
}

/// <summary>Настройки листа.</summary>
public class SheetSettings : ObservableObject
{
    private SheetFormat _format = SheetFormat.A4;
    private SheetOrientation _orientation = SheetOrientation.Portrait;
    private double _customWidthMm = 210.0;
    private double _customHeightMm = 297.0;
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
    public bool AutoRotate90 {  get => _autoRotate90; set => SetProperty(ref _autoRotate90, value); }
    public bool ResetNumberingPerSheet { get => _resetNumberingPerSheet; set => SetProperty(ref _resetNumberingPerSheet, value); }
    public int CopiesPerRow { get => _copiesPerRow; set => SetProperty(ref _copiesPerRow, value); }
    public bool UseCopiesPerRow { get => _useCopiesPerRow; set => SetProperty(ref _useCopiesPerRow, value); }

    [JsonIgnore]
    public bool IsNestMode => Mode == LayoutMode.AutoNest;
}

/// <summary>
/// Проект NumTag (.ntag): шаблон бирки + лист + раскладка + слои + источник данных.
/// </summary>
public class TagProject : ObservableObject
{
    public const string CurrentVersion = "1.0";
    public string Version { get; set; } = CurrentVersion;

    public UnitSystem Units { get; set; } = UnitSystem.Millimeters;

    public TagTemplate Template { get; set; } = new();
    public SheetSettings Sheet { get; set; } = new();
    public LayoutSettings Layout { get; set; } = new();
    public ObservableCollection<TagLayer> Layers { get; set; } = LayerDefaults.CreateDefault();

    /// <summary>Путь к XLSX/CSV или null.</summary>
    public string? DataSourcePath { get; set; }

    /// <summary>Сопоставление полей шаблона с колонками источника.</summary>
    public Dictionary<string, string> FieldMapping { get; set; } = new(); // placeholder -> column

    /// <summary>Количество бирок к генерации (если нет источника данных).</summary>
    public int TagCount { get; set; } = 48;

    /// <summary>Сериализация/десериализация проекта.</summary>
    public static TagProject Load(string path)
    {
        var json = File.ReadAllText(path);
        var settings = new JsonSerializerSettings
        {
            TypeNameHandling = TypeNameHandling.None,
            NullValueHandling = NullValueHandling.Ignore
        };
        var project = JsonConvert.DeserializeObject<TagProject>(json, settings)
                      ?? throw new InvalidDataException("Не удалось прочитать файл проекта");
        if (project.Version != CurrentVersion)
            Migrate(project);
        return project;
    }

    public void Save(string path)
    {
        var settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };
        File.WriteAllText(path, JsonConvert.SerializeObject(this, settings));
    }

    private static void Migrate(TagProject p)
    {
        // Пока версия одна; точка расширения для будущих миграций.
    }
}
