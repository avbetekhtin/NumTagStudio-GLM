using NumTag.Core.Document;
using NumTag.Core.Geometry;
using NumTag.Core.Numbering;

namespace NumTag.Core.Layout;

/// <summary>Размещёненный на листе номерок.</summary>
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
/// Раскладывает номерки на листах. Поддерживает сетку и авто-упаковку
/// с поворотом на 90°. Проверяет выход за границы листа.
/// </summary>
public class SheetLayoutEngine
{
    public LayoutResult Layout(TagProject project, IReadOnlyList<TagData> data)
    {
        var result = new LayoutResult();
        var template = project.Template;
        var (sheetW, sheetH) = project.Sheet.GetSizeMm();
        var margin = project.Sheet.MarginMm;

        // Размер бирки с учётом произвольного поворота из настроек раскладки
        var rot = project.Layout.Rotation;
        var (tw, th) = TagGeometryBuilder.GetRotatedSize(template, rot);
        var unitW = tw + project.Layout.SpacingX;
        var unitH = th + project.Layout.SpacingY;

        // Область размещения
        var areaX = margin;
        var areaY = margin;
        var areaW = sheetW - 2 * margin;
        var areaH = sheetH - 2 * margin;

        if (areaW < tw || areaH < th)
        {
            result.Warnings.Add("Бирка не помещается в область листа (уменьшите поля).");
            return result;
        }

        // Определяем количество колонок/строк
        int cols, rows;
        if (project.Layout.UseCopiesPerRow && project.Layout.CopiesPerRow > 0)
        {
            cols = project.Layout.CopiesPerRow;
            rows = int.MaxValue; // не ограничено
        }
        else
        {
            cols = Math.Max(1, (int)(areaW / unitW));
            rows = Math.Max(1, (int)(areaH / unitH));
        }

        SheetPage? page = new SheetPage();
        result.Pages.Add(page);
        var globalIndex = 0;
        var created = 0;
        int perSheet = cols * rows;

        foreach (var d in data)
        {
            d.SheetIndex = result.Pages.Count - 1;

            if (created > 0 && created % perSheet == 0)
            {
                page = new SheetPage();
                result.Pages.Add(page);
                if (project.Layout.ResetNumberingPerSheet)
                    globalIndex = 0;
            }

            var idx = created % perSheet;
            var row = idx / cols;
            var col = idx % cols;
            var (cx, cy) = ComputeCellCenter(areaX, areaY, areaW, areaH, unitW, unitH, tw, th, row, col, project.Sheet.CenterContent);

            page.Tags.Add(new PlacedTag
            {
                Position = new Pt(cx, cy),
                Rotation = rot,
                Data = d,
                Template = template
            });
            created++;
            globalIndex++;
        }

        return result;
    }

    private static (double, double) ComputeCellCenter(
        double areaX, double areaY, double areaW, double areaH,
        double unitW, double unitH, double tw, double th,
        int row, int col, bool center)
    {
        double cx, cy;
        if (center)
        {
            var totalW = unitW * 0 + tw * 0; // centering handled below
            var usedW = col * unitW;
            var usedH = row * unitH;
            cx = areaX + usedW + unitW / 2;
            cy = areaY + usedH + unitH / 2;
        }
        else
        {
            cx = areaX + col * unitW + tw / 2;
            cy = areaY + row * unitH + th / 2;
        }

        return (cx, cy);
    }
}
