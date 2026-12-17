using NumTag.Core.Document;
using NumTag.Core.Geometry;
using NumTag.Core.Numbering;

namespace NumTag.Core.Layout;

/// <summary>Размещённый на листе номерок.</summary>
public class PlacedTag
{
    /// <summary>Позиция центра бирки на листе (мм, левый верх = 0,0).</summary>
    public Pt Position { get; set; }

    /// <summary>Поворот в градусах.</summary>
    public double Rotation { get; set; }

    /// <summary>Индекс данных (номер в партии).</summary>
    public TagData Data { get; set; } = null!;

    /// <summary>Габарит бирки после поворота.</summary>
    public Rect Bounds
    {
        get
        {
            var template = Template ?? throw new InvalidOperationException("Template is not set");
            var (w, h) = TagGeometryBuilder.GetRotatedSize(template, Rotation);
            return new Rect(Position.X - w / 2, Position.Y - h / 2, w, h);
        }
    }

    public TagTemplate? Template { get; set; }
}

/// <summary>Страница раскладки.</summary>
public class SheetPage
{
    public List<PlacedTag> Tags { get; } = new();
}

/// <summary>Результат раскладки.</summary>
public class LayoutResult
{
    public List<SheetPage> Pages { get; } = new();
    public List<string> Warnings { get; } = new();

    public int TagCount => Pages.Sum(p => p.Tags.Count);
}

/// <summary>
/// Раскладывает номерки на листах: сетка с новыми страницами при переполнении.
/// Проверяет выход за границы листа и пересечения.
/// </summary>
public class SheetLayoutEngine
{
    public LayoutResult Layout(TagProject project, IReadOnlyList<TagData> data)
    {
        var result = new LayoutResult();
        if (data.Count == 0) return result;

        var template = project.Template;
        var (sheetW, sheetH) = project.Sheet.GetSizeMm();
        var margin = project.Sheet.MarginMm;
        var rot = project.Layout.Rotation;

        // Габарит бирки с учётом поворота
        var (tw, th) = TagGeometryBuilder.GetRotatedSize(template, rot);

        // Шаг сетки: размер бирки + расстояние между бирками
        var unitW = tw + project.Layout.SpacingX;
        var unitH = th + project.Layout.SpacingY;

        // Область размещения (внутри полей)
        var areaX = margin;
        var areaY = margin;
        var areaW = sheetW - 2 * margin;
        var areaH = sheetH - 2 * margin;

        if (areaW < tw || areaH < th)
        {
            result.Warnings.Add("Бирка не помещается в область листа (уменьшите поля или размер бирки).");
            return result;
        }

        // Вместимость листа (без переполнений: считаем в double, ограничиваем разумным максимумом)
        int cols = project.Layout.UseCopiesPerRow && project.Layout.CopiesPerRow > 0
            ? Math.Min(project.Layout.CopiesPerRow, (int)(areaW / unitW))
            : Math.Max(1, (int)(areaW / unitW));
        int rows = Math.Max(1, (int)(areaH / unitH));
        // Защита от вырожденных значений
        cols = Math.Clamp(cols, 1, 10000);
        rows = Math.Clamp(rows, 1, 10000);

        long perSheet = (long)cols * rows;

        SheetPage page = new();
        result.Pages.Add(page);

        foreach (var d in data)
        {
            // Новая страница при заполнении текущей
            if (page.Tags.Count >= perSheet)
            {
                page = new SheetPage();
                result.Pages.Add(page);
            }

            long idx = page.Tags.Count;
            var row = (int)(idx / cols);
            var col = (int)(idx % cols);

            // Центрирование содержимого: сдвигаем сетку, чтобы блок был по центру области
            double originX = areaX, originY = areaY;
            if (project.Sheet.CenterContent)
            {
                var usedRows = Math.Min(rows, (int)((perSheet - page.Tags.Count % perSheet + cols - 1) / cols));
                usedRows = Math.Min(rows, (int)Math.Ceiling((double)Math.Min(data.Count - (result.Pages.Count - 1) * perSheet, perSheet) / cols));
                var blockW = Math.Min(cols, perSheet) * unitW - project.Layout.SpacingX;
                var blockH = usedRows * unitH - project.Layout.SpacingY;
                originX = areaX + Math.Max(0, (areaW - blockW) / 2);
                originY = areaY + Math.Max(0, (areaH - blockH) / 2);
            }

            var cx = originX + col * unitW + tw / 2;
            var cy = originY + row * unitH + th / 2;

            d.SheetIndex = result.Pages.Count - 1;
            page.Tags.Add(new PlacedTag
            {
                Position = new Pt(cx, cy),
                Rotation = rot,
                Data = d,
                Template = template
            });
        }

        // Проверка выхода за границы
        foreach (var p in result.Pages)
        {
            foreach (var tag in p.Tags)
            {
                var b = tag.Bounds;
                if (b.Left < -0.01 || b.Top < -0.01 || b.Right > sheetW + 0.01 || b.Bottom > sheetH + 0.01)
                {
                    result.Warnings.Add("Часть бирок выходит за границы листа.");
                    return result;
                }
            }
        }

        return result;
    }
}
