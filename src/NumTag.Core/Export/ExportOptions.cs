using NumTag.Core.Document;
using NumTag.Core.Geometry;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;
using NumTag.Core.Rendering;
using NumTag.Core.Units;

namespace NumTag.Core.Export;

/// <summary>Опции экспорта.</summary>
public class ExportOptions
{
    /// <summary>Единицы целевого файла (для DXF).</summary>
    public UnitSystem Units { get; set; } = UnitSystem.Millimeters;

    /// <summary>
    /// Оставлено для совместимости API. EPS всегда выводит текст кривыми;
    /// SVG/PDF/DXF сохраняют текст как текст.
    /// </summary>
    public bool TextAsCurves { get; set; } = true;

    /// <summary>Включать контур реза.</summary>
    public bool IncludeCut { get; set; } = true;

    /// <summary>Включать отверстия.</summary>
    public bool IncludeHoles { get; set; } = true;

    /// <summary>Включать логотип.</summary>
    public bool IncludeLogo { get; set; } = true;

    /// <summary>Включать текст (номера).</summary>
    public bool IncludeText { get; set; } = true;

    /// <summary>Включать метки реза (зарезервировано).</summary>
    public bool IncludeCutMarks { get; set; }

    /// <summary>Многостраничный PDF (по листам).</summary>
    public bool MultiPage { get; set; } = true;

    /// <summary>
    /// Готовый base64 PNG, заменяющий логотип при экспорте (нормализация SVG/WebP
    /// и слишком крупных растров в Corel-совместимый PNG). Заполняется уровнем App.
    /// </summary>
    public string? LogoPngOverrideBase64 { get; set; }

    /// <summary>
    /// Измеритель текста для автоподгонки. Приложение передаёт Skia-измеритель,
    /// совпадающий с предпросмотром; по умолчанию используется резервная оценка.
    /// </summary>
    public ITextMeasurer TextMeasurer { get; set; } = FallbackTextMeasurer.Instance;
}

/// <summary>Одна страница раскладки с готовой геометрией для экспорта.</summary>
public class ExportPage
{
    public List<ExportPath> Paths { get; } = new();

    /// <summary>Текстовые элементы (номера) для экспортёров, поддерживающих живой текст.</summary>
    public List<ExportText> Texts { get; } = new();

    /// <summary>Изображения (логотипы) в координатах листа.</summary>
    public List<ExportImage> Images { get; } = new();
}

/// <summary>Кривая с привязкой к слою.</summary>
public class ExportPath
{
    public required VectorPath Path { get; init; }
    public required string LayerName { get; init; }
    public required string LayerColorHex { get; init; }
}

/// <summary>
/// Изображение (логотип) на листе. Rect задаёт НЕПОВЁРНУТЫЙ прямоугольник
/// с центром в точке размещения на листе; RotationDeg — угол поворота вокруг центра.
/// Такая модель позволяет экспортёрам поворачивать логотип вместе с биркой без
/// искажения пропорций.
/// </summary>
public class ExportImage
{
    public required Rect Rect { get; init; }
    public required string SourcePath { get; init; }
    public string? EmbeddedDataBase64 { get; init; }
    public LogoFormat Format { get; init; }
    public required double Opacity { get; init; }
    public required string LayerName { get; init; }
    public required string LayerColorHex { get; init; }
    public double RotationDeg { get; init; }

    /// <summary>Нормализованный PNG (base64), заменяющий исходный логотип при экспорте.</summary>
    public string? NormalizedPngBase64 { get; init; }
}

/// <summary>
/// Текстовый элемент листа. Position — точка привязки базовой линии;
/// Align задаёт, как строка располагается относительно Position по горизонтали.
/// RotationDeg — поворот строки вокруг Position.
/// </summary>
public class ExportText
{
    public required Pt Position { get; init; }
    public required string Content { get; init; }
    public required double SizeMm { get; init; }
    public required string FontFamily { get; init; }
    public required bool Bold { get; init; }
    public required bool Italic { get; init; }
    public required double RotationDeg { get; init; }
    public required string LayerName { get; init; }
    public required string ColorHex { get; init; }
    public TextAlignment Align { get; init; } = TextAlignment.Center;
    public double LetterSpacingMm { get; init; }
    public bool Underline { get; init; }
    public bool StrikeThrough { get; init; }
}

