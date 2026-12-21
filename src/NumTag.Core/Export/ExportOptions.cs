using NumTag.Core.Document;
using NumTag.Core.Geometry;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;
using NumTag.Core.Units;

namespace NumTag.Core.Export;

/// <summary>Опции экспорта.</summary>
public class ExportOptions
{
    /// <summary>Единицы целевого файла (для DXF).</summary>
    public UnitSystem Units { get; set; } = UnitSystem.Millimeters;

    /// <summary>Преобразовать текст в кривые (где поддерживается).</summary>
    public bool TextAsCurves { get; set; } = true;

    /// <summary>Включать контур реза.</summary>
    public bool IncludeCut { get; set; } = true;

    /// <summary>Включать отверстия.</summary>
    public bool IncludeHoles { get; set; } = true;

    /// <summary>Включать логотип.</summary>
    public bool IncludeLogo { get; set; } = true;

    /// <summary>Включать текст (номера).</summary>
    public bool IncludeText { get; set; } = true;

    /// <summary>Включать метки реза.</summary>
    public bool IncludeCutMarks { get; set; }

    /// <summary>Многостраничный PDF (по листам).</summary>
    public bool MultiPage { get; set; } = true;

    /// <summary>
    /// Готовый base64 PNG, заменяющий логотип при экспорте (нормализация SVG/WebP
    /// и слишком крупных растров в Corel-совместимый PNG). Заполняется уровнем App.
    /// </summary>
    public string? LogoPngOverrideBase64 { get; set; }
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

/// <summary>Изображение (логотип) в координатах листа.</summary>
public class ExportImage
{
    public required Rect Rect { get; init; }          // положение на листе, мм
    public required string SourcePath { get; init; }  // путь к PNG/SVG
    public string? EmbeddedDataBase64 { get; init; }
    public LogoFormat Format { get; init; }
    public required double Opacity { get; init; }
    public required string LayerName { get; init; }
    public required string LayerColorHex { get; init; }

    /// <summary>Нормализованный PNG (base64), заменяющий исходный логотип при экспорте.</summary>
    public string? NormalizedPngBase64 { get; init; }
}

/// <summary>
/// Текстовый элемент листа. Position — точка привязки базовой линии;
/// Align задаёт, как строка располагается относительно Position по горизонтали.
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
    public NumTag.Core.Document.TextAlignment Align { get; init; } = NumTag.Core.Document.TextAlignment.Center;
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

        foreach (var page in layout.Pages)
        {
            var exportPage = new ExportPage();
            foreach (var tag in page.Tags)
            {
                // Матрица: локальные координаты бирки -> лист
                var toSheet = Matrix2D.Translation(tag.Position.X, tag.Position.Y)
                              * Matrix2D.Rotation(tag.Rotation)
                              * Matrix2D.Translation(-template.WidthMm / 2, -template.HeightMm / 2);

                if (options.IncludeCut)
                {
                    var outline = TagGeometryBuilder.BuildOutline(template);
                    exportPage.Paths.Add(new ExportPath
                    {
                        Path = outline.Transform(toSheet),
                        LayerName = GetLayerName(project, template.CutLayerIndex),
                        LayerColorHex = GetLayerColor(project, template.CutLayerIndex)
                    });
                }

                if (options.IncludeHoles && template.Hole.Kind != HoleKind.None)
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

                if (options.IncludeLogo && (!string.IsNullOrEmpty(template.Logo.SourcePath) || !string.IsNullOrEmpty(template.Logo.EmbeddedDataBase64)))
                {
                    var img = BuildLogo(template, toSheet, options.LogoPngOverrideBase64);
                    if (img != null)
                        exportPage.Images.Add(img);
                }

                if (options.IncludeText)
                {
                    var texts = BuildText(project, tag, toSheet);
                    exportPage.Texts.AddRange(texts);
                }
            }

            pages.Add(exportPage);
        }

        return pages;
    }

    /// <summary>Логотип бирки в координатах листа. При наличии override — как Corel-совместимый PNG.</summary>
    private static ExportImage? BuildLogo(TagTemplate template, Matrix2D toSheet, string? pngOverrideBase64)
    {
        var (x, y, lw, lh) = GetLogoRect(template);
        var rect = new Rect(x, y, lw, lh);
        var sheetRect = toSheet.ApplyToRect(rect);
        return new ExportImage
        {
            Rect = sheetRect,
            SourcePath = template.Logo.SourcePath ?? string.Empty,
            EmbeddedDataBase64 = template.Logo.EmbeddedDataBase64,
            Format = template.Logo.Format,
            Opacity = template.Logo.Opacity,
            LayerName = "LOGO",
            LayerColorHex = "#1E5AFF",
            // Override подставляется при экспорте: любые исходники (SVG, крупный растр)
            // уже приведены к Corel-совместимому PNG печатного качества.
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
    private static IEnumerable<ExportText> BuildText(TagProject project, PlacedTag tag, Matrix2D toSheet)
    {
        var template = project.Template;
        var settings = template.Text;
        var content = PlaceholderResolver.Resolve(template.Number.Template, tag.Data, template.Number);
        if (string.IsNullOrWhiteSpace(content))
            yield break;

        var area = TagGeometryBuilder.GetTextArea(template);
        var lines = content.Split('\n');
        var lineH = settings.SizeMm * settings.LineSpacing;

        // Вертикальный якорь текста
        double startY = settings.VAlign switch
        {
            TextVerticalAlign.Top => area.Top,
            TextVerticalAlign.Bottom => area.Bottom - lineH * lines.Length,
            _ => area.Center.Y - lineH * lines.Length / 2
        };

        for (var i = 0; i < lines.Length; i++)
        {
            // Точка привязки базовой линии строки с учётом вертикального якоря
            var x = settings.Align switch
            {
                TextAlignment.Left => area.Left,
                TextAlignment.Right => area.Right,
                _ => area.Center.X
            };
            var p = new Pt(x, startY + lineH * i + settings.SizeMm * 0.8);
            var placed = toSheet.Apply(p);
            yield return new ExportText
            {
                Position = placed,
                Content = lines[i],
                SizeMm = settings.SizeMm,
                FontFamily = settings.FontFamily,
                Bold = settings.Bold,
                Italic = settings.Italic,
                RotationDeg = tag.Rotation,
                LayerName = GetLayerName(project, template.TextLayerIndex),
                ColorHex = GetLayerColor(project, template.TextLayerIndex),
                Align = settings.Align
            };
        }
    }

    private static string GetLayerName(TagProject project, int index)
        => index >= 0 && index < project.Layers.Count ? project.Layers[index].Name : "0";

    private static string GetLayerColor(TagProject project, int index)
        => index >= 0 && index < project.Layers.Count ? project.Layers[index].ColorHex : "#000000";
}
