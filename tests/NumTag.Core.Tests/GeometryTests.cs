using NumTag.Core.Document;
using NumTag.Core.Geometry;

namespace NumTag.Core.Tests;

public class GeometryTests
{
    [Fact]
    public void RoundedRect_HasCorrectBounds()
    {
        var rect = new Rect(0, 0, 50, 25);
        var path = ShapeGeometry.RoundedRect(rect, 3, 3, 3, 3);
        var bounds = path.GetBounds();
        Assert.Equal(0, bounds.Left, 2);
        Assert.Equal(0, bounds.Top, 2);
        Assert.Equal(50, bounds.Width, 2);
        Assert.Equal(25, bounds.Height, 2);
    }

    [Fact]
    public void Ellipse_HasCorrectBounds()
    {
        var path = ShapeGeometry.Ellipse(new Rect(0, 0, 40, 40));
        var bounds = path.GetBounds();
        Assert.Equal(40, bounds.Width, 1);
        Assert.Equal(40, bounds.Height, 1);
    }

    [Fact]
    public void Ellipse_BezierApproximation_IsCloseToCircle()
    {
        // Круг радиуса 20: площадь ~1256.6
        var path = ShapeGeometry.Ellipse(new Rect(0, 0, 40, 40));
        var pts = path.Flatten();
        // Проверяем, что точки лежат примерно на окружности (r = 20, центр 20;20)
        foreach (var p in pts)
        {
            var dist = Math.Sqrt(Math.Pow(p.X - 20, 2) + Math.Pow(p.Y - 20, 2));
            Assert.InRange(dist, 19.5, 20.5);
        }
    }

    [Fact]
    public void HoleSlot_IsRoundedRect()
    {
        var path = ShapeGeometry.HoleSlot(new Pt(10, 5), 8, 3);
        var b = path.GetBounds();
        Assert.Equal(6, b.Left, 2);
        Assert.Equal(3.5, b.Top, 2);
        Assert.Equal(8, b.Width, 2);
        Assert.Equal(3, b.Height, 2);
    }

    [Fact]
    public void Matrix_Rotation90_SwapsDimensions()
    {
        var m = Matrix2D.Rotation(90);
        var r = m.ApplyToRect(new Rect(0, 0, 50, 25));
        Assert.Equal(25, r.Width, 3);
        Assert.Equal(50, r.Height, 3);
    }

    [Fact]
    public void TagGeometryBuilder_OutlineMatchesShapeKind()
    {
        var t = new TagTemplate { Shape = TagShapeKind.Rectangle, WidthMm = 30, HeightMm = 10 };
        var outline = TagGeometryBuilder.BuildOutline(t);
        Assert.True(outline.IsClosed);
        Assert.Equal(30, outline.GetBounds().Width, 2);
    }

    [Fact]
    public void TagGeometryBuilder_HoleCircleCentered()
    {
        var t = new TagTemplate { WidthMm = 50, HeightMm = 25 };
        t.Hole.Kind = HoleKind.Circle;
        t.Hole.Diameter = 4;
        t.Hole.Position = HolePosition.TopCenter;
        t.Hole.OffsetFromEdge = 2.5;
        var hole = TagGeometryBuilder.BuildHole(t);
        Assert.NotNull(hole);
        var c = TagGeometryBuilder.GetHoleCenter(t);
        Assert.Equal(25, c.X, 3);
        Assert.Equal(2.5, c.Y, 3);
    }

    [Fact]
    public void GetRotatedSize_Rotation90()
    {
        var t = new TagTemplate { WidthMm = 50, HeightMm = 25 };
        var (w, h) = TagGeometryBuilder.GetRotatedSize(t, 90);
        Assert.Equal(25, w, 3);
        Assert.Equal(50, h, 3);
    }
}
