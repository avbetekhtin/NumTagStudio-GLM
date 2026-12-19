using Newtonsoft.Json;
using NumTag.Core.Geometry;

namespace NumTag.Core.Document;

/// <summary>Форма номерка.</summary>
public enum TagShapeKind
{
    Rectangle,
    RoundedRect,
    Oval,
    Circle,
    ChamferedRect,
    CustomPolygon
}

/// <summary>Тип отверстия.</summary>
public enum HoleKind
{
    None,
    Circle,
    Oval,
    Slot
}

/// <summary>Предустановленная позиция отверстия.</summary>
public enum HolePosition
{
    TopCenter,
    LeftCenter,
    RightCenter,
    BottomCenter,
    Custom
}

/// <summary>Выравнивание текста внутри номерка.</summary>
public enum TextAlignment
{
    Center,
    Left,
    Right
}

/// <summary>Вертикальное выравнивание текста.</summary>
public enum TextVerticalAlign
{
    Top,
    Middle,
    Bottom
}

/// <summary>Отверстие под шнур.</summary>
public class HoleSettings : ObservableObject
{
    private HoleKind _kind = HoleKind.Circle;
    private double _diameter = 4.0;          // мм, для Circle
    private double _width = 8.0;             // мм, для Oval/Slot
    private double _height = 3.0;            // мм
    private HolePosition _position = HolePosition.TopCenter;
    private double _offsetFromEdge = 2.5;    // мм от края до центра отверстия
    private double _customX;                 // мм от центра бирки (для Custom)
    private double _customY;
    private double _safeZone = 1.0;          // мм безопасная зона вокруг отверстия

    public HoleKind Kind { get => _kind; set => SetProperty(ref _kind, value); }
    public double Diameter { get => _diameter; set => SetProperty(ref _diameter, value); }
    public double Width { get => _width; set => SetProperty(ref _width, value); }
    public double Height { get => _height; set => SetProperty(ref _height, value); }
    public HolePosition Position { get => _position; set => SetProperty(ref _position, value); }
    public double OffsetFromEdge { get => _offsetFromEdge; set => SetProperty(ref _offsetFromEdge, value); }
    public double CustomX { get => _customX; set => SetProperty(ref _customX, value); }
    public double CustomY { get => _customY; set => SetProperty(ref _customY, value); }
    public double SafeZone { get => _safeZone; set => SetProperty(ref _safeZone, value); }
}

/// <summary>Настройки текста (номера) на бирке.</summary>
public class TextSettings : ObservableObject
{
    private string _fontFamily = "Arial";
    private double _sizeMm = 8.0;              // кегль в мм
    private bool _bold;
    private bool _italic;
    private bool _underline;
    private bool _strikeThrough;
    private TextAlignment _align = TextAlignment.Center;
    private TextVerticalAlign _vAlign = TextVerticalAlign.Middle;
    private double _letterSpacing;             // мм между буквами
    private double _lineSpacing = 1.2;         // множитель
    private bool _autoFit = true;              // автоподгонка под ширину бирки
    private double _marginMm = 2.0;            // внутренний отступ текста
    private double _offsetXMm;
    private double _offsetYMm;

    public string FontFamily { get => _fontFamily; set => SetProperty(ref _fontFamily, value); }
    public double SizeMm { get => _sizeMm; set => SetProperty(ref _sizeMm, value); }
    public bool Bold { get => _bold; set => SetProperty(ref _bold, value); }
    public bool Italic { get => _italic; set => SetProperty(ref _italic, value); }
    public bool Underline { get => _underline; set => SetProperty(ref _underline, value); }
    public bool StrikeThrough { get => _strikeThrough; set => SetProperty(ref _strikeThrough, value); }
    public TextAlignment Align { get => _align; set => SetProperty(ref _align, value); }
    public TextVerticalAlign VAlign { get => _vAlign; set => SetProperty(ref _vAlign, value); }
    public double LetterSpacing { get => _letterSpacing; set => SetProperty(ref _letterSpacing, value); }
    public double LineSpacing { get => _lineSpacing; set => SetProperty(ref _lineSpacing, value); }
    public bool AutoFit { get => _autoFit; set => SetProperty(ref _autoFit, value); }
    public double MarginMm { get => _marginMm; set => SetProperty(ref _marginMm, value); }
    public double OffsetXMm { get => _offsetXMm; set => SetProperty(ref _offsetXMm, value); }
    public double OffsetYMm { get => _offsetYMm; set => SetProperty(ref _offsetYMm, value); }
}

/// <summary>Формат номера: префикс, суффикс, нумерация.</summary>
public class NumberFormat : ObservableObject
{
    private string _prefix = "";
    private string _suffix = "";
    private long _startNumber = 1;
    private long _step = 1;
    private int _leadingZeros = 0;             // без ведущих нулей
    private string _separator = "";

    /// <summary>Шаблон текста с плейсхолдерами: {{number}}, {{row.Колонка}}, {{index}}, {{date}}.</summary>
    private string _template = "{{number}}";

    public string Prefix { get => _prefix; set => SetProperty(ref _prefix, value); }
    public string Suffix { get => _suffix; set => SetProperty(ref _suffix, value); }
    public long StartNumber { get => _startNumber; set => SetProperty(ref _startNumber, value); }
    public long Step { get => _step; set => SetProperty(ref _step, value); }
    public int LeadingZeros { get => _leadingZeros; set => SetProperty(ref _leadingZeros, value); }
    public string Separator { get => _separator; set => SetProperty(ref _separator, value); }
    public string Template { get => _template; set => SetProperty(ref _template, value); }
}