/// <summary>
/// Собирает готовую геометрию листа (кривые в координатах листа, мм) для экспорта.
/// Координаты листа: (0,0) — левый верхний угол, Y вниз, всё в мм.
/// </summary>
public class SheetGeometryBuilder
{
    public static List<ExportPage> Build(TagProject project, LayoutResult layout, ExportOptions options)
    {
        var pages = new List<ExportPage>();
        var template = project.Template;
        var measurer = options.TextMeasurer ?? FallbackTextMeasurer.Instance;

        foreach (var page in layout.Pages)
        {
            var exportPage = new ExportPage();
            foreach (var tag in page.Tags)
            {
                // Матрица: локальные координаты бирки -> лист
                var toSheet = Matrix2D.Translation(tag.Position.X, tag.Position.Y)
                              * Matrix2D.Rotation(tag.Rotation)
                              * Matrix2D.Translation(-template.WidthMm / 2, -template.HeightMm / 2);

                if (options.IncludeCut && IsLayerVisible(project, template.CutLayerIndex))
                {
                    var outline = TagGeometryBuilder.BuildOutline(template);
                    exportPage.Paths.Add(new ExportPath
                    {
                        Path = outline.Transform(toSheet),
                        LayerName = GetLayerName(project, template.CutLayerIndex),
                        LayerColorHex = GetLayerColor(project, template.CutLayerIndex)
                    });
                }

                if (options.IncludeHoles && template.Hole.Kind != HoleKind.None &&
                    IsLayerVisible(project, template.HoleLayerIndex))
                {
                    var hole = TagGeometryBuilder.BuildHole(template);
                    if (hole != null)
                    {
                        exportPage.Paths.Add(new ExportPath
                        {
                            Path = hole.Transform(toSheet),
                            LayerName = GetLayerName(project, template.HoleLayerIndex),
                            LayerColorHex = GetLayerColor(project, template.HoleLayerIndex)
                        });
                    }
                }

                var hasLogo = !string.IsNullOrEmpty(template.Logo.SourcePath) ||
                              !string.IsNullOrEmpty(template.Logo.EmbeddedDataBase64);
                if (options.IncludeLogo && hasLogo && IsLayerVisible(project, template.Logo.LayerIndex))
                {
                    var img = BuildLogo(project, template, toSheet, tag.Rotation, options.LogoPngOverrideBase64);
                    if (img != null)
                        exportPage.Images.Add(img);
                }

                if (options.IncludeText && IsLayerVisible(project, template.TextLayerIndex))
                {
                    var texts = BuildText(project, tag, toSheet, measurer);
                    exportPage.Texts.AddRange(texts);
                }
            }

            pages.Add(exportPage);
        }

        return pages;
    }

    private static ExportImage? BuildLogo(TagProject project, TagTemplate template, Matrix2D toSheet,
        double rotationDeg, string? pngOverrideBase64)
    {
        var (x, y, lw, lh) = GetLogoRect(template);
        var center = toSheet.Apply(new Pt(x + lw / 2, y + lh / 2));
        var rect = new Rect(center.X - lw / 2, center.Y - lh / 2, lw, lh);
        return new ExportImage
        {
            Rect = rect,
            RotationDeg = rotationDeg,
            SourcePath = template.Logo.SourcePath ?? string.Empty,
            EmbeddedDataBase64 = template.Logo.EmbeddedDataBase64,
            Format = template.Logo.Format,
            Opacity = template.Logo.Opacity,
            LayerName = GetLayerName(project, template.Logo.LayerIndex),
            LayerColorHex = GetLayerColor(project, template.Logo.LayerIndex),
            NormalizedPngBase64 = string.IsNullOrEmpty(pngOverrideBase64) ? null : pngOverrideBase64
        };
    }

