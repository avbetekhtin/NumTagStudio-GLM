using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using Newtonsoft.Json;
using NumTag.App.Export;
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
using PropertyChangedEventArgs = System.ComponentModel.PropertyChangedEventArgs;
using PropertyChangedEventHandler = System.ComponentModel.PropertyChangedEventHandler;

namespace NumTag.App.ViewModels;

/// <summary>
/// ViewModel главного окна: редактор шаблона, данные, раскладка, экспорт.
/// Предпросмотр обновляется автоматически при изменении любого параметра (debounce 200 мс).
/// </summary>
public partial class MainViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private readonly MainWindow _window;
    private readonly SkiaTagRenderer _renderer = new();
    private readonly SkiaTextMeasurer _textMeasurer = new();
    private TagProject _project;
    private LayoutResult? _layout;
    private List<TagData> _batch = new();
    private string? _projectPath;
    private System.Windows.Threading.DispatcherTimer? _previewTimer;
    private bool _isDirty;
    private bool _suppressStateChanges;
    private bool _updatingUi;
    private bool _updatingRotation;
    private bool _updatingPreviewPage;
    private bool _restoringHistory;
    private bool _invalidInputActive;
    private string? _embeddedLogoSource;
    private double? _logoAspectRatio;
    private bool _updatingLogoSize;

    private readonly List<TagProject> _undoStack = new();
    private readonly List<TagProject> _redoStack = new();
    private const int MaxUndoDepth = 40;

    private const string DefaultDataStatus = "Источник данных не выбран — нумерация по счётчику.";
    private const string DefaultPolygonPoints = "0,0; 1,0; 1,0.75; 0.5,1; 0,0.75";
    private static readonly JsonSerializerSettings CloneSettings = new()
    {
        TypeNameHandling = TypeNameHandling.None,
        NullValueHandling = NullValueHandling.Ignore,
        ObjectCreationHandling = ObjectCreationHandling.Replace
    };
    private static readonly Regex HexColorRegex = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);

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
        BrowseDataCommand = new RelayCommand(_ => BrowseData());
        BrowseLogoCommand = new RelayCommand(_ => BrowseLogo());
        BrowseFontCommand = new RelayCommand(_ => BrowseFont());
        ExportCommand = new RelayCommand(_ => Export(), _ => CanExport());
        ZoomInCommand = new RelayCommand(_ => PreviewZoom = Math.Min(4.0, Math.Round(PreviewZoom + 0.05, 2)));
        ZoomOutCommand = new RelayCommand(_ => PreviewZoom = Math.Max(0.25, Math.Round(PreviewZoom - 0.05, 2)));
        PreviousPageCommand = new RelayCommand(_ => PreviewPageIndex = Math.Max(0, PreviewPageIndex - 1), _ => PreviewPageIndex > 0);
        NextPageCommand = new RelayCommand(_ => PreviewPageIndex = Math.Min(PreviewPageCount - 1, PreviewPageIndex + 1), _ => PreviewPageIndex < PreviewPageCount - 1);
        ShowHelpCommand = new RelayCommand(_ => ShowHelp());
        ShowAboutCommand = new RelayCommand(_ => ShowAbout());
        ToggleThemeCommand = new RelayCommand(_ => ToggleTheme());

        PropertyChanged += OnViewModelPropertyChanged;

        _suppressStateChanges = true;
        try
        {
            ApplyProjectToUi();
            RefreshPreview();
        }
        finally
        {
            _suppressStateChanges = false;
        }
        _isDirty = false;
        ClearHistory();
        StatusText = "Готово.";
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StatusText) or nameof(DataStatus) or nameof(IsDarkTheme) or nameof(Layers)
            or nameof(PreviewZoom) or nameof(PreviewPanX) or nameof(PreviewPanY)
            or nameof(PreviewPageIndex) or nameof(PreviewPageCount) or nameof(PreviewPageText))
            return;

        if (!_suppressStateChanges) _isDirty = true;
        SchedulePreview();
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
    public ObservableCollection<string> SheetFormats { get; } = new() { "A4", "A3", "A5", "Letter", "Custom" };
    public ObservableCollection<string> SheetOrientations { get; } = new() { "Книжная", "Альбомная" };
    public ObservableCollection<string> LayoutModes { get; } = new() { "Сетка", "Автоупаковка" };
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
    [ObservableProperty] private string _tagHeight = "70";
    [ObservableProperty] private string _selectedShape = "Скруглённый прямоугольник";
    [ObservableProperty] private string _selectedCornerStyle = "Скругление";
    [ObservableProperty] private string _cornerSize = "20";
    [ObservableProperty] private bool _individualCorners;
    [ObservableProperty] private string _selectedCornerStyleTR = "Скругление";
    [ObservableProperty] private string _selectedCornerStyleBR = "Скругление";
    [ObservableProperty] private string _selectedCornerStyleBL = "Скругление";
    [ObservableProperty] private string _customPolygonPoints = DefaultPolygonPoints;

    // ==== Свойства: Отверстие ====
    [ObservableProperty] private string _selectedHoleKind = "Круглое";
    [ObservableProperty] private string _holeDiameter = "15";
    [ObservableProperty] private string _holeWidth = "8";
    [ObservableProperty] private string _holeHeight = "3";
    [ObservableProperty] private string _selectedHolePosition = "Сверху по центру";
    [ObservableProperty] private string _holeOffset = "10";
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
    [ObservableProperty] private string _logoOffsetX = "0";
    [ObservableProperty] private string _logoOffsetY = "0";
    [ObservableProperty] private string _logoOpacity = "1";

    partial void OnLogoWidthChanged(string value)
    {
        if (_updatingUi || _updatingLogoSize || string.IsNullOrWhiteSpace(LogoPath)) return;
        UpdateLogoHeightFromWidth(value);
    }

    partial void OnLogoHeightChanged(string value)
    {
        if (_updatingUi || _updatingLogoSize || string.IsNullOrWhiteSpace(LogoPath)) return;
        UpdateLogoWidthFromHeight(value);
    }

    // ==== Свойства: Поворот ====
    [ObservableProperty] private double _selectedRotationAngle = 0;
    [ObservableProperty] private string _rotationCustom = "0";

    // ==== Свойства: Лист ====
    [ObservableProperty] private string _sheetWidth = "1220";
    [ObservableProperty] private string _sheetHeight = "610";
    [ObservableProperty] private string _sheetMargin = "10";
    [ObservableProperty] private string _spacingX = "3";
    [ObservableProperty] private string _copiesPerRow = "0";
    [ObservableProperty] private string _spacingY = "3";
    [ObservableProperty] private string _selectedSheetFormat = "Custom";
    [ObservableProperty] private string _selectedSheetOrientation = "Книжная";
    [ObservableProperty] private string _selectedLayoutMode = "Сетка";
    [ObservableProperty] private bool _autoRotate90;
    [ObservableProperty] private bool _resetNumberingPerSheet;

    // ==== Свойства: Цвета ====
    [ObservableProperty] private SpotColorItem _selectedCutColor = new("Красный", "#FF0000");
    [ObservableProperty] private SpotColorItem _selectedTextColor = new("Чёрный", "#000000");
    [ObservableProperty] private SpotColorItem _selectedLogoColor = new("Синий", "#1E5AFF");
    [ObservableProperty] private SpotColorItem _selectedHoleColor = new("Красный", "#FF0000");

    // ==== Прочее ====
    [ObservableProperty] private string _dataFilePath = "";
    [ObservableProperty] private string _dataStatus = DefaultDataStatus;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private double _previewZoom = 1.0;
    [ObservableProperty] private double _previewPanX;
    [ObservableProperty] private double _previewPanY;
    [ObservableProperty] private int _previewPageIndex;
    [ObservableProperty] private int _previewPageCount;
    private Point _previewDragStart;
    private double _previewPanStartX;
    private double _previewPanStartY;
    private bool _previewDragging;

    public string PreviewPageText => PreviewPageCount <= 0
        ? "Нет листов для предпросмотра"
        : $"Лист {PreviewPageIndex + 1} из {PreviewPageCount}";

    public ObservableCollection<LayerViewModel> Layers { get; } = new();

    public ICommand NewProjectCommand { get; }
    public ICommand OpenProjectCommand { get; }
    public ICommand SaveProjectCommand { get; }
    public ICommand ExitCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand BrowseDataCommand { get; }
    public ICommand BrowseLogoCommand { get; }
    public ICommand BrowseFontCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand PreviousPageCommand { get; }
    public ICommand NextPageCommand { get; }
    public ICommand ShowHelpCommand { get; }
    public ICommand ShowAboutCommand { get; }
    public ICommand ToggleThemeCommand { get; }

    // ==== Производные обработчики ====
    partial void OnSelectedRotationAngleChanged(double value)
    {
        if (_updatingUi || _updatingRotation) return;
        _updatingRotation = true;
        try { RotationCustom = value.ToString("0.##", CultureInfo.InvariantCulture); }
        finally { _updatingRotation = false; }
    }

    partial void OnSheetWidthChanged(string value)
    {
        if (_updatingUi) return;
        SwitchToCustomSheet();
    }

    partial void OnSheetHeightChanged(string value)
    {
        if (_updatingUi) return;
        SwitchToCustomSheet();
    }

    private void SwitchToCustomSheet()
    {
        if (SelectedSheetFormat == "Custom") return;
        _updatingUi = true;
        try { SelectedSheetFormat = "Custom"; }
        finally { _updatingUi = false; }
    }

    partial void OnSelectedSheetFormatChanged(string value)
    {
        if (_updatingUi) return;
        var fmt = ParseSheetFormat(value);
        if (fmt == SheetFormat.Custom) return;
        var (w, h) = new SheetSettings
        {
            Format = fmt,
            Orientation = ParseOrientation(SelectedSheetOrientation)
        }.GetSizeMm();
        _updatingUi = true;
        try
        {
            SheetWidth = w.ToString("0.##", CultureInfo.InvariantCulture);
            SheetHeight = h.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally { _updatingUi = false; }
    }

    partial void OnSelectedSheetOrientationChanged(string value)
    {
        if (_updatingUi) return;
        var fmt = ParseSheetFormat(SelectedSheetFormat);
        if (fmt == SheetFormat.Custom) return;
        var (w, h) = new SheetSettings
        {
            Format = fmt,
            Orientation = ParseOrientation(value)
        }.GetSizeMm();
        _updatingUi = true;
        try
        {
            SheetWidth = w.ToString("0.##", CultureInfo.InvariantCulture);
            SheetHeight = h.ToString("0.##", CultureInfo.InvariantCulture);
        }
        finally { _updatingUi = false; }
    }

    partial void OnSelectedCutColorChanged(SpotColorItem value)
    {
        if (_updatingUi || value is null) return;
        SetLayerColor(LayerKind.Cut, value.Hex);
    }

    partial void OnSelectedTextColorChanged(SpotColorItem value)
    {
        if (_updatingUi || value is null) return;
        SetLayerColor(LayerKind.Text, value.Hex);
    }

    partial void OnSelectedLogoColorChanged(SpotColorItem value)
    {
        if (_updatingUi || value is null) return;
        SetLayerColor(LayerKind.Logo, value.Hex);
    }

    partial void OnSelectedHoleColorChanged(SpotColorItem value)
    {
        if (_updatingUi || value is null) return;
        SetLayerColor(LayerKind.Hole, value.Hex);
    }

    partial void OnPreviewPageIndexChanged(int value)
    {
        OnPropertyChanged(nameof(PreviewPageText));
        if (!_updatingPreviewPage) RenderPreviewOnly();
        CommandManager.InvalidateRequerySuggested();
    }

    partial void OnPreviewPageCountChanged(int value)
    {
        OnPropertyChanged(nameof(PreviewPageText));
        CommandManager.InvalidateRequerySuggested();
    }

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

    // ==== Команды проекта ====
    private bool ConfirmDiscardChanges()
    {
        if (!_isDirty) return true;
        var result = MessageBox.Show(_window,
            "В проекте есть несохранённые изменения. Сохранить их?", "NumTag Studio",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (result == MessageBoxResult.Cancel) return false;
        if (result == MessageBoxResult.Yes) return SaveProject();
        return true;
    }

    public bool ConfirmClose() => ConfirmDiscardChanges();

    private void NewProject()
    {
        if (!ConfirmDiscardChanges()) return;
        _suppressStateChanges = true;
        try
        {
            _project = new TagProject();
            _projectPath = null;
            _embeddedLogoSource = null;
            _logoAspectRatio = null;
            ApplyProjectToUi();
        }
        finally { _suppressStateChanges = false; }
        _isDirty = false;
        _invalidInputActive = false;
        ClearHistory();
        RefreshPreview();
        UpdateStatus("Новый проект создан");
    }

    private void OpenProject()
    {
        if (!ConfirmDiscardChanges()) return;
        var dlg = new OpenFileDialog { Filter = "NumTag Project (*.ntag)|*.ntag" };
        if (dlg.ShowDialog(_window) != true) return;
        try
        {
            var loaded = TagProject.Load(dlg.FileName);
            _suppressStateChanges = true;
            try
            {
                _project = loaded;
                _projectPath = dlg.FileName;
                _embeddedLogoSource = null;
                _logoAspectRatio = null;
                ApplyProjectToUi();
            }
            finally { _suppressStateChanges = false; }
            _isDirty = false;
            _invalidInputActive = false;
            ClearHistory();
            RefreshPreview();
            UpdateStatus($"Открыт проект: {Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex)
        {
            _suppressStateChanges = false;
            AppLogger.Error("Open project failed", ex);
            MessageBox.Show(_window, $"Не удалось открыть проект: {ex.Message}", "NumTag Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private bool SaveProject()
    {
        if (!ValidateInputs(out var errors))
        {
            MessageBox.Show(_window, "Исправьте ошибки ввода перед сохранением:\n\n" + string.Join("\n", errors),
                "NumTag Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!TryLoadTable(out _))
        {
            MessageBox.Show(_window, "Источник данных содержит ошибки. Исправьте его или очистите путь к файлу:\n\n" + DataStatus,
                "NumTag Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var targetPath = _projectPath;
        if (targetPath == null)
        {
            var dlg = new SaveFileDialog { Filter = "NumTag Project (*.ntag)|*.ntag", FileName = "project.ntag" };
            if (dlg.ShowDialog(_window) != true) return false;
            targetPath = dlg.FileName;
        }

        try
        {
            ApplyUiToProject();
            _project.Save(targetPath);
            _projectPath = targetPath;
            _isDirty = false;
            UpdateStatus($"Проект сохранён: {targetPath}");
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Save project failed", ex);
            MessageBox.Show(_window, $"Не удалось сохранить проект: {ex.Message}", "NumTag Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void ClearHistory()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        CommandManager.InvalidateRequerySuggested();
    }

    private static TagProject CloneProject(TagProject project)
    {
        var json = JsonConvert.SerializeObject(project, CloneSettings);
        return JsonConvert.DeserializeObject<TagProject>(json, CloneSettings) ?? new TagProject();
    }

    private static bool ProjectsDiffer(TagProject a, TagProject b)
        => !string.Equals(JsonConvert.SerializeObject(a, CloneSettings),
            JsonConvert.SerializeObject(b, CloneSettings), StringComparison.Ordinal);

    private void PushUndo(TagProject snapshot)
    {
        _undoStack.Add(snapshot);
        if (_undoStack.Count > MaxUndoDepth)
            _undoStack.RemoveAt(0);
        _redoStack.Clear();
        CommandManager.InvalidateRequerySuggested();
    }

    private bool CanUndo() => _undoStack.Count > 0;
    private bool CanRedo() => _redoStack.Count > 0;

    private void Undo()
    {
        if (_undoStack.Count == 0) return;
        var target = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        _redoStack.Add(CloneProject(_project));
        RestoreHistoryProject(target, "Отменено");
    }

    private void Redo()
    {
        if (_redoStack.Count == 0) return;
        var target = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        _undoStack.Add(CloneProject(_project));
        RestoreHistoryProject(target, "Повторено");
    }

    private void RestoreHistoryProject(TagProject target, string status)
    {
        _restoringHistory = true;
        _suppressStateChanges = true;
        try
        {
            _project = target;
            ApplyProjectToUi();
        }
        finally { _suppressStateChanges = false; }
        _invalidInputActive = false;
        RefreshPreview();
        _restoringHistory = false;
        _isDirty = true;
        UpdateStatus(status);
    }

    // ==== Данные, логотип, шрифт ====
    private void BrowseData()
    {
        var dlg = new OpenFileDialog { Filter = "Excel/CSV (*.xlsx;*.csv)|*.xlsx;*.csv" };
        if (dlg.ShowDialog(_window) != true) return;
        DataFilePath = dlg.FileName;
        RefreshPreview();
    }

    private void BrowseLogo()
    {
        var dlg = new OpenFileDialog { Filter = "Логотип (*.svg;*.png)|*.svg;*.png" };
        if (dlg.ShowDialog(_window) != true) return;
        _updatingUi = true;
        try
        {
            LogoWidth = "12";
            LogoHeight = "12";
            LogoOffsetX = "0";
            LogoOffsetY = "0";
            _updatingLogoSize = true;
            try
            {
                LogoPath = dlg.FileName;
                SelectedLogoAnchor = "По центру";
                CaptureLogoAspectRatio();
                if (_logoAspectRatio is > 0 && double.TryParse(LogoWidth.Replace(',', '.'), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var w) && w > 0)
                {
                    LogoHeight = (w * _logoAspectRatio.Value).ToString("0.##", CultureInfo.InvariantCulture);
                }
            }
            finally { _updatingLogoSize = false; }
        }
        finally { _updatingUi = false; }
        OnPropertyChanged(nameof(LogoPath));
        SchedulePreview();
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
        if (!TryGetLogoAspect(out var aspect) || !TryParseDouble(widthText, out var width) || width <= 0) return;
        _updatingLogoSize = true;
        try { LogoHeight = (width * aspect).ToString("0.##", CultureInfo.InvariantCulture); }
        finally { _updatingLogoSize = false; }
    }

    private void UpdateLogoWidthFromHeight(string heightText)
    {
        if (!TryGetLogoAspect(out var aspect) || aspect <= 0 || !TryParseDouble(heightText, out var height) || height <= 0) return;
        _updatingLogoSize = true;
        try { LogoWidth = (height / aspect).ToString("0.##", CultureInfo.InvariantCulture); }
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
                if (viewBox is { Length: 4 } &&
                    double.TryParse(viewBox[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewWidth) &&
                    double.TryParse(viewBox[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var viewHeight) &&
                    viewWidth > 0 && viewHeight > 0)
                    aspect = viewHeight / viewWidth;
                else if (root is not null &&
                         double.TryParse(StripSvgUnit(root.Attribute("width")?.Value), NumberStyles.Float, CultureInfo.InvariantCulture, out var width) &&
                         double.TryParse(StripSvgUnit(root.Attribute("height")?.Value), NumberStyles.Float, CultureInfo.InvariantCulture, out var height) &&
                         width > 0 && height > 0)
                    aspect = height / width;
                _logoAspectRatio = aspect > 0 ? aspect : null;
                return aspect > 0;
            }
            var bitmap = new BitmapImage(new Uri(LogoPath));
            if (bitmap.PixelWidth <= 0) return false;
            aspect = (double)bitmap.PixelHeight / bitmap.PixelWidth;
            _logoAspectRatio = aspect;
            return aspect > 0;
        }
        catch { return false; }
    }

    private void CaptureLogoAspectRatio()
    {
        _logoAspectRatio = null;
        _ = TryGetLogoAspect(out _);
    }

    private static string StripSvgUnit(string? value)
        => string.IsNullOrWhiteSpace(value) ? string.Empty : new string(value.Trim().TakeWhile(c => char.IsDigit(c) || c is '.' or ',' or '-' or '+').ToArray()).Replace(',', '.');

    // ==== Предпросмотр и экспорт ====
    public void RefreshPreview()
    {
        if (!ValidateInputs(out var errors))
        {
            if (!_suppressStateChanges && !_restoringHistory && !_invalidInputActive)
            {
                PushUndo(CloneProject(_project));
                _isDirty = true;
                _invalidInputActive = true;
            }
            UpdateStatus("Ошибка ввода: " + string.Join("; ", errors));
            ClearLayout();
            return;
        }
        _invalidInputActive = false;
        if (StatusText.StartsWith("Ошибка ввода", StringComparison.OrdinalIgnoreCase))
            UpdateStatus("Готово.");

        var previous = CloneProject(_project);
        ApplyUiToProject();
        if (!_suppressStateChanges && !_restoringHistory && ProjectsDiffer(previous, _project))
        {
            PushUndo(previous);
            _isDirty = true;
        }

        if (!TryLoadTable(out var table))
        {
            ClearLayout();
            return;
        }

        _batch = BatchGenerator.Generate(_project, table);
        _layout = new SheetLayoutEngine().Layout(_project, _batch);
        UpdatePageState();
        RenderPreviewOnly();

        if (_layout.Warnings.Count > 0)
            UpdateStatus("Предупреждения: " + string.Join("; ", _layout.Warnings));
        CommandManager.InvalidateRequerySuggested();
    }

    private void ClearLayout()
    {
        _layout = new LayoutResult();
        _batch = new List<TagData>();
        UpdatePageState();
        _window.PreviewImage.Source = null;
        CommandManager.InvalidateRequerySuggested();
    }

    private void UpdatePageState()
    {
        var pages = _layout?.Pages.Count ?? 0;
        _updatingPreviewPage = true;
        try
        {
            PreviewPageCount = pages;
            PreviewPageIndex = pages <= 0 ? 0 : Math.Clamp(PreviewPageIndex, 0, pages - 1);
        }
        finally { _updatingPreviewPage = false; }
        OnPropertyChanged(nameof(PreviewPageText));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Загружает таблицу для текущего пути. При ошибке заполняет DataStatus и возвращает false.</summary>
    private bool TryLoadTable(out DataTable? table)
    {
        table = null;
        var dataPath = (DataFilePath ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(dataPath))
        {
            DataStatus = DefaultDataStatus;
            return true;
        }

        if (!File.Exists(dataPath))
        {
            DataStatus = $"Ошибки: файл данных не найден — {dataPath}";
            return false;
        }

        try
        {
            table = DataSourceFactory.Create(dataPath).Load();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Data load: " + ex.Message);
            DataStatus = $"Ошибки загрузки: {ex.Message}";
            return false;
        }

        var required = PlaceholderResolver.ExtractColumnRefs(NumberTemplate);
        var validation = DataValidator.Validate(table, required);
        if (!validation.IsValid)
        {
            DataStatus = "Ошибки: " + string.Join(" ", validation.Errors) +
                         (validation.Warnings.Count > 0 ? " " + string.Join(" ", validation.Warnings) : "");
            return false;
        }

        DataStatus = $"Загружено строк: {table.RowCount}." +
                     (validation.Warnings.Count > 0 ? " " + string.Join(" ", validation.Warnings) : "");
        return true;
    }

    private bool CanExport() => _layout is { Pages.Count: > 0 };

    private void Export()
    {
        // Пересчитываем актуальную раскладку перед экспортом, чтобы не выгрузить устаревшее состояние.
        RefreshPreview();
        if (!CanExport())
        {
            var reason = DataStatus.StartsWith("Ошибки", StringComparison.OrdinalIgnoreCase)
                ? DataStatus
                : StatusText;
            MessageBox.Show(_window, "Экспорт недоступен: исправьте ошибки ввода или источника данных.\n\n" + reason,
                "NumTag Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dlg = new SaveFileDialog
        {
            Filter = "SVG (*.svg)|*.svg|PDF (*.pdf)|*.pdf|Adobe Illustrator (*.ai)|*.ai|" +
                     "DXF (*.dxf)|*.dxf|EPS (*.eps)|*.eps|DWG (*.dwg)|*.dwg",
            FilterIndex = 1,
            DefaultExt = ".svg",
            FileName = "numtag.svg",
            AddExtension = true
        };
        if (dlg.ShowDialog(_window) != true) return;

        var path = dlg.FileName;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".svg" or ".pdf" or ".ai" or ".dxf" or ".eps" or ".dwg"))
        {
            MessageBox.Show(_window, "Формат не поддерживается. Выберите SVG, PDF, AI, DXF, EPS или DWG.",
                "NumTag Studio", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var options = new ExportOptions { Units = _project.Units, TextMeasurer = _textMeasurer };
        LogoNormalizationResult? logoNormalization = null;
        var hasLogo = !string.IsNullOrEmpty(_project.Template.Logo.SourcePath) ||
                      !string.IsNullOrEmpty(_project.Template.Logo.EmbeddedDataBase64);
        if (hasLogo)
        {
            logoNormalization = LogoNormalizer.Normalize(_project.Template.Logo);
            options.LogoPngOverrideBase64 = logoNormalization.PngBase64;
        }

        var pages = SheetGeometryBuilder.Build(_project, _layout!, options);
        var (sw, sh) = _project.Sheet.GetSizeMm();

        try
        {
            var finalPath = path;
            switch (ext)
            {
                case ".svg":
                    new SvgExporter().Export(pages, path, sw, sh);
                    break;
                case ".pdf":
                    new PdfExporter().Export(pages, path, sw, sh);
                    break;
                case ".ai":
                    new AiPdfExporter().Export(pages, path, sw, sh);
                    break;
                case ".dxf":
                    new DxfExporter().Export(pages, path, _project.Units, sw, sh);
                    break;
                case ".eps":
                    new NumTag.Core.Export.EpsExporter().Export(pages, path, sw, sh);
                    break;
                case ".dwg":
                    finalPath = ExportDwg(path, pages, sw, sh);
                    break;
            }

            AppLogger.Info($"Exported to {finalPath}");
            var message = $"Файл сохранён:\n{finalPath}";
            if (!string.Equals(finalPath, path, StringComparison.OrdinalIgnoreCase))
                message += "\n\nODA File Converter не найден — сохранён DXF, который открывается CAD-программами.";
            if (logoNormalization?.Warning is { } logoWarning)
            {
                AppLogger.Warn("Logo normalization: " + logoWarning);
                message += $"\n\nПредупреждение по логотипу: {logoWarning}";
            }
            UpdateStatus($"Экспортировано: {finalPath}");
            MessageBox.Show(_window, message, "Экспорт завершён", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Export failed", ex);
            MessageBox.Show(_window, $"Ошибка экспорта: {ex.Message}", "NumTag Studio",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Экспорт DWG: через ODA File Converter либо честный fallback в DXF рядом.</summary>
    private string ExportDwg(string dwgPath, List<ExportPage> pages, double sheetWidthMm, double sheetHeightMm)
    {
        var converter = DwgConverterFactory.Create();
        if (converter is DxfFallbackDwgConverter)
        {
            var dxfPath = Path.ChangeExtension(dwgPath, ".dxf");
            new DxfExporter().Export(pages, dxfPath, _project.Units, sheetWidthMm, sheetHeightMm);
            return dxfPath;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "NumTagStudio", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var baseName = Path.GetFileNameWithoutExtension(dwgPath);
            var tempDxf = Path.Combine(tempDir, baseName + ".dxf");
            new DxfExporter().Export(pages, tempDxf, _project.Units, sheetWidthMm, sheetHeightMm);
            var result = converter.ConvertAsync(tempDxf, dwgPath).GetAwaiter().GetResult();
            if (!result.Success || string.IsNullOrEmpty(result.OutputPath))
                throw new InvalidOperationException(result.Error ?? "DWG-конвертер не создал файл.");

            // Переносим сопровождающие PNG логотипов рядом с итоговым DWG.
            var srcFiles = Path.Combine(tempDir, baseName + "_files");
            var outDir = Path.GetDirectoryName(Path.GetFullPath(dwgPath))!;
            var outFiles = Path.Combine(outDir, baseName + "_files");
            if (Directory.Exists(srcFiles))
            {
                Directory.CreateDirectory(outFiles);
                foreach (var file in Directory.GetFiles(srcFiles))
                    File.Copy(file, Path.Combine(outFiles, Path.GetFileName(file)), true);
            }
            return result.OutputPath;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { /* ignore cleanup */ }
        }
    }

    // ==== Валидация ввода ====
    private bool ValidateInputs(out List<string> errors)
    {
        var errorList = new List<string>();
        errors = errorList;

        void Number(string label, string value, Func<double, bool> ok, string rule)
        {
            if (!TryParseDouble(value, out var number))
                errorList.Add($"«{label}»: введите число.");
            else if (!ok(number))
                errorList.Add($"«{label}»: {rule}.");
        }

        Number("Ширина бирки", TagWidth, v => v > 0, "должна быть больше 0");
        Number("Высота бирки", TagHeight, v => v > 0, "должна быть больше 0");
        Number("Размер угла", CornerSize, v => v >= 0, "должен быть неотрицательным");
        Number("Диаметр отверстия", HoleDiameter, v => v > 0, "должен быть больше 0");
        Number("Ширина отверстия", HoleWidth, v => v > 0, "должна быть больше 0");
        Number("Высота отверстия", HoleHeight, v => v > 0, "должна быть больше 0");
        Number("Отступ отверстия", HoleOffset, v => v >= 0, "должен быть неотрицательным");
        Number("Отверстие X", HoleCustomX, _ => true, "");
        Number("Отверстие Y", HoleCustomY, _ => true, "");
        Number("Размер шрифта", FontSizeMm, v => v > 0, "должен быть больше 0");
        Number("Межбуквенный интервал", LetterSpacing, _ => true, "");
        Number("Межстрочный интервал", LineSpacing, v => v > 0, "должен быть больше 0");
        Number("Смещение текста X", TextOffsetX, _ => true, "");
        Number("Смещение текста Y", TextOffsetY, _ => true, "");
        Number("Ширина логотипа", LogoWidth, v => v > 0, "должна быть больше 0");
        Number("Высота логотипа", LogoHeight, v => v > 0, "должна быть больше 0");
        Number("Смещение логотипа X", LogoOffsetX, _ => true, "");
        Number("Смещение логотипа Y", LogoOffsetY, _ => true, "");
        Number("Прозрачность логотипа", LogoOpacity, v => v is >= 0 and <= 1, "должна быть от 0 до 1");
        Number("Ширина листа", SheetWidth, v => v > 0, "должна быть больше 0");
        Number("Высота листа", SheetHeight, v => v > 0, "должна быть больше 0");
        Number("Поля листа", SheetMargin, v => v >= 0, "должны быть неотрицательными");
        Number("Расстояние X", SpacingX, v => v >= 0, "должно быть неотрицательным");
        Number("Расстояние Y", SpacingY, v => v >= 0, "должно быть неотрицательным");
        Number("Произвольный поворот", RotationCustom, _ => true, "");

        if (TryParseDouble(SheetWidth, out var sw) && TryParseDouble(SheetHeight, out var sh) &&
            TryParseDouble(SheetMargin, out var margin) &&
            (sw - 2 * margin <= 0 || sh - 2 * margin <= 0))
            errorList.Add("Поля листа не оставляют места для макета.");

        if (!TryParseInteger(StartNumber, out _)) errorList.Add("«Старт»: введите целое число.");
        if (!TryParseInteger(NumberStep, out _)) errorList.Add("«Шаг»: введите целое число.");
        if (!TryParseInteger(LeadingZeros, out var zeros) || zeros is < 0 or > 18)
            errorList.Add("«Нули»: введите целое число от 0 до 18.");
        if (!TryParseInteger(TagCount, out var count) || count is < 1 or > 100000)
            errorList.Add("«Количество номерков»: введите целое число от 1 до 100000.");
        if (!TryParseInteger(CopiesPerRow, out var perRow) || perRow is < 0 or > 10000)
            errorList.Add("«Кол-во в строке»: введите целое число от 0 до 10000.");

        var fontFamily = (SelectedFontFamily ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(fontFamily))
            errorList.Add("Выберите шрифт.");
        else if (IsPathLike(fontFamily) && !File.Exists(fontFamily))
            errorList.Add($"Файл шрифта не найден: {fontFamily}");

        if (!string.IsNullOrWhiteSpace(LogoPath) && !File.Exists(LogoPath) &&
            !(string.Equals(_embeddedLogoSource, LogoPath, StringComparison.OrdinalIgnoreCase) &&
              !string.IsNullOrEmpty(_project.Template.Logo.EmbeddedDataBase64)))
            errorList.Add($"Файл логотипа не найден: {LogoPath}");

        if (!TryParsePolygonPoints(CustomPolygonPoints, out _, out var polygonError))
            errorList.Add(polygonError);

        if (Layers.Count == 0)
            errorList.Add("В проекте нет слоёв.");
        foreach (var layer in Layers)
        {
            if (string.IsNullOrWhiteSpace(layer.Name))
                errorList.Add("Имя слоя не может быть пустым.");
            if (!HexColorRegex.IsMatch(layer.ColorHex ?? string.Empty))
                errorList.Add($"Слой «{layer.Name}»: цвет должен быть в формате #RRGGBB.");
        }

        return errors.Count == 0;
    }

    private static bool TryParseDouble(string? s, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var normalized = s.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
               double.IsFinite(value);
    }

    private static bool TryParseInteger(string? s, out long value)
    {
        value = 0;
        if (!TryParseDouble(s, out var d)) return false;
        if (Math.Abs(d - Math.Round(d)) > 1e-9) return false;
        if (d < long.MinValue || d > long.MaxValue) return false;
        value = (long)Math.Round(d);
        return true;
    }

    private static double Parse(string? s, double fallback)
        => TryParseDouble(s, out var v) ? v : fallback;

    private static bool IsPathLike(string value)
        => !string.IsNullOrWhiteSpace(value) &&
           (value.Contains('\\') || value.Contains('/') ||
            value.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
            value.EndsWith(".otf", StringComparison.OrdinalIgnoreCase));

    private static bool TryParsePolygonPoints(string? text, out List<double[]> points, out string error)
    {
        points = new List<double[]>();
        error = "Полигон: укажите минимум 3 точки в формате «x,y; x,y; ...» (координаты от 0 до 1).";
        if (string.IsNullOrWhiteSpace(text)) return false;

        foreach (var raw in text.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            var parts = trimmed.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            if (!double.TryParse(parts[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(parts[1].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                return false;
            if (!double.IsFinite(x) || !double.IsFinite(y) || x < 0 || x > 1 || y < 0 || y > 1)
                return false;
            points.Add(new[] { x, y });
        }
        if (points.Count is < 3 or > 200) return false;
        return true;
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
        if (TryParsePolygonPoints(CustomPolygonPoints, out var points, out _))
            t.CustomPoly.Points = points;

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
        t.Text.FontFamily = (SelectedFontFamily ?? string.Empty).Trim();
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
        var logoPath = (LogoPath ?? string.Empty).Trim();
        if (logoPath.Length == 0)
        {
            t.Logo.SourcePath = null;
            t.Logo.EmbeddedDataBase64 = null;
            _embeddedLogoSource = null;
        }
        else
        {
            t.Logo.Format = Path.GetExtension(logoPath).Equals(".svg", StringComparison.OrdinalIgnoreCase)
                ? LogoFormat.Svg
                : LogoFormat.Png;
            if (File.Exists(logoPath))
            {
                t.Logo.SourcePath = logoPath;
                if (!string.Equals(_embeddedLogoSource, logoPath, StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrEmpty(t.Logo.EmbeddedDataBase64))
                {
                    t.Logo.EmbeddedDataBase64 = Convert.ToBase64String(File.ReadAllBytes(logoPath));
                    _embeddedLogoSource = logoPath;
                }
            }
            else
            {
                t.Logo.SourcePath = null;
                if (!string.Equals(_embeddedLogoSource, logoPath, StringComparison.OrdinalIgnoreCase))
                {
                    t.Logo.EmbeddedDataBase64 = null;
                    _embeddedLogoSource = null;
                }
            }
        }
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
        t.Logo.OffsetXMm = Parse(LogoOffsetX, 0);
        t.Logo.OffsetYMm = Parse(LogoOffsetY, 0);
        t.Logo.Opacity = Math.Clamp(Parse(LogoOpacity, 1), 0, 1);

        // Поворот: приоритет — произвольный угол, иначе выбранный из списка
        var rotation = Parse(RotationCustom, 0);
        _project.Layout.Rotation = Math.Abs(rotation) > 0.01 ? rotation : SelectedRotationAngle;

        // Лист и раскладка
        _project.Sheet.Format = ParseSheetFormat(SelectedSheetFormat);
        _project.Sheet.Orientation = ParseOrientation(SelectedSheetOrientation);
        _project.Sheet.CustomWidthMm = Parse(SheetWidth, 210);
        _project.Sheet.CustomHeightMm = Parse(SheetHeight, 297);
        _project.Sheet.MarginMm = Parse(SheetMargin, 10);
        _project.Layout.Mode = SelectedLayoutMode == "Автоупаковка" ? LayoutMode.AutoNest : LayoutMode.Grid;
        _project.Layout.AutoRotate90 = AutoRotate90;
        _project.Layout.ResetNumberingPerSheet = ResetNumberingPerSheet;
        _project.Layout.SpacingX = Parse(SpacingX, 3);
        _project.Layout.SpacingY = Parse(SpacingY, 3);
        var perRow = (int)Parse(CopiesPerRow, 0);
        _project.Layout.UseCopiesPerRow = perRow > 0;
        _project.Layout.CopiesPerRow = perRow;

        _project.DataSourcePath = string.IsNullOrWhiteSpace(DataFilePath) ? null : DataFilePath.Trim();
    }

    private void ApplyProjectToUi()
    {
        _updatingUi = true;
        try
        {
            var t = _project.Template;
            TagWidth = t.WidthMm.ToString("0.##", CultureInfo.InvariantCulture);
            TagHeight = t.HeightMm.ToString("0.##", CultureInfo.InvariantCulture);
            CornerSize = t.CornerRadiusMm.ToString("0.##", CultureInfo.InvariantCulture);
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
            CustomPolygonPoints = string.Join("; ",
                t.CustomPoly.Points.Select(p =>
                    $"{p[0].ToString("0.###", CultureInfo.InvariantCulture)},{p[1].ToString("0.###", CultureInfo.InvariantCulture)}"));

            SelectedHoleKind = t.Hole.Kind switch
            {
                HoleKind.None => "Нет",
                HoleKind.Circle => "Круглое",
                HoleKind.Oval => "Овальное",
                _ => "Щелевое"
            };
            HoleDiameter = t.Hole.Diameter.ToString("0.##", CultureInfo.InvariantCulture);
            HoleWidth = t.Hole.Width.ToString("0.##", CultureInfo.InvariantCulture);
            HoleHeight = t.Hole.Height.ToString("0.##", CultureInfo.InvariantCulture);
            SelectedHolePosition = t.Hole.Position switch
            {
                HolePosition.LeftCenter => "Слева",
                HolePosition.RightCenter => "Справа",
                HolePosition.BottomCenter => "Снизу",
                HolePosition.Custom => "Произвольная",
                _ => "Сверху по центру"
            };
            HoleOffset = t.Hole.OffsetFromEdge.ToString("0.##", CultureInfo.InvariantCulture);
            HoleCustomX = t.Hole.CustomX.ToString("0.##", CultureInfo.InvariantCulture);
            HoleCustomY = t.Hole.CustomY.ToString("0.##", CultureInfo.InvariantCulture);

            SelectedFontFamily = t.Text.FontFamily;
            FontSizeMm = t.Text.SizeMm.ToString("0.##", CultureInfo.InvariantCulture);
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
            LetterSpacing = t.Text.LetterSpacing.ToString("0.##", CultureInfo.InvariantCulture);
            LineSpacing = t.Text.LineSpacing.ToString("0.##", CultureInfo.InvariantCulture);
            TextAutoFit = t.Text.AutoFit;
            TextOffsetX = t.Text.OffsetXMm.ToString("0.##", CultureInfo.InvariantCulture);
            TextOffsetY = t.Text.OffsetYMm.ToString("0.##", CultureInfo.InvariantCulture);

            NumberTemplate = t.Number.Template;
            NumberPrefix = t.Number.Prefix;
            NumberSuffix = t.Number.Suffix;
            StartNumber = t.Number.StartNumber.ToString(CultureInfo.InvariantCulture);
            NumberStep = t.Number.Step.ToString(CultureInfo.InvariantCulture);
            LeadingZeros = t.Number.LeadingZeros.ToString(CultureInfo.InvariantCulture);
            TagCount = _project.TagCount.ToString(CultureInfo.InvariantCulture);

            LogoPath = t.Logo.SourcePath ?? "";
            _embeddedLogoSource = t.Logo.SourcePath;
            LogoWidth = t.Logo.WidthMm.ToString("0.##", CultureInfo.InvariantCulture);
            LogoHeight = t.Logo.HeightMm.ToString("0.##", CultureInfo.InvariantCulture);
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
            LogoOffsetX = t.Logo.OffsetXMm.ToString("0.##", CultureInfo.InvariantCulture);
            LogoOffsetY = t.Logo.OffsetYMm.ToString("0.##", CultureInfo.InvariantCulture);
            LogoOpacity = t.Logo.Opacity.ToString("0.##", CultureInfo.InvariantCulture);
            _logoAspectRatio = null;
            CaptureLogoAspectRatio();

            var rotation = _project.Layout.Rotation;
            RotationCustom = rotation.ToString("0.##", CultureInfo.InvariantCulture);
            SelectedRotationAngle = RotationAngles.Contains(rotation) ? rotation : 0;

            SelectedSheetFormat = FormatToString(_project.Sheet.Format);
            SelectedSheetOrientation = _project.Sheet.Orientation == SheetOrientation.Landscape ? "Альбомная" : "Книжная";
            var (sw, shh) = _project.Sheet.GetSizeMm();
            SheetWidth = sw.ToString("0.##", CultureInfo.InvariantCulture);
            SheetHeight = shh.ToString("0.##", CultureInfo.InvariantCulture);
            SheetMargin = _project.Sheet.MarginMm.ToString("0.##", CultureInfo.InvariantCulture);
            SpacingX = _project.Layout.SpacingX.ToString("0.##", CultureInfo.InvariantCulture);
            SpacingY = _project.Layout.SpacingY.ToString("0.##", CultureInfo.InvariantCulture);
            CopiesPerRow = _project.Layout.CopiesPerRow.ToString(CultureInfo.InvariantCulture);
            SelectedLayoutMode = _project.Layout.Mode == LayoutMode.AutoNest ? "Автоупаковка" : "Сетка";
            AutoRotate90 = _project.Layout.AutoRotate90;
            ResetNumberingPerSheet = _project.Layout.ResetNumberingPerSheet;

            DataFilePath = _project.DataSourcePath ?? "";

            SelectedCutColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Cut)) ?? SpotColors[0];
            SelectedTextColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Text)) ?? SpotColors[1];
            SelectedLogoColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Logo)) ?? SpotColors[2];
            SelectedHoleColor = SpotColors.FirstOrDefault(c => c.Hex == GetLayerColor(LayerKind.Hole)) ?? SpotColors[0];

            Layers.Clear();
            foreach (var l in _project.Layers)
                Layers.Add(new LayerViewModel(l, OnLayerBeforeChange, OnLayerEdited));

            _updatingPreviewPage = true;
            try { PreviewPageIndex = 0; }
            finally { _updatingPreviewPage = false; }
        }
        finally
        {
            _updatingUi = false;
        }
    }

    private void OnLayerEdited()
    {
        if (_suppressStateChanges) return;
        _isDirty = true;
        SchedulePreview();
    }

    private void OnLayerBeforeChange()
    {
        if (_suppressStateChanges || _restoringHistory) return;
        // Применяем отложенные изменения полей, чтобы снимок отмены соответствовал
        // состоянию, которое пользователь видит перед правкой слоя.
        RefreshPreview();
        PushUndo(CloneProject(_project));
        _isDirty = true;
    }

    private void SetLayerColor(LayerKind kind, string hex)
    {
        var vm = Layers.FirstOrDefault(l => l.Kind == kind);
        if (vm is not null)
        {
            if (!string.Equals(vm.ColorHex, hex, StringComparison.OrdinalIgnoreCase))
                vm.ColorHex = hex;
            return;
        }
        var layer = _project.Layers.FirstOrDefault(l => l.Kind == kind);
        if (layer is not null)
        {
            layer.ColorHex = hex;
            OnLayerEdited();
        }
    }

    private static string FormatToString(SheetFormat format) => format switch
    {
        SheetFormat.A3 => "A3",
        SheetFormat.A5 => "A5",
        SheetFormat.Letter => "Letter",
        SheetFormat.Custom => "Custom",
        _ => "A4"
    };

    private static SheetFormat ParseSheetFormat(string value) => value switch
    {
        "A3" => SheetFormat.A3,
        "A5" => SheetFormat.A5,
        "Letter" => SheetFormat.Letter,
        "Custom" => SheetFormat.Custom,
        _ => SheetFormat.A4
    };

    private static SheetOrientation ParseOrientation(string value)
        => value == "Альбомная" ? SheetOrientation.Landscape : SheetOrientation.Portrait;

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

    private string GetLayerColor(LayerKind kind)
        => _project.Layers.FirstOrDefault(l => l.Kind == kind)?.ColorHex ?? "#000000";

    private void UpdateStatus(string text) => StatusText = text;

    // ==== Превью ====
    private void RenderPreviewOnly()
    {
        if (_layout is null || _layout.Pages.Count == 0 || _project is null)
        {
            _window.PreviewImage.Source = null;
            return;
        }
        try
        {
            using var bmp = RenderSheetPreview(_project, _layout, PreviewPageIndex);
            _window.PreviewImage.Source = ToBitmapImage(bmp);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Preview failed", ex);
            UpdateStatus("Ошибка предпросмотра: " + ex.Message);
        }
    }

    private SKBitmap RenderSheetPreview(TagProject project, LayoutResult layout, int pageIndex)
    {
        var (sw, sh) = project.Sheet.GetSizeMm();
        var scale = Math.Min(16.0, Math.Max(0.1, 1600.0 / Math.Max(1.0, sw)));
        if (sh * scale > 4000) scale = 4000.0 / Math.Max(1.0, sh);
        var width = Math.Max(1, (int)(sw * scale));
        var height = Math.Max(1, (int)(sh * scale));
        var bmp = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.White);
        canvas.Scale((float)scale);

        using var border = new SKPaint { Color = SKColors.LightGray, StrokeWidth = 0.5f, Style = SKPaintStyle.Stroke };
        canvas.DrawRect(0, 0, (float)sw, (float)sh, border);

        if (pageIndex >= 0 && pageIndex < layout.Pages.Count)
        {
            foreach (var tag in layout.Pages[pageIndex].Tags)
            {
                _renderer.DrawTagAt(canvas, project.Template, tag.Data, project,
                    tag.Position.X, tag.Position.Y, tag.Rotation);
            }
        }

        return bmp;
    }

    private static BitmapImage ToBitmapImage(SKBitmap skia)
    {
        var image = skia.Encode(SKEncodedImageFormat.Png, 100);
        var bmp = new BitmapImage();
        using var stream = new MemoryStream(image.ToArray());
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = stream;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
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
}

/// <summary>Плашечный цвет для выбора в UI.</summary>
public record SpotColorItem(string Name, string Hex);

/// <summary>ViewModel слоя: редактируемые имя, цвет, видимость и закрепление.</summary>
public class LayerViewModel : INotifyPropertyChanged
{
    private readonly TagLayer _layer;
    private readonly Action _beforeChange;
    private readonly Action _onChanged;

    public LayerViewModel(TagLayer layer, Action beforeChange, Action onChanged)
    {
        _layer = layer;
        _beforeChange = beforeChange;
        _onChanged = onChanged;
    }

    public LayerKind Kind => _layer.Kind;

    public string KindName => _layer.Kind switch
    {
        LayerKind.Cut => "Рез",
        LayerKind.Engrave => "Гравировка",
        LayerKind.Hole => "Отверстие",
        LayerKind.Logo => "Логотип",
        LayerKind.Text => "Текст",
        _ => _layer.Kind.ToString()
    };

    public string Name
    {
        get => _layer.Name;
        set
        {
            if (string.Equals(_layer.Name, value, StringComparison.Ordinal)) return;
            _beforeChange();
            _layer.Name = value ?? string.Empty;
            Raise();
            _onChanged();
        }
    }

    public string ColorHex
    {
        get => _layer.ColorHex;
        set
        {
            if (string.Equals(_layer.ColorHex, value, StringComparison.Ordinal)) return;
            _beforeChange();
            _layer.ColorHex = (value ?? string.Empty).Trim();
            Raise();
            _onChanged();
        }
    }

    public bool IsVisible
    {
        get => _layer.IsVisible;
        set
        {
            if (_layer.IsVisible == value) return;
            _beforeChange();
            _layer.IsVisible = value;
            Raise();
            _onChanged();
        }
    }

    public bool IsLocked
    {
        get => _layer.IsLocked;
        set
        {
            if (_layer.IsLocked == value) return;
            _beforeChange();
            _layer.IsLocked = value;
            Raise();
            _onChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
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
