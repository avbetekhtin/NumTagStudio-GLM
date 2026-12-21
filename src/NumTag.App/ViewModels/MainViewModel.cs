using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using NumTag.App.Export;
using NumTag.App.Localization;
using NumTag.App.Rendering;
using NumTag.App.Services;
using NumTag.App.Views;
using NumTag.Core.Data;
using NumTag.Core.Document;
using NumTag.Core.Export;
using NumTag.Core.Export.Dwg;
using NumTag.Core.Geometry;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;
using SkiaSharp;

namespace NumTag.App.ViewModels;

/// <summary>
/// ViewModel главного окна: редактор шаблона, данные, раскладка, экспорт.
/// Предпросмотр обновляется автоматически при изменении любого параметра (debounce 200 мс).
/// </summary>
public partial class MainViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private readonly MainWindow _window;
    private readonly SkiaTagRenderer _renderer = new();
    private TagProject _project;
    private LayoutResult? _layout;
    private List<TagData> _batch = new();
    private string? _projectPath;
    private System.Windows.Threading.DispatcherTimer? _previewTimer;

    public MainViewModel(MainWindow window)
    {
        _window = window;
        _project = new TagProject();

        NewProjectCommand = new RelayCommand(_ => NewProject());
        OpenProjectCommand = new RelayCommand(_ => OpenProject());
        SaveProjectCommand = new RelayCommand(_ => SaveProject());
        ExitCommand = new RelayCommand(_ => window.Close());
        UndoCommand = new RelayCommand(_ => Undo(), _ => CanUndo());
        RedoCommand = new RelayCommand(_ => Redo(), _ => CanRedo());
        GenerateCommand = new RelayCommand(_ => GenerateAndPreview());
        BrowseDataCommand = new RelayCommand(_ => BrowseData());
        BrowseLogoCommand = new RelayCommand(_ => BrowseLogo());
        BrowseFontCommand = new RelayCommand(_ => BrowseFont());
        ExportCommand = new RelayCommand(_ => Export(), _ => CanExport());
        ZoomInCommand = new RelayCommand(_ => PreviewZoom = Math.Min(4.0, Math.Round(PreviewZoom + 0.05, 2)));
        ZoomOutCommand = new RelayCommand(_ => PreviewZoom = Math.Max(0.25, Math.Round(PreviewZoom - 0.05, 2)));
        ShowHelpCommand = new RelayCommand(_ => ShowHelp());
        ShowAboutCommand = new RelayCommand(_ => ShowAbout());
        ToggleThemeCommand = new RelayCommand(_ => ToggleTheme());

        // Живой предпросмотр: debounce 200 мс на изменение свойств
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(StatusText) or nameof(DataStatus) or nameof(IsDarkTheme) or nameof(Layers)))
                SchedulePreview();
        };

        UpdateStatus("Готово.");
        RefreshPreview();
    }

    // ==== Коллекции для комбобоксов ====
    public ObservableCollection<string> ShapeKinds { get; } = new()
    {
        "Прямоугольник", "Скруглённый прямоугольник", "Овал", "Круг",
        "Бирка со срезанными углами", "Пользовательский полигон"
    };

    public ObservableCollection<string> CornerStyles { get; } = new() { "Скругление", "Фаска", "Выемка" };
    public ObservableCollection<string> HoleKinds { get; } = new() { "Нет", "Круглое", "Овальное", "Щелевое" };
    public ObservableCollection<string> HolePositions { get; } =
        new() { "Сверху по центру", "Слева", "Справа", "Снизу", "Произвольная" };
    public ObservableCollection<string> TextAlignments { get; } = new() { "По центру", "Слева", "Справа" };
    public ObservableCollection<string> VerticalAlignments { get; } = new() { "Посередине", "Сверху", "Снизу" };
    public ObservableCollection<double> RotationAngles { get; } = new() { 0, 45, 90, 180 };
    public ObservableCollection<string> LogoAnchors { get; } = new()
    {
        "Сверху слева", "Сверху по центру", "Сверху справа", "Слева",
        "По центру", "Справа", "Снизу слева", "Снизу по центру", "Снизу справа"
    };

    /// <summary>Плашечные цвета (spot colors) для слоёв.</summary>
    public ObservableCollection<SpotColorItem> SpotColors { get; } = new()
    {
        new SpotColorItem("Красный", "#FF0000"),
        new SpotColorItem("Чёрный", "#000000"),
        new SpotColorItem("Синий", "#1E5AFF"),
        new SpotColorItem("Оранжевый", "#FF8A00"),
        new SpotColorItem("Зелёный", "#00AA00"),
        new SpotColorItem("Бордовый", "#8B0000"),
        new SpotColorItem("Тёмно-синий", "#0000FF"),
        new SpotColorItem("Бирюзовый", "#00AAAA"),
        new SpotColorItem("Пурпурный", "#FF00FF"),
        new SpotColorItem("Коричневый", "#8B4513")
    };

    /// <summary>Системные шрифты для выбора.</summary>
    public ObservableCollection<string> FontFamilies { get; } = LoadFonts();

    private static ObservableCollection<string> LoadFonts()
    {
        try
        {
            var fonts = new ObservableCollection<string> { "Arial", "Times New Roman", "Courier New", "Segoe UI" };
            foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies)
            {
                var name = f.Source;
                if (!fonts.Contains(name)) fonts.Add(name);
            }
            return fonts;
        }
        catch
        {
            return new ObservableCollection<string> { "Arial", "Times New Roman", "Courier New" };
        }
    }

    // ==== Свойства: Форма ====
    [ObservableProperty] private string _tagWidth = "50";
    [ObservableProperty] private string _tagHeight = "25";
    [ObservableProperty] private string _selectedShape = "Скруглённый прямоугольник";
    [ObservableProperty] private string _selectedCornerStyle = "Скругление";
    [ObservableProperty] private string _cornerSize = "3";
    [ObservableProperty] private bool _individualCorners;
    [ObservableProperty] private string _selectedCornerStyleTR = "Скругление";
    [ObservableProperty] private string _selectedCornerStyleBR = "Скругление";
    [ObservableProperty] private string _selectedCornerStyleBL = "Скругление";

    // ==== Свойства: Отверстие ====
    [ObservableProperty] private string _selectedHoleKind = "Круглое";
    [ObservableProperty] private string _holeDiameter = "4";
    [ObservableProperty] private string _holeWidth = "8";
    [ObservableProperty] private string _holeHeight = "3";
    [ObservableProperty] private string _selectedHolePosition = "Сверху по центру";
    [ObservableProperty] private string _holeOffset = "2.5";
    [ObservableProperty] private string _holeCustomX = "0";
    [ObservableProperty] private string _holeCustomY = "0";

    // ==== Свойства: Текст ====
    [ObservableProperty] private string _selectedFontFamily = "Arial";
    [ObservableProperty] private string _fontSizeMm = "8";
    [ObservableProperty] private bool _textBold;
    [ObservableProperty] private bool _textItalic;
    [ObservableProperty] private bool _textUnderline;
    [ObservableProperty] private bool _textStrikeThrough;
    [ObservableProperty] private string _selectedTextAlignment = "По центру";
    [ObservableProperty] private string _selectedVerticalAlignment = "Посередине";
    [ObservableProperty] private string _letterSpacing = "0";
    [ObservableProperty] private string _lineSpacing = "1.2";
    [ObservableProperty] private bool _textAutoFit = true;
    [ObservableProperty] private string _textOffsetX = "0";
    [ObservableProperty] private string _textOffsetY = "0";

    // ==== Свойства: Нумерация ====
    [ObservableProperty] private string _numberTemplate = "{{number}}";
    [ObservableProperty] private string _numberPrefix = "";
    [ObservableProperty] private string _numberSuffix = "";
    [ObservableProperty] private string _startNumber = "1";
    [ObservableProperty] private string _numberStep = "1";
    [ObservableProperty] private string _leadingZeros = "0";
    [ObservableProperty] private string _tagCount = "48";

    // ==== Свойства: Логотип ====
    [ObservableProperty] private string _logoPath = "";
    [ObservableProperty] private string _logoWidth = "12";
    [ObservableProperty] private string _logoHeight = "12";
    [ObservableProperty] private string _selectedLogoAnchor = "По центру";
    [ObservableProperty] private string _logoOffsetX = "2";
    [ObservableProperty] private string _logoOffsetY = "2";
    [ObservableProperty] private string _logoOpacity = "1";
    private double? _logoAspectRatio;
    private bool _updatingLogoSize;

    partial void OnLogoWidthChanged(string value)
    {
        if (_updatingLogoSize || string.IsNullOrWhiteSpace(LogoPath)) return;
        UpdateLogoHeightFromWidth(value);
    }

    partial void OnLogoHeightChanged(string value)
    {
        if (_updatingLogoSize || string.IsNullOrWhiteSpace(LogoPath)) return;
        UpdateLogoWidthFromHeight(value);
    }


    // ==== Свойства: Поворот ====
    [ObservableProperty] private double _selectedRotationAngle = 0;
    [ObservableProperty] private string _rotationCustom = "0";

    // ==== Свойства: Лист ====
    [ObservableProperty] private string _sheetWidth = "210";
    [ObservableProperty] private string _sheetHeight = "297";
    [ObservableProperty] private string _sheetMargin = "10";
    [ObservableProperty] private string _spacingX = "3";
    [ObservableProperty] private string _copiesPerRow = "0";
    [ObservableProperty] private string _spacingY = "3";

    // ==== Свойства: Цвета ====
    [ObservableProperty] private SpotColorItem _selectedCutColor = new("Красный", "#FF0000");
    [ObservableProperty] private SpotColorItem _selectedTextColor = new("Чёрный", "#000000");
    [ObservableProperty] private SpotColorItem _selectedLogoColor = new("Синий", "#1E5AFF");
    [ObservableProperty] private SpotColorItem _selectedHoleColor = new("Зелёный", "#00AA00");

    // ==== Прочее ====
    [ObservableProperty] private string _dataFilePath = "";
    [ObservableProperty] private string _dataStatus = "Источник данных не выбран — нумерация по счётчику.";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private double _previewZoom = 1.0;
    [ObservableProperty] private double _previewPanX;
    [ObservableProperty] private double _previewPanY;
    private Point _previewDragStart;
    private double _previewPanStartX;
    private double _previewPanStartY;
    private bool _previewDragging;

    public ObservableCollection<LayerViewModel> Layers { get; } = new();

    public ICommand NewProjectCommand { get; }
    public ICommand OpenProjectCommand { get; }
    public ICommand SaveProjectCommand { get; }
    public ICommand ExitCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand GenerateCommand { get; }
    public ICommand BrowseDataCommand { get; }
    public ICommand BrowseLogoCommand { get; }
    public ICommand BrowseFontCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ShowHelpCommand { get; }
    public ICommand ShowAboutCommand { get; }
    public ICommand ToggleThemeCommand { get; }

    // ==== Живой предпросмотр ====
    private void SchedulePreview()
    {
        if (_previewTimer == null)
        {
            _previewTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _previewTimer.Tick += (_, _) =>
            {
                _previewTimer!.Stop();
                RefreshPreview();
            };
        }

        _previewTimer.Stop();
        _previewTimer.Start();
    }

    // ==== Команды ====
    private void NewProject()
    {
        _project = new TagProject();
        _projectPath = null;
        UpdateStatus("Новый проект создан");
        RefreshPreview();
    }

    private void OpenProject()
    {
        var dlg = new OpenFileDialog { Filter = "NumTag Project (*.ntag)|*.ntag" };
        if (dlg.ShowDialog(_window) != true) return;
        try
        {
            _project = TagProject.Load(dlg.FileName);
            _projectPath = dlg.FileName;
            ApplyProjectToUi();
            UpdateStatus($"Открыт проект: {Path.GetFileName(dlg.FileName)}");
            RefreshPreview();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Open project failed", ex);
            MessageBox.Show(_window, $"Не удалось открыть проект: {ex.Message}", "NumTag Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SaveProject()
    {
        if (_projectPath == null)
        {
            var dlg = new SaveFileDialog { Filter = "NumTag Project (*.ntag)|*.ntag", FileName = "project.ntag" };
            if (dlg.ShowDialog(_window) != true) return;
            _projectPath = dlg.FileName;
        }

        ApplyUiToProject();
        _project.Save(_projectPath);
        UpdateStatus($"Проект сохранён: {_projectPath}");
    }

    private readonly Stack<TagProject> _undoStack = new();
    private readonly Stack<TagProject> _redoStack = new();

    private void PushUndo()
    {
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(_project);
        _undoStack.Push(Newtonsoft.Json.JsonConvert.DeserializeObject<TagProject>(json)!);
    }

    private bool CanUndo() => _undoStack.Count > 0;
    private bool CanRedo() => _redoStack.Count > 0;

    private void Undo()
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push(_project);
        _project = _undoStack.Pop();
        ApplyProjectToUi();
        RefreshPreview();
        UpdateStatus("Отменено");
    }

    private void Redo()
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push(_project);
        _project = _redoStack.Pop();
        ApplyProjectToUi();
        RefreshPreview();
        UpdateStatus("Повторено");
    }

    private void BrowseData()
    {
        var dlg = new OpenFileDialog { Filter = "Excel/CSV (*.xlsx;*.csv)|*.xlsx;*.csv" };
        if (dlg.ShowDialog(_window) != true) return;
        DataFilePath = dlg.FileName;
        try
        {
            var table = DataSourceFactory.Create(dlg.FileName).Load();
            var required = PlaceholderResolver.ExtractColumnRefs(_project.Template.Number.Template);
            var validation = DataValidator.Validate(table, required);
            DataStatus = validation.IsValid
                ? $"Загружено строк: {table.RowCount}. " +
                  (validation.Warnings.Count > 0 ? string.Join(" ", validation.Warnings) : "")
                : "Ошибки: " + string.Join(" ", validation.Errors);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Data load failed", ex);
            DataStatus = $"Ошибка загрузки: {ex.Message}";
        }
    }

    private void BrowseLogo()
    {
        var dlg = new OpenFileDialog { Filter = "Логотип (*.svg;*.png)|*.svg;*.png" };
        if (dlg.ShowDialog(_window) != true) return;
        LogoPath = dlg.FileName;
        _project.Template.Logo.EmbeddedDataBase64 = Convert.ToBase64String(File.ReadAllBytes(dlg.FileName));
        SelectedLogoAnchor = "По центру";
        LogoOffsetX = "0";
        LogoOffsetY = "0";
        CaptureLogoAspectRatio();

        // Сохраняем пропорции: высота = ширина × (h/w) исходного PNG
        try
        {
            if (Path.GetExtension(dlg.FileName).Equals(".svg", StringComparison.OrdinalIgnoreCase))
                return;
            var bmp = new System.Windows.Media.Imaging.BitmapImage(new Uri(dlg.FileName));
            var aspect = (double)bmp.PixelHeight / bmp.PixelWidth;
            if (double.TryParse(LogoWidth.Replace(',', '.'),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var w) && w > 0)
            {
                _updatingLogoSize = true;
                try { LogoHeight = (w * aspect).ToString("0.##"); }
                finally { _updatingLogoSize = false; }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Logo aspect: " + ex.Message);
        }
    }

    public void StartPreviewDrag(Point point)
    {
        _previewDragging = true;
        _previewDragStart = point;
        _previewPanStartX = PreviewPanX;
        _previewPanStartY = PreviewPanY;
    }

    public void MovePreviewDrag(Point point)
    {
        if (!_previewDragging) return;
        PreviewPanX = _previewPanStartX + point.X - _previewDragStart.X;
        PreviewPanY = _previewPanStartY + point.Y - _previewDragStart.Y;
    }

    public void EndPreviewDrag() => _previewDragging = false;

    public void ZoomByWheel(int delta)
    {
        PreviewZoom = Math.Clamp(Math.Round(PreviewZoom + (delta > 0 ? 0.05 : -0.05), 2), 0.25, 4.0);
    }

    private void BrowseFont()
    {
        var dlg = new OpenFileDialog { Filter = "Шрифты (*.ttf;*.otf)|*.ttf;*.otf" };
        if (dlg.ShowDialog(_window) == true)
            SelectedFontFamily = dlg.FileName;
    }

    private void UpdateLogoHeightFromWidth(string widthText)
    {
        if (!TryGetLogoAspect(out var aspect) || !double.TryParse(widthText.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width) || width <= 0) return;
        _updatingLogoSize = true;
        try { LogoHeight = (width * aspect).ToString("0.##"); }
        finally { _updatingLogoSize = false; }
    }

    private void UpdateLogoWidthFromHeight(string heightText)
    {
        if (!TryGetLogoAspect(out var aspect) || aspect <= 0 || !double.TryParse(heightText.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var height) || height <= 0) return;
        _updatingLogoSize = true;
        try { LogoWidth = (height / aspect).ToString("0.##"); }
        finally { _updatingLogoSize = false; }
    }

    private bool TryGetLogoAspect(out double aspect)
    {
        aspect = _logoAspectRatio ?? 0;
        if (aspect > 0) return true;
        try
        {
            if (!File.Exists(LogoPath)) return false;
            if (Path.GetExtension(LogoPath).Equals(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var root = XDocument.Load(LogoPath).Root;
                var viewBox = root?.Attribute("viewBox")?.Value?.Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries);
                if (viewBox is { Length: 4 } && double.TryParse(viewBox[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var viewWidth) && double.TryParse(viewBox[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var viewHeight) && viewWidth > 0 && viewHeight > 0)
                    aspect = viewHeight / viewWidth;
                else if (root is not null && double.TryParse(StripSvgUnit(root.Attribute("width")?.Value), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width) && double.TryParse(StripSvgUnit(root.Attribute("height")?.Value), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var height) && width > 0 && height > 0)
                    aspect = height / width;
                _logoAspectRatio = aspect > 0 ? aspect : null;
                return aspect > 0;
            }
            var bitmap = new System.Windows.Media.Imaging.BitmapImage(new Uri(LogoPath));
            if (bitmap.PixelWidth <= 0) return false;
            aspect = (double)bitmap.PixelHeight / bitmap.PixelWidth;
            _logoAspectRatio = aspect;
            return aspect > 0;
        }
        catch { return false; }
    }

    private void CaptureLogoAspectRatio() => _ = TryGetLogoAspect(out _);

    private static string StripSvgUnit(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : new string(value.Trim().TakeWhile(c => char.IsDigit(c) || c is '.' or ',' or '-' or '+').ToArray()).Replace(',', '.');

    private void GenerateAndPreview()
    {
        PushUndo();
        ApplyUiToProject();

        DataTable? table = null;
        if (File.Exists(DataFilePath))
        {
            try { table = DataSourceFactory.Create(DataFilePath).Load(); }
            catch (Exception ex) { AppLogger.Warn("Data load: " + ex.Message); }
        }

        _batch = BatchGenerator.Generate(_project, table);
        var engine = new SheetLayoutEngine();
        _layout = engine.Layout(_project, _batch);

        var warnings = _layout.Warnings.Count > 0
            ? " Предупреждения: " + string.Join("; ", _layout.Warnings)
            : "";
        UpdateStatus($"Сгенерировано: {_layout.TagCount} номерков, листов: {_layout.Pages.Count}.{warnings}");
        RefreshPreview();
    }

    private bool CanExport() => _layout is { Pages.Count: > 0 };

    private void Export()
    {
        if (CanExport() == false) return;
        if (_layout == null) { GenerateAndPreview(); }
        if (_layout == null || _layout.Pages.Count == 0) return;

        var dlg = new SaveFileDialog
        {
            Filter = "SVG (*.svg)|*.svg",
            DefaultExt = ".svg",
            FileName = "numtag.svg"
        };
        if (dlg.ShowDialog(_window) != true) return;

        var options = new ExportOptions();

        // Нормализация логотипа: Corel-совместимый PNG печатного качества.
        // Без него SVG-логотип в SVG-экспорте молча терялся при импорте в CorelDRAW.
        LogoNormalizationResult? logoNormalization = null;
        if (options.IncludeLogo && (!string.IsNullOrEmpty(_project.Template.Logo.SourcePath) || !string.IsNullOrEmpty(_project.Template.Logo.EmbeddedDataBase64)))
        {
            logoNormalization = LogoNormalizer.Normalize(_project.Template.Logo);
            options.LogoPngOverrideBase64 = logoNormalization.PngBase64;
        }

        var pages = SheetGeometryBuilder.Build(_project, _layout, options);
        var (sw, sh) = _project.Sheet.GetSizeMm();

        try
        {
            switch (Path.GetExtension(dlg.FileName).ToLowerInvariant())
            {
                case ".svg":
                    new SvgExporter().Export(pages, dlg.FileName, sw, sh);
                    break;
                default:
                    MessageBox.Show(_window, "Доступен только экспорт в SVG.", "NumTag Studio");
                    return;
            }

            AppLogger.Info($"Exported to {dlg.FileName}");
            var status = $"Экспортировано: {dlg.FileName}";
            if (logoNormalization?.Warning is { } logoWarning)
            {
                AppLogger.Warn("Logo normalization: " + logoWarning);
                status += $"\nПредупреждение: {logoWarning}";
            }
            UpdateStatus(status);
            MessageBox.Show(_window, $"Файл сохранён:\n{dlg.FileName}{(logoNormalization?.Warning is null ? "" : $"\n\nПредупреждение: {logoNormalization.Warning}")}", "Экспорт завершён",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Export failed", ex);
            MessageBox.Show(_window, $"Ошибка экспорта: {ex.Message}", "NumTag Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportDwg(string dwgPath, ExportOptions options)
    {
        var dxfTemp = Path.ChangeExtension(Path.GetTempFileName(), ".dxf");
        var pages = SheetGeometryBuilder.Build(_project, _layout!, options);
        new DxfExporter().Export(pages, dxfTemp, _project.Units);

        var converter = DwgConverterFactory.Create();
        var result = converter.ConvertAsync(dxfTemp, dwgPath).GetAwaiter().GetResult();
        if (!result.Success)
            throw new InvalidOperationException(result.Error ?? "DWG conversion failed");

        if (result.OutputPath != dwgPath)
        {
            UpdateStatus("DWG-конвертер недоступен — сохранён DXF (открывается всеми CAD).");
        }
    }

    private void ShowHelp()
    {
        var win = new HelpWindow { Owner = _window };
        win.ShowDialog();
    }

    private void ShowAbout()
    {
        var win = new AboutWindow { Owner = _window };
        win.ShowDialog();
    }

    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        var uri = new Uri($"Themes/{(IsDarkTheme ? "Dark" : "Light")}.xaml", UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };
        Application.Current.Resources.MergedDictionaries[0] = dict;
    }

    // ==== Синхронизация UI <-> Model ====
    private void ApplyUiToProject()
    {
        var t = _project.Template;
        t.Shape = SelectedShape switch
        {
            "Прямоугольник" => TagShapeKind.Rectangle,
            "Овал" => TagShapeKind.Oval,
            "Круг" => TagShapeKind.Circle,
            "Бирка со срезанными углами" => TagShapeKind.ChamferedRect,
            "Пользовательский полигон" => TagShapeKind.CustomPolygon,
            _ => TagShapeKind.RoundedRect
        };
        t.WidthMm = Parse(TagWidth, 50);
        t.HeightMm = Parse(TagHeight, 25);
        t.CornerRadiusMm = Parse(CornerSize, 3);
        t.CornerStyle = ParseCornerStyle(SelectedCornerStyle);
        t.IndividualCorners = IndividualCorners;
        t.CornerStyleTR = ParseCornerStyle(SelectedCornerStyleTR);
        t.CornerStyleBR = ParseCornerStyle(SelectedCornerStyleBR);
        t.CornerStyleBL = ParseCornerStyle(SelectedCornerStyleBL);

        // Отверстие
        t.Hole.Kind = SelectedHoleKind switch
        {
            "Нет" => HoleKind.None,
            "Круглое" => HoleKind.Circle,
            "Овальное" => HoleKind.Oval,
            _ => HoleKind.Slot
        };
        t.Hole.Diameter = Parse(HoleDiameter, 4);
        t.Hole.Width = Parse(HoleWidth, 8);
        t.Hole.Height = Parse(HoleHeight, 3);
        t.Hole.Position = SelectedHolePosition switch
        {
            "Слева" => HolePosition.LeftCenter,
            "Справа" => HolePosition.RightCenter,
            "Снизу" => HolePosition.BottomCenter,
            "Произвольная" => HolePosition.Custom,
            _ => HolePosition.TopCenter
        };
        t.Hole.OffsetFromEdge = Parse(HoleOffset, 2.5);
        t.Hole.CustomX = Parse(HoleCustomX, 0);
        t.Hole.CustomY = Parse(HoleCustomY, 0);

        // Текст
        t.Text.FontFamily = SelectedFontFamily;
        t.Text.SizeMm = Parse(FontSizeMm, 8);
        t.Text.Bold = TextBold;
        t.Text.Italic = TextItalic;
        t.Text.Underline = TextUnderline;
        t.Text.StrikeThrough = TextStrikeThrough;
        t.Text.Align = SelectedTextAlignment switch
        {
            "Слева" => NumTag.Core.Document.TextAlignment.Left,
            "Справа" => NumTag.Core.Document.TextAlignment.Right,
            _ => NumTag.Core.Document.TextAlignment.Center
        };
        t.Text.VAlign = SelectedVerticalAlignment switch
        {
            "Сверху" => TextVerticalAlign.Top,
            "Снизу" => TextVerticalAlign.Bottom,
            _ => TextVerticalAlign.Middle
        };
        t.Text.LetterSpacing = Parse(LetterSpacing, 0);
        t.Text.LineSpacing = Parse(LineSpacing, 1.2);
        t.Text.AutoFit = TextAutoFit;
        t.Text.OffsetXMm = Parse(TextOffsetX, 0);
        t.Text.OffsetYMm = Parse(TextOffsetY, 0);

        // Нумерация
        t.Number.Template = NumberTemplate;
        t.Number.Prefix = NumberPrefix;
        t.Number.Suffix = NumberSuffix;
        t.Number.StartNumber = (long)Parse(StartNumber, 1);
        t.Number.Step = (long)Parse(NumberStep, 1);
        t.Number.LeadingZeros = (int)Parse(LeadingZeros, 0);
        _project.TagCount = (int)Parse(TagCount, 48);

        // Логотип
        t.Logo.SourcePath = File.Exists(LogoPath) ? LogoPath : null;
        t.Logo.Format = Path.GetExtension(LogoPath).Equals(".svg", StringComparison.OrdinalIgnoreCase)
            ? LogoFormat.Svg
            : LogoFormat.Png;
        t.Logo.WidthMm = Parse(LogoWidth, 12);
        t.Logo.HeightMm = Parse(LogoHeight, 12);
        t.Logo.Anchor = SelectedLogoAnchor switch
        {
            "Сверху по центру" => LogoAnchor.TopCenter,
            "Сверху справа" => LogoAnchor.TopRight,
            "Слева" => LogoAnchor.MiddleLeft,
            "По центру" => LogoAnchor.Center,
            "Справа" => LogoAnchor.MiddleRight,
            "Снизу слева" => LogoAnchor.BottomLeft,
            "Снизу по центру" => LogoAnchor.BottomCenter,
            "Снизу справа" => LogoAnchor.BottomRight,
            _ => LogoAnchor.TopLeft
        };
        t.Logo.OffsetXMm = Parse(LogoOffsetX, 2);
        t.Logo.OffsetYMm = Parse(LogoOffsetY, 2);
        t.Logo.Opacity = Math.Clamp(Parse(LogoOpacity, 1), 0, 1);

        // Поворот: приоритет — произвольный угол, иначе выбранный из списка
        var rotation = Parse(RotationCustom, 0);
        _project.Layout.Rotation = Math.Abs(rotation) > 0.01 ? rotation : SelectedRotationAngle;

        // Лист — пользовательские размеры
        _project.Sheet.Format = SheetFormat.Custom;
        _project.Sheet.CustomWidthMm = Parse(SheetWidth, 210);
        _project.Sheet.CustomHeightMm = Parse(SheetHeight, 297);
        _project.Sheet.MarginMm = Parse(SheetMargin, 10);
        _project.Layout.SpacingX = Parse(SpacingX, 3);
        _project.Layout.SpacingY = Parse(SpacingY, 3);

        // Кол-во в строке (0 = авто по ширине листа)
        var perRow = (int)Parse(CopiesPerRow, 0);
        _project.Layout.UseCopiesPerRow = perRow > 0;
        _project.Layout.CopiesPerRow = perRow;

        // Цвета слоёв
        SetLayerColor(LayerKind.Cut, "#FF0000");
        SetLayerColor(LayerKind.Text, "#000000");
        SetLayerColor(LayerKind.Logo, "#000000");
        SetLayerColor(LayerKind.Hole, "#FF0000");

        _project.DataSourcePath = File.Exists(DataFilePath) ? DataFilePath : null;
    }

    private void SetLayerColor(LayerKind kind, string hex)
    {
        var layer = _project.Layers.FirstOrDefault(l => l.Kind == kind);
        if (layer != null) layer.ColorHex = hex;
    }

    private static CornerStyle ParseCornerStyle(string s) => s switch
    {
        "Фаска" => CornerStyle.Chamfer,
        "Выемка" => CornerStyle.Notch,
        _ => CornerStyle.Round
    };

    private static string CornerStyleToString(CornerStyle s) => s switch
    {
        CornerStyle.Chamfer => "Фаска",
        CornerStyle.Notch => "Выемка",
        _ => "Скругление"
    };

    private void ApplyProjectToUi()
    {
        var t = _project.Template;
        TagWidth = t.WidthMm.ToString("0.##");
        TagHeight = t.HeightMm.ToString("0.##");
        CornerSize = t.CornerRadiusMm.ToString("0.##");
        SelectedCornerStyle = CornerStyleToString(t.CornerStyle);
        IndividualCorners = t.IndividualCorners;
        SelectedCornerStyleTR = CornerStyleToString(t.CornerStyleTR);
        SelectedCornerStyleBR = CornerStyleToString(t.CornerStyleBR);
        SelectedCornerStyleBL = CornerStyleToString(t.CornerStyleBL);
        SelectedShape = t.Shape switch
        {
            TagShapeKind.Rectangle => "Прямоугольник",
            TagShapeKind.Oval => "Овал",
            TagShapeKind.Circle => "Круг",
            TagShapeKind.ChamferedRect => "Бирка со срезанными углами",
            TagShapeKind.CustomPolygon => "Пользовательский полигон",
            _ => "Скруглённый прямоугольник"
        };

        SelectedHoleKind = t.Hole.Kind switch
        {
            HoleKind.None => "Нет",
            HoleKind.Circle => "Круглое",
            HoleKind.Oval => "Овальное",
            _ => "Щелевое"
        };
        HoleDiameter = t.Hole.Diameter.ToString("0.##");
        HoleWidth = t.Hole.Width.ToString("0.##");
        HoleHeight = t.Hole.Height.ToString("0.##");
        SelectedHolePosition = t.Hole.Position switch
        {
            HolePosition.LeftCenter => "Слева",
            HolePosition.RightCenter => "Справа",
            HolePosition.BottomCenter => "Снизу",
            HolePosition.Custom => "Произвольная",
            _ => "Сверху по центру"
        };
        HoleOffset = t.Hole.OffsetFromEdge.ToString("0.##");
        HoleCustomX = t.Hole.CustomX.ToString("0.##");
        HoleCustomY = t.Hole.CustomY.ToString("0.##");

        SelectedFontFamily = t.Text.FontFamily;
        FontSizeMm = t.Text.SizeMm.ToString("0.##");
        TextBold = t.Text.Bold;
        TextItalic = t.Text.Italic;
        TextUnderline = t.Text.Underline;
        TextStrikeThrough = t.Text.StrikeThrough;
        SelectedTextAlignment = t.Text.Align switch
        {
            NumTag.Core.Document.TextAlignment.Left => "Слева",
            NumTag.Core.Document.TextAlignment.Right => "Справа",
            _ => "По центру"
        };
        SelectedVerticalAlignment = t.Text.VAlign switch
        {
            TextVerticalAlign.Top => "Сверху",
            TextVerticalAlign.Bottom => "Снизу",
            _ => "Посередине"
        };
        LetterSpacing = t.Text.LetterSpacing.ToString("0.##");
        LineSpacing = t.Text.LineSpacing.ToString("0.##");
        TextAutoFit = t.Text.AutoFit;
        TextOffsetX = t.Text.OffsetXMm.ToString("0.##");
        TextOffsetY = t.Text.OffsetYMm.ToString("0.##");

        NumberTemplate = t.Number.Template;
        NumberPrefix = t.Number.Prefix;
        NumberSuffix = t.Number.Suffix;
        StartNumber = t.Number.StartNumber.ToString();
        NumberStep = t.Number.Step.ToString();
        LeadingZeros = t.Number.LeadingZeros.ToString();
        TagCount = _project.TagCount.ToString();

        LogoPath = t.Logo.SourcePath ?? "";
        LogoWidth = t.Logo.WidthMm.ToString("0.##");
        LogoHeight = t.Logo.HeightMm.ToString("0.##");
        SelectedLogoAnchor = t.Logo.Anchor switch
        {
            LogoAnchor.TopCenter => "Сверху по центру",
            LogoAnchor.TopRight => "Сверху справа",
            LogoAnchor.MiddleLeft => "Слева",
            LogoAnchor.Center => "По центру",
            LogoAnchor.MiddleRight => "Справа",
            LogoAnchor.BottomLeft => "Снизу слева",
            LogoAnchor.BottomCenter => "Снизу по центру",
            LogoAnchor.BottomRight => "Снизу справа",
            _ => "Сверху слева"
        };
        LogoOffsetX = t.Logo.OffsetXMm.ToString("0.##");
        LogoOffsetY = t.Logo.OffsetYMm.ToString("0.##");
        LogoOpacity = t.Logo.Opacity.ToString("0.##");

        var rotation = _project.Layout.Rotation;
        RotationCustom = rotation.ToString("0.##");
        SelectedRotationAngle = RotationAngles.Contains(rotation) ? rotation : 0;

        var (sw, shh) = _project.Sheet.GetSizeMm();
        SheetWidth = sw.ToString("0.##");
        SheetHeight = shh.ToString("0.##");
        SheetMargin = _project.Sheet.MarginMm.ToString("0.##");
        SpacingX = _project.Layout.SpacingX.ToString("0.##");
        SpacingY = _project.Layout.SpacingY.ToString("0.##");

        DataFilePath = _project.DataSourcePath ?? "";

        SelectedCutColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Cut)) ?? SpotColors[0];
        SelectedTextColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Text)) ?? SpotColors[1];
        SelectedLogoColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Logo)) ?? SpotColors[2];
        SelectedHoleColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Hole)) ?? SpotColors[4];

        Layers.Clear();
        foreach (var l in _project.Layers)
            Layers.Add(new LayerViewModel(l));
    }

    private string GetLayerColor(LayerKind kind)
        => _project.Layers.FirstOrDefault(l => l.Kind == kind)?.ColorHex ?? "#000000";

    private void UpdateStatus(string text)
    {
        StatusText = text;
    }

    private static double Parse(string s, double fallback)
    {
        return double.TryParse(s.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var v) ||
               double.TryParse(s, out v)
            ? v
            : fallback;
    }

    // ==== Превью ====
    public void RefreshPreview()
    {
        ApplyUiToProject();
        // Раскладка всегда пересчитывается: параметры могли измениться
        _batch = BatchGenerator.Generate(_project, TryLoadDataTable());
        _layout = new SheetLayoutEngine().Layout(_project, _batch);

        try
        {
            using var bmp = RenderSheetPreview(_project, _layout, PreviewZoom);
            _window.PreviewImage.Source = ToBitmapImage(bmp);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Preview failed", ex);
        }
    }

    /// <summary>Загружает таблицу данных, если путь задан и файл читается.</summary>
    private NumTag.Core.Data.DataTable? TryLoadDataTable()
    {
        if (!File.Exists(DataFilePath)) return null;
        try { return NumTag.Core.Data.DataSourceFactory.Create(DataFilePath).Load(); }
        catch { return null; }
    }

    private SKBitmap RenderSheetPreview(TagProject project, LayoutResult layout, double previewZoom)
    {
        var (sw, sh) = project.Sheet.GetSizeMm();
        var scale = Math.Min(16.0, Math.Max(0.5, 1600.0 / sw));
        var bmp = new SKBitmap((int)(sw * scale), (int)(sh * scale));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.White);
        canvas.Scale((float)scale);

        using var border = new SKPaint { Color = SKColors.LightGray, StrokeWidth = 0.5f, Style = SKPaintStyle.Stroke };
        canvas.DrawRect(0, 0, (float)sw, (float)sh, border);

        foreach (var page in layout.Pages)
        {
            foreach (var tag in page.Tags)
            {
                _renderer.DrawTagAt(canvas, project.Template, tag.Data, project,
                    tag.Position.X, tag.Position.Y, tag.Rotation);
            }
            break; // превью — только первый лист
        }

        return bmp;
    }

    private static BitmapImage ToBitmapImage(SKBitmap skia)
    {
        var image = skia.Encode(SKEncodedImageFormat.Png, 100);
        var bmp = new BitmapImage();
        using (var stream = new MemoryStream(image.ToArray()))
        {
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
        }
        bmp.Freeze();
        return bmp;
    }
}

/// <summary>Плашечный цвет для выбора в UI.</summary>
public record SpotColorItem(string Name, string Hex);

/// <summary>ViewModel слоя для отображения в списке.</summary>
public class LayerViewModel
{
    private readonly TagLayer _layer;

    public LayerViewModel(TagLayer layer) => _layer = layer;

    public string DisplayName => _layer.Name;
    public string ColorHex => _layer.ColorHex;
}

/// <summary>Простая реализация ICommand.</summary>
public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}