    private static (double x, double y, double width, double height) GetLogoRect(TagTemplate t)
    {
        var width = t.Logo.WidthMm;
        var height = t.Logo.HeightMm;
        var ox = t.Logo.OffsetXMm;
        var oy = t.Logo.OffsetYMm;
        var x = t.Logo.Anchor switch
        {
            LogoAnchor.TopLeft or LogoAnchor.MiddleLeft or LogoAnchor.BottomLeft => ox,
            LogoAnchor.TopCenter or LogoAnchor.Center or LogoAnchor.BottomCenter => (t.WidthMm - width) / 2 + ox,
            _ => t.WidthMm - width + ox
        };
        var y = t.Logo.Anchor switch
        {
            LogoAnchor.TopLeft or LogoAnchor.TopCenter or LogoAnchor.TopRight => oy,
            LogoAnchor.MiddleLeft or LogoAnchor.Center or LogoAnchor.MiddleRight => (t.HeightMm - height) / 2 + oy,
            _ => t.HeightMm - height + oy
        };
        return (x, y, width, height);
    }

    /// <summary>Строит текстовые элементы бирки в координатах листа.</summary>
    private static IEnumerable<ExportText> BuildText(TagProject project, PlacedTag tag, Matrix2D toSheet,
        ITextMeasurer measurer)
    {
        var template = project.Template;
        var settings = template.Text;
        var content = PlaceholderResolver.Resolve(template.Number.Template, tag.Data, template.Number);
        if (string.IsNullOrWhiteSpace(content))
            yield break;

        var area = TagGeometryBuilder.GetTextArea(template);
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var baseSize = Math.Max(0.01, settings.SizeMm);

        // Автоподгонка по ширине — тот же алгоритм, что и в SkiaTagRenderer.
        var measured = lines.Select(line => measurer.Measure(line, settings, baseSize)).ToArray();
        var maxWidth = measured.Length == 0 ? 0 : measured.Max(m => m.WidthMm);
        var fittedSize = baseSize;
        if (settings.AutoFit && maxWidth > area.Width && maxWidth > 0)
            fittedSize *= area.Width / maxWidth;

        var lineH = fittedSize * Math.Max(0.01, settings.LineSpacing);
        var ascent = measurer.Measure("0", settings, fittedSize).AscentMm;
        var totalHeight = lineH * lines.Length;

        double startY = settings.VAlign switch
        {
            TextVerticalAlign.Top => area.Top,
            TextVerticalAlign.Bottom => area.Bottom - totalHeight,
            _ => area.Center.Y - totalHeight / 2
        };

        for (var i = 0; i < lines.Length; i++)
        {
            var x = settings.Align switch
            {
                TextAlignment.Left => area.Left,
                TextAlignment.Right => area.Right,
                _ => area.Center.X
            };
            var p = new Pt(x, startY + lineH * i + ascent);
            var placed = toSheet.Apply(p);
            yield return new ExportText
            {
                Position = placed,
                Content = lines[i],
                SizeMm = fittedSize,
                FontFamily = settings.FontFamily,
                Bold = settings.Bold,
                Italic = settings.Italic,
                RotationDeg = tag.Rotation,
                LayerName = GetLayerName(project, template.TextLayerIndex),
                ColorHex = GetLayerColor(project, template.TextLayerIndex),
                Align = settings.Align,
                LetterSpacingMm = settings.LetterSpacing,
                Underline = settings.Underline,
                StrikeThrough = settings.StrikeThrough
            };
        }
    }

    private static bool IsLayerVisible(TagProject project, int index)
        => project.Layers is null || index < 0 || index >= project.Layers.Count || project.Layers[index] is null ||
           project.Layers[index].IsVisible;

    private static string GetLayerName(TagProject project, int index)
        => project.Layers is not null && index >= 0 && index < project.Layers.Count
            ? project.Layers[index].Name
            : "0";

    private static string GetLayerColor(TagProject project, int index)
        => project.Layers is not null && index >= 0 && index < project.Layers.Count
            ? project.Layers[index].ColorHex
            : "#000000";
}
