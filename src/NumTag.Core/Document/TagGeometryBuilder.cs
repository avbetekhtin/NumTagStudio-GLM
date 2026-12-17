using NumTag.Core.Geometry;

namespace NumTag.Core.Document;

/// <summary>
/// Строит векторную геометрию бирки (контур, отверстие) из шаблона.
/// Возвращает пути в локальных координатах бирки: (0,0) — левый верхний угол,
/// ось Y вниз (экранная), как в Skia.
/// </summary>
public static class TagGeometryBuilder
{
    /// <summary>Внешний контур бирки (слой CUT).</summary>
    public static VectorPath BuildOutline(TagTemplate t)
    {
        var rect = new Rect(0, 0, t.WidthMm, t.HeightMm);
        return t.Shape switch
        {
            TagShapeKind.Rectangle => ShapeGeometry.RoundedRect(rect, 0, 0, 0, 0),
            TagShapeKind.RoundedRect => BuildCorneredRect(t, rect),
            TagShapeKind.Oval => ShapeGeometry.Ellipse(rect),
            TagShapeKind.Circle => ShapeGeometry.Ellipse(rect),
            TagShapeKind.ChamferedRect => ShapeGeometry.ChamferedRect(rect, t.ChamferMm),
            TagShapeKind.CustomPolygon => BuildCustomPolygon(t),
            _ => ShapeGeometry.RoundedRect(rect, 0, 0, 0, 0)
        };
    }

    /// <summary>Прямоугольник с углами выбранного стиля (скругление/фаска/выемка).</summary>
    private static VectorPath BuildCorneredRect(TagTemplate t, Rect rect)
    {
        if (t.IndividualCorners)
            return ShapeGeometry.StyledCornerRect(rect, t.CornerRadiusMm,
                t.CornerStyle, t.CornerStyleTR, t.CornerStyleBR, t.CornerStyleBL);
        return ShapeGeometry.StyledCornerRect(rect, t.CornerRadiusMm,
            t.CornerStyle, t.CornerStyle, t.CornerStyle, t.CornerStyle);
    }

    private static VectorPath BuildCustomPolygon(TagTemplate t)
    {
        var pts = t.CustomPoly.Points
            .Select(p => new Pt(Math.Clamp(p[0], 0, 1) * t.WidthMm, Math.Clamp(p[1], 0, 1) * t.HeightMm))
            .ToList();
        if (pts.Count < 3)
            return ShapeGeometry.RoundedRect(new Rect(0, 0, t.WidthMm, t.HeightMm), 0, 0, 0, 0);
        return ShapeGeometry.Polygon(pts);
    }

    /// <summary>Центр отверстия в локальных координатах бирки.</summary>
    public static Pt GetHoleCenter(TagTemplate t)
    {
        var w = t.WidthMm;
        var h = t.HeightMm;
        return t.Hole.Position switch
        {
            HolePosition.TopCenter => new Pt(w / 2, t.Hole.OffsetFromEdge),
            HolePosition.LeftCenter => new Pt(t.Hole.OffsetFromEdge, h / 2),
            HolePosition.RightCenter => new Pt(w - t.Hole.OffsetFromEdge, h / 2),
            HolePosition.BottomCenter => new Pt(w / 2, h - t.Hole.OffsetFromEdge),
            _ => new Pt(w / 2 + t.Hole.CustomX, h / 2 + t.Hole.CustomY)
        };
    }

    /// <summary>Контур отверстия (слой HOLE) или null.</summary>
    public static VectorPath? BuildHole(TagTemplate t)
    {
        if (t.Hole.Kind == HoleKind.None)
            return null;
        var c = GetHoleCenter(t);
        return t.Hole.Kind switch
        {
            HoleKind.Circle => ShapeGeometry.HoleEllipse(c, t.Hole.Diameter / 2, t.Hole.Diameter / 2),
            HoleKind.Oval => ShapeGeometry.HoleEllipse(c, t.Hole.Width / 2, t.Hole.Height / 2),
            HoleKind.Slot => ShapeGeometry.HoleSlot(c, t.Hole.Width, t.Hole.Height),
            _ => null
        };
    }

    /// <summary>
    /// Габаритный прямоугольник бирки с учётом поворота раскладки (мм).
    /// </summary>
    public static (double W, double H) GetRotatedSize(TagTemplate t, double rotationDeg)
    {
        var m = Matrix2D.Rotation(rotationDeg);
        var b = m.ApplyToRect(new Rect(0, 0, t.WidthMm, t.HeightMm));
        return (b.Width, b.Height);
    }

    /// <summary>Прямоугольник безопасной зоны текста (внутренний отступ + обход отверстия).</summary>
    public static Rect GetTextArea(TagTemplate t)
    {
        var m = t.Text.MarginMm;
        var area = new Rect(m, m, Math.Max(0, t.WidthMm - 2 * m), Math.Max(0, t.HeightMm - 2 * m));
        area = new Rect(area.X + t.Text.OffsetXMm, area.Y + t.Text.OffsetYMm, area.Width, area.Height);
        // Обход отверстия сверху: уменьшаем верх текстовой зоны
        if (t.Hole.Kind != HoleKind.None && t.Hole.Position is HolePosition.TopCenter or HolePosition.Custom)
        {
            var c = GetHoleCenter(t);
            var holeBottom = c.Y + (t.Hole.Kind == HoleKind.Circle ? t.Hole.Diameter / 2 : t.Hole.Height / 2) + t.Hole.SafeZone;
            var newY = Math.Max(area.Top, holeBottom);
            area = new Rect(area.X, newY, area.Width, Math.Max(0, area.Bottom - newY));
        }
        return area;
    }
}
