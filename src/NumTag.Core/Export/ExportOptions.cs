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
}

/// <summary>Одна страница раскладки с готовой геометрией для экспорта.</summary>
public class ExportPage
{
    public List<ExportPath> Paths { get; } = new();

    /// <summary>Текстовые элементы (номера) для экспортёров, поддерживающих живой текст.</summary>
    public List<ExportText> Texts { get; } = new();
}

/// <summary>Кривая с привязкой к слою.</summary>
public class ExportPath
{
    public required VectorPath Path { get; init; }
    public required string LayerName { get; init; }
    public required string LayerColorHex { get; init; }
}

/// <summary>Текстовый элемент листа.</summary>
public class ExportText
{
    public required Pt Position { get; init; }        // левый-верх базовой линии в координатах листа
    public required string Content { get; init; }
    public required double SizeMm { get; init; }
    public required string FontFamily { get; init; }
    public required bool Bold { get; init; }
    public required bool Italic { get; init; }
    public required double RotationDeg { get; init; }
    public required string LayerName { get; init; }
    public required string ColorHex { get; init; }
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
                // 1) центр бирки в (0,0); 2) поворот; 3) позиция на листе.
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

        for (var i = 0; i < lines.Length; i++)
        {
            double y;
            double startY = settings.VAlign switch
            {
                TextVerticalAlign.Top => area.Top,
                TextVerticalAlign.Bottom => area.Bottom - lineH * lines.Length,
                _ => area.Center.Y - lineH * lines.Length / 2
            };
            y = startY + lineH * i;

            // Горизонтальное выравнивание выполняется центрированием на превью;
            // для экспорта отдаём левый край зоны и признак через Content,
            // точное центрирование сделает измерение в экспортёре.
            var p = new Pt(area.Left, y + settings.SizeMm * 0.8);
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
                ColorHex = GetLayerColor(project, template.TextLayerIndex)
            };
        }
    }

    private static string GetLayerName(TagProject project, int index)
        => index >= 0 && index < project.Layers.Count ? project.Layers[index].Name : "0";

    private static string GetLayerColor(TagProject project, int index)
        => index >= 0 && index < project.Layers.Count ? project.Layers[index].ColorHex : "#000000";
}