/// <summary>Логотип на бирке.</summary>
public class LogoSettings : ObservableObject
{
    private string? _sourcePath;               // PNG/SVG/PDF
    private string? _embeddedDataBase64;
    private LogoFormat _format;
    private double _widthMm = 12.0;
    private bool _keepAspectRatio = true;
    private double _heightMm = 12.0;
    private LogoAnchor _anchor = LogoAnchor.Center;
    private double _offsetXMm;
    private double _offsetYMm;
    private double _opacity = 1.0;
    private bool _locked;
    private int _layerIndex = 3;               // LOGO

    public string? SourcePath { get => _sourcePath; set => SetProperty(ref _sourcePath, value); }
    public string? EmbeddedDataBase64 { get => _embeddedDataBase64; set => SetProperty(ref _embeddedDataBase64, value); }
    public LogoFormat Format { get => _format; set => SetProperty(ref _format, value); }
    public double WidthMm { get => _widthMm; set => SetProperty(ref _widthMm, value); }
    public double HeightMm { get => _heightMm; set => SetProperty(ref _heightMm, value); }
    public bool KeepAspectRatio { get => _keepAspectRatio; set => SetProperty(ref _keepAspectRatio, value); }
    public LogoAnchor Anchor { get => _anchor; set => SetProperty(ref _anchor, value); }
    public double OffsetXMm { get => _offsetXMm; set => SetProperty(ref _offsetXMm, value); }
    public double OffsetYMm { get => _offsetYMm; set => SetProperty(ref _offsetYMm, value); }
    public double Opacity { get => _opacity; set => SetProperty(ref _opacity, value); }
    public bool Locked { get => _locked; set => SetProperty(ref _locked, value); }
    public int LayerIndex { get => _layerIndex; set => SetProperty(ref _layerIndex, value); }
}

public enum LogoFormat
{
    Png,
    Svg,
    PdfVector
}

public enum LogoAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    Center,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

/// <summary>
/// Пользовательский полигон формы (нормализованные координаты 0..1 внутри габаритов бирки).
/// </summary>
public class CustomPolygon : ObservableObject
{
    /// <summary>Список точек [x(0..1), y(0..1)].</summary>
    public List<double[]> Points { get; set; } = new()
    {
        new[] { 0.0, 0.0 },
        new[] { 1.0, 0.0 },
        new[] { 1.0, 0.75 },
        new[] { 0.5, 1.0 },
        new[] { 0.0, 0.75 }
    };
}

/// <summary>
/// Бирка (номерок): форма, размеры, отверстие, текст, логотип.
/// Все размеры в мм (базовая система), конвертация в единицы UI — на уровне UI.
/// </summary>
public class TagTemplate : ObservableObject
{
    private TagShapeKind _shape = TagShapeKind.RoundedRect;
    private double _widthMm = 50.0;
    private double _heightMm = 25.0;
    private double _cornerRadiusMm = 3.0;
    private CornerStyle _cornerStyle = CornerStyle.Round;
    private bool _individualCorners;
    private CornerStyle _cornerStyleTR = CornerStyle.Round;
    private CornerStyle _cornerStyleBR = CornerStyle.Round;
    private CornerStyle _cornerStyleBL = CornerStyle.Round;
    private double _chamferMm = 5.0;          // для ChamferedRect
    private int _polygonSides = 6;            // если CustomPolygon == регулярный
    private int _cutLayerIndex;               // CUT
    private int _holeLayerIndex = 2;          // HOLE
    private int _textLayerIndex = 4;          // TEXT

    public TagShapeKind Shape { get => _shape; set => SetProperty(ref _shape, value); }
    public double WidthMm { get => _widthMm; set => SetProperty(ref _widthMm, value); }
    public double HeightMm { get => _heightMm; set => SetProperty(ref _heightMm, value); }
    public double CornerRadiusMm { get => _cornerRadiusMm; set => SetProperty(ref _cornerRadiusMm, value); }

    /// <summary>Стиль всех углов: скругление/фаска/выемка.</summary>
    public CornerStyle CornerStyle { get => _cornerStyle; set => SetProperty(ref _cornerStyle, value); }

    public bool IndividualCorners { get => _individualCorners; set => SetProperty(ref _individualCorners, value); }
    public CornerStyle CornerStyleTR { get => _cornerStyleTR; set => SetProperty(ref _cornerStyleTR, value); }
    public CornerStyle CornerStyleBR { get => _cornerStyleBR; set => SetProperty(ref _cornerStyleBR, value); }
    public CornerStyle CornerStyleBL { get => _cornerStyleBL; set => SetProperty(ref _cornerStyleBL, value); }
    public double ChamferMm { get => _chamferMm; set => SetProperty(ref _chamferMm, value); }
    public int PolygonSides { get => _polygonSides; set => SetProperty(ref _polygonSides, value); }
    public int CutLayerIndex { get => _cutLayerIndex; set => SetProperty(ref _cutLayerIndex, value); }
    public int HoleLayerIndex { get => _holeLayerIndex; set => SetProperty(ref _holeLayerIndex, value); }
    public int TextLayerIndex { get => _textLayerIndex; set => SetProperty(ref _textLayerIndex, value); }

    public HoleSettings Hole { get; set; } = new();
    public TextSettings Text { get; set; } = new();
    public NumberFormat Number { get; set; } = new();
    public LogoSettings Logo { get; set; } = new();
    public CustomPolygon CustomPoly { get; set; } = new();

    /// <summary>Габаритные размеры бирки с учётом формы (мм).</summary>
    public (double W, double H) GetSize() => (WidthMm, HeightMm);

    public TagTemplate Clone()
    {
        var json = JsonConvert.SerializeObject(this);
        return JsonConvert.DeserializeObject<TagTemplate>(json)!;
    }
}
