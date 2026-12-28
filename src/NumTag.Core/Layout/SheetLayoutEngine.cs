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
/// Поддерживает выбор оптимальной ориентации (AutoRotate90/AutoNest),
/// центрирование фактически занятого блока и сброс нумерации на каждом листе.
/// </summary>
public class SheetLayoutEngine
{
    private readonly record struct Capacity(bool Fits, int Cols, int Rows, double UnitW, double UnitH, double TagW, double TagH)
    {
        public long PerSheet => Fits ? (long)Cols * Rows : 0;
    }

    public LayoutResult Layout(TagProject project, IReadOnlyList<TagData> data)
    {
        var result = new LayoutResult();
        if (data.Count == 0) return result;

        var template = project.Template;
        if (template.WidthMm <= 0 || template.HeightMm <= 0)
        {
            result.Warnings.Add("Некорректный размер бирки (ширина и высота должны быть больше нуля).");
            return result;
        }

        var (sheetW, sheetH) = project.Sheet.GetSizeMm();
        if (sheetW <= 0 || sheetH <= 0)
        {
            result.Warnings.Add("Некорректный размер листа.");
            return result;
        }

        var margin = project.Sheet.MarginMm;
        var areaX = margin;
        var areaY = margin;
        var areaW = sheetW - 2 * margin;
        var areaH = sheetH - 2 * margin;
        if (areaW <= 0 || areaH <= 0)
        {
            result.Warnings.Add("Бирка не помещается в область листа (уменьшите поля или размер бирки).");
            return result;
        }

        var spacingX = project.Layout.SpacingX;
        var spacingY = project.Layout.SpacingY;
        if (spacingX < 0 || spacingY < 0)
        {
            result.Warnings.Add("Расстояния между бирками не могут быть отрицательными.");
            return result;
        }

        var rotation = project.Layout.Rotation;
        var autoRotate = project.Layout.AutoRotate90 || project.Layout.Mode == LayoutMode.AutoNest;
        var chosen = ComputeCapacity(template, project, areaW, areaH, spacingX, spacingY, rotation);
        if (autoRotate)
        {
            var rotated = ComputeCapacity(template, project, areaW, areaH, spacingX, spacingY, rotation + 90);
            if (rotated.Fits && (!chosen.Fits || rotated.PerSheet > chosen.PerSheet))
            {
                chosen = rotated;
                rotation += 90;
            }
        }
        if (!chosen.Fits)
        {
            result.Warnings.Add("Бирка не помещается в область листа (уменьшите поля или размер бирки).");
            return result;
        }

        var cols = Math.Clamp(chosen.Cols, 1, 10000);
        var rows = Math.Clamp(chosen.Rows, 1, 10000);
        var perSheet = (long)cols * rows;
        var unitW = chosen.UnitW;
        var unitH = chosen.UnitH;
        var tw = chosen.TagW;
        var th = chosen.TagH;

        SheetPage page = new();
        result.Pages.Add(page);

        foreach (var d in data)
        {
            if (page.Tags.Count >= perSheet)
            {
                page = new SheetPage();
                result.Pages.Add(page);
            }

            // Общее количество бирок на текущем листе (нужно для центрирования неполного блока).
            var pageIndex = result.Pages.Count - 1;
            var pageStartIndex = pageIndex * perSheet;
            var pageItemCount = (int)Math.Min(perSheet, data.Count - pageStartIndex);
            if (pageItemCount <= 0) pageItemCount = 1;

            long idx = page.Tags.Count;
            var row = (int)(idx / cols);
            var col = (int)(idx % cols);

            double originX = areaX, originY = areaY;
            if (project.Sheet.CenterContent)
            {
                var usedCols = Math.Min(cols, pageItemCount);
                var usedRows = (int)Math.Ceiling(pageItemCount / (double)cols);
                var blockW = usedCols * unitW - spacingX;
                var blockH = usedRows * unitH - spacingY;
                originX = areaX + Math.Max(0, (areaW - blockW) / 2);
                originY = areaY + Math.Max(0, (areaH - blockH) / 2);
            }

            var cx = originX + col * unitW + tw / 2;
            var cy = originY + row * unitH + th / 2;

            d.SheetIndex = pageIndex;
            page.Tags.Add(new PlacedTag
            {
                Position = new Pt(cx, cy),
                Rotation = rotation,
                Data = d,
                Template = template
            });
        }

        // Сброс нумерации на каждом листе: пересчитываем Number по порядку на странице.
        if (project.Layout.ResetNumberingPerSheet)
        {
            var fmt = project.Template.Number;
            foreach (var p in result.Pages)
            {
                for (var i = 0; i < p.Tags.Count; i++)
                    p.Tags[i].Data.Number = fmt.StartNumber + (long)i * fmt.Step;
            }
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

    private static Capacity ComputeCapacity(TagTemplate template, TagProject project,
        double areaW, double areaH, double spacingX, double spacingY, double rotation)
    {
        var (tw, th) = TagGeometryBuilder.GetRotatedSize(template, rotation);
        if (tw <= 0 || th <= 0) return new Capacity(false, 0, 0, 0, 0, tw, th);
        var unitW = tw + spacingX;
        var unitH = th + spacingY;
        if (unitW <= 0 || unitH <= 0) return new Capacity(false, 0, 0, unitW, unitH, tw, th);
        if (areaW < tw || areaH < th) return new Capacity(false, 0, 0, unitW, unitH, tw, th);

        int cols = project.Layout.UseCopiesPerRow && project.Layout.CopiesPerRow > 0
            ? Math.Min(project.Layout.CopiesPerRow, (int)(areaW / unitW))
            : (int)(areaW / unitW);
        int rows = (int)(areaH / unitH);
        cols = Math.Clamp(cols, 1, 10000);
        rows = Math.Clamp(rows, 1, 10000);
        return new Capacity(true, cols, rows, unitW, unitH, tw, th);
    }
}
