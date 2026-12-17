namespace NumTag.Core.Geometry;

/// <summary>Точка в миллиметрах (базовая система координат ядра).</summary>
public readonly struct Pt
{
    public double X { get; }
    public double Y { get; }

    public Pt(double x, double y)
    {
        X = x;
        Y = y;
    }

    public static Pt operator +(Pt a, Pt b) => new(a.X + b.X, a.Y + b.Y);
    public static Pt operator -(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    public static Pt operator *(Pt p, double k) => new(p.X * k, p.Y * k);

    public double DistTo(Pt other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));

    public override string ToString() => $"{X:0.###};{Y:0.###}";
}

/// <summary>Прямоугольник в мм.</summary>
public readonly struct Rect
{
    public Rect(double x, double y, double width, double height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }

    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static Rect FromPoints(double x0, double y0, double x1, double y1) =>
        new(Math.Min(x0, x1), Math.Min(y0, y1), Math.Abs(x1 - x0), Math.Abs(y1 - y0));

    /// <summary>Расширяет прямоугольник на заданное значение со всех сторон.</summary>
    public Rect Inflate(double d) => new(X - d, Y - d, Width + 2 * d, Height + 2 * d);

    public bool Contains(Pt p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    public bool Intersects(Rect other) =>
        !(other.Left > Right || other.Right < Left || other.Top > Bottom || other.Bottom < Top);

    public Pt Center => new(X + Width / 2, Y + Height / 2);

    /// <summary>Объединение двух прямоугольников.</summary>
    public Rect Union(Rect other)
    {
        var x0 = Math.Min(Left, other.Left);
        var y0 = Math.Min(Top, other.Top);
        var x1 = Math.Max(Right, other.Right);
        var y1 = Math.Max(Bottom, other.Bottom);
        return FromPoints(x0, y0, x1, y1);
    }

    public override string ToString() => $"[{X:0.###},{Y:0.###} {Width:0.###}x{Height:0.###}]";
}

/// <summary>
/// Матрица аффинного преобразования 2x3 (a b c / d e f) — как в SkiaSharp.
/// X' = a*X + c*Y + e;  Y' = b*X + d*Y + f.
/// </summary>
public struct Matrix2D
{
    public double A, B, C, D, E, F;

    public static Matrix2D Identity { get; } = new() { A = 1, D = 1 };

    public static Matrix2D Translation(double tx, double ty) => new() { A = 1, D = 1, E = tx, F = ty };

    public static Matrix2D Rotation(double degrees)
    {
        var rad = degrees * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        return new Matrix2D { A = cos, B = sin, C = -sin, D = cos };
    }

    public static Matrix2D Scaling(double sx, double sy) => new() { A = sx, D = sy };

    /// <summary>Поворот вокруг точки.</summary>
    public static Matrix2D RotationAround(double degrees, double cx, double cy)
        => Translation(cx, cy) * Rotation(degrees) * Translation(-cx, -cy);

    /// <summary>Семантика: (m1 * m2) применяет m1, затем m2.</summary>
    public static Matrix2D operator *(Matrix2D m1, Matrix2D m2)
    {
        return new Matrix2D
        {
            A = m2.A * m1.A + m2.B * m1.C,
            B = m2.A * m1.B + m2.B * m1.D,
            C = m2.C * m1.A + m2.D * m1.C,
            D = m2.C * m1.B + m2.D * m1.D,
            E = m2.E * m1.A + m2.F * m1.C + m1.E,
            F = m2.E * m1.B + m2.F * m1.D + m1.F
        };
    }

    public Pt Apply(Pt p) => new(
        A * p.X + C * p.Y + E,
        B * p.X + D * p.Y + F);

    public Rect ApplyToRect(Rect r)
    {
        var p0 = Apply(new Pt(r.Left, r.Top));
        var p1 = Apply(new Pt(r.Right, r.Top));
        var p2 = Apply(new Pt(r.Right, r.Bottom));
        var p3 = Apply(new Pt(r.Left, r.Bottom));
        return Rect.FromPoints(
            Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X)),
            Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y)),
            Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X)),
            Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y)));
    }

    public double GetScale() => Math.Sqrt(Math.Abs(A * D - B * C));

    public Matrix2D Invert()
    {
        var det = A * D - B * C;
        if (Math.Abs(det) < 1e-12)
            throw new InvalidOperationException("Singular matrix");
        return new Matrix2D
        {
            A = D / det,
            B = -B / det,
            C = -C / det,
            D = A / det,
            E = (C * F - D * E) / det,
            F = (B * E - A * F) / det
        };
    }
}

/// <summary>
/// Сегмент пути: отрезок или кубическая кривая Безье (в мм).
/// Точка входа сегмента — конечная точка предыдущего.
/// </summary>
public readonly struct PathSegment
{
    public PathSegment(Pt p1, Pt p2)
    {
        P1 = p1;
        P2 = p2;
        C1 = null;
        C2 = null;
    }

    public PathSegment(Pt p1, Pt c1, Pt c2, Pt p2)
    {
        P1 = p1;
        C1 = c1;
        C2 = c2;
        P2 = p2;
    }

    public Pt P1 { get; }
    public Pt? C1 { get; }
    public Pt? C2 { get; }
    public Pt P2 { get; }

    public bool IsLine => C1 is null || C2 is null;

    public PathSegment Transform(in Matrix2D m) => IsLine
        ? new PathSegment(m.Apply(P1), m.Apply(P2))
        : new PathSegment(m.Apply(P1), m.Apply(C1!.Value), m.Apply(C2!.Value), m.Apply(P2));

    /// <summary>Аппроксимация кривой в полилинию для расчёта габаритов/точности DXF.</summary>
    public IEnumerable<Pt> Flatten(double tolerance = 0.02)
    {
        if (IsLine)
        {
            yield return P1;
            yield return P2;
            yield break;
        }

        yield return P1;
        const int steps = 16;
        var c1 = C1!.Value;
        var c2 = C2!.Value;
        for (var i = 1; i < steps; i++)
        {
            var t = i / (double)steps;
            var mt = 1 - t;
            var x = mt * mt * mt * P1.X + 3 * mt * mt * t * c1.X + 3 * mt * t * t * c2.X + t * t * t * P2.X;
            var y = mt * mt * mt * P1.Y + 3 * mt * mt * t * c1.Y + 3 * mt * t * t * c2.Y + t * t * t * P2.Y;
            yield return new Pt(x, y);
        }

        yield return P2;
    }
}

/// <summary>
/// Замкнутый или открытый путь из сегментов (мм). Базовый примитив векторного ядра.
/// </summary>
public class VectorPath
{
    public VectorPath()
    {
    }

    public VectorPath(Pt start)
    {
        Start = start;
    }

    public Pt Start { get; set; }
    public List<PathSegment> Segments { get; } = new();
    public bool IsClosed { get; set; }

    public void LineTo(Pt p) => Segments.Add(new PathSegment(Segments.Count == 0 ? Start : Segments[^1].P2, p));

    public void CubicTo(Pt c1, Pt c2, Pt p)
        => Segments.Add(new PathSegment(Segments.Count == 0 ? Start : Segments[^1].P2, c1, c2, p));

    public void Close()
    {
        IsClosed = true;
        if (Segments.Count > 0)
        {
            var last = Segments[^1].P2;
            if (last.DistTo(Start) > 1e-9)
                Segments.Add(new PathSegment(last, Start));
        }
    }

    /// <summary>Все точки аппроксимации (для габаритов, DXF-полилиний).</summary>
    public List<Pt> Flatten(double tolerance = 0.02)
    {
        var pts = new List<Pt> { Start };
        foreach (var seg in Segments)
        {
            var flat = seg.Flatten(tolerance).Skip(1);
            pts.AddRange(flat);
        }

        return pts;
    }

    public Rect GetBounds()
    {
        var pts = Flatten();
        if (pts.Count == 0) return default;
        var x0 = pts.Min(p => p.X);
        var y0 = pts.Min(p => p.Y);
        var x1 = pts.Max(p => p.X);
        var y1 = pts.Max(p => p.Y);
        return Rect.FromPoints(x0, y0, x1, y1);
    }

    public VectorPath Transform(Matrix2D m)
    {
        var np = new VectorPath(m.Apply(Start));
        foreach (var s in Segments)
            np.Segments.Add(s.Transform(m));
        np.IsClosed = IsClosed;
        return np;
    }
}

/// <summary>Геометрический примитив с привязкой к слою.</summary>
public class GeometryItem
{
    public VectorPath Path { get; set; } = new();
    public int LayerIndex { get; set; }
}

/// <summary>Служебные операции над геометрией шейпов.</summary>
public static class ShapeGeometry
{
    private const double Kappa = 0.5522847498307936; // 4/3*(sqrt(2)-1)

    /// <summary>Строит прямоугольник со скруглением (возможно разным по углам).</summary>
    public static VectorPath RoundedRect(Rect rect, double rTL, double rTR, double rBR, double rBL)
    {
        var w = rect.Width;
        var h = rect.Height;
        rTL = Math.Clamp(rTL, 0, Math.Min(w, h) / 2);
        rTR = Math.Clamp(rTR, 0, Math.Min(w, h) / 2);
        rBR = Math.Clamp(rBR, 0, Math.Min(w, h) / 2);
        rBL = Math.Clamp(rBL, 0, Math.Min(w, h) / 2);

        var p = new VectorPath(new Pt(rect.Left + rTL, rect.Top));
        p.LineTo(new Pt(rect.Right - rTR, rect.Top));
        if (rTR > 0) p.CubicTo(
            new Pt(rect.Right - rTR + rTR * Kappa, rect.Top),
            new Pt(rect.Right, rect.Top + rTR - rTR * Kappa),
            new Pt(rect.Right, rect.Top + rTR));
        p.LineTo(new Pt(rect.Right, rect.Bottom - rBR));
        if (rBR > 0) p.CubicTo(
            new Pt(rect.Right, rect.Bottom - rBR + rBR * Kappa),
            new Pt(rect.Right - rBR + rBR * Kappa, rect.Bottom),
            new Pt(rect.Right - rBR, rect.Bottom));
        p.LineTo(new Pt(rect.Left + rBL, rect.Bottom));
        if (rBL > 0) p.CubicTo(
            new Pt(rect.Left + rBL - rBL * Kappa, rect.Bottom),
            new Pt(rect.Left, rect.Bottom - rBL + rBL * Kappa),
            new Pt(rect.Left, rect.Bottom - rBL));
        p.LineTo(new Pt(rect.Left, rect.Top + rTL));
        if (rTL > 0) p.CubicTo(
            new Pt(rect.Left, rect.Top + rTL - rTL * Kappa),
            new Pt(rect.Left + rTL - rTL * Kappa, rect.Top),
            new Pt(rect.Left + rTL, rect.Top));
        p.Close();
        return p;
    }

    /// <summary>Эллипс из четырёх кривых Безье.</summary>
    public static VectorPath Ellipse(Rect rect)
    {
        var cx = rect.X + rect.Width / 2;
        var cy = rect.Y + rect.Height / 2;
        var rx = rect.Width / 2;
        var ry = rect.Height / 2;
        var kx = rx * Kappa;
        var ky = ry * Kappa;

        var p = new VectorPath(new Pt(cx + rx, cy));
        p.CubicTo(new Pt(cx + rx, cy + ky), new Pt(cx + kx, cy + ry), new Pt(cx, cy + ry));
        p.CubicTo(new Pt(cx - kx, cy + ry), new Pt(cx - rx, cy + ky), new Pt(cx - rx, cy));
        p.CubicTo(new Pt(cx - rx, cy - ky), new Pt(cx - kx, cy - ry), new Pt(cx, cy - ry));
        p.CubicTo(new Pt(cx + kx, cy - ry), new Pt(cx + rx, cy - ky), new Pt(cx + rx, cy));
        p.Close();
        return p;
    }

    /// <summary>Правильный N-угольник (hexagon и т.п.).</summary>
    public static VectorPath RegularPolygon(Pt center, int sides, double radius)
    {
        var p = new VectorPath();
        for (var i = 0; i < sides; i++)
        {
            var ang = -Math.PI / 2 + i * 2 * Math.PI / sides;
            var v = new Pt(center.X + radius * Math.Cos(ang), center.Y + radius * Math.Sin(ang));
            if (i == 0) p.Start = v;
            else p.LineTo(v);
        }

        p.Close();
        return p;
    }

    /// <summary>Бирка со срезанными углами (chamfered corners).</summary>
    public static VectorPath ChamferedRect(Rect rect, double chamfer)
    {
        chamfer = Math.Clamp(chamfer, 0, Math.Min(rect.Width, rect.Height) / 2);
        var p = new VectorPath(new Pt(rect.Left + chamfer, rect.Top));
        p.LineTo(new Pt(rect.Right - chamfer, rect.Top));
        p.LineTo(new Pt(rect.Right, rect.Top + chamfer));
        p.LineTo(new Pt(rect.Right, rect.Bottom - chamfer));
        p.LineTo(new Pt(rect.Right - chamfer, rect.Bottom));
        p.LineTo(new Pt(rect.Left + chamfer, rect.Bottom));
        p.LineTo(new Pt(rect.Left, rect.Bottom - chamfer));
        p.LineTo(new Pt(rect.Left, rect.Top + chamfer));
        p.Close();
        return p;
    }

    /// <summary>
    /// Прямоугольник с углами заданного стиля: скругление, фаска (срез) или выемка (внутрь).
    /// </summary>
    public static VectorPath StyledCornerRect(Rect rect, double size,
        CornerStyle tl, CornerStyle tr, CornerStyle br, CornerStyle bl)
    {
        size = Math.Clamp(size, 0, Math.Min(rect.Width, rect.Height) / 2);
        if (size <= 0)
            return RoundedRect(rect, 0, 0, 0, 0);

        var p = new VectorPath();
        // Обходим углы: TL -> TR -> BR -> BL. Начинаем с конца верхнего края.
        p.Start = new Pt(rect.Left + size, rect.Top);

        // Верхний край до TR, угол TR
        p.LineTo(new Pt(rect.Right - size, rect.Top));
        AppendCorner(p, new Pt(rect.Right - size, rect.Top), new Pt(rect.Right, rect.Top + size), size, tr,
            new Pt(rect.Right, rect.Top));

        // Правый край до BR, угол BR
        p.LineTo(new Pt(rect.Right, rect.Bottom - size));
        AppendCorner(p, new Pt(rect.Right, rect.Bottom - size), new Pt(rect.Right - size, rect.Bottom), size, br,
            new Pt(rect.Right, rect.Bottom));

        // Нижний край до BL, угол BL
        p.LineTo(new Pt(rect.Left + size, rect.Bottom));
        AppendCorner(p, new Pt(rect.Left + size, rect.Bottom), new Pt(rect.Left, rect.Bottom - size), size, bl,
            new Pt(rect.Left, rect.Bottom));

        // Левый край до TL, угол TL
        p.LineTo(new Pt(rect.Left, rect.Top + size));
        AppendCorner(p, new Pt(rect.Left, rect.Top + size), new Pt(rect.Left + size, rect.Top), size, tl,
            new Pt(rect.Left, rect.Top));

        p.Close();
        return p;
    }

    /// <summary>
    /// Добавляет сегмент угла от точки a к точке b (угол прямой, a и b — концы краёв).
    /// center — вершина прямого угла (геометрический угол прямоугольника).
    /// </summary>
    private static void AppendCorner(VectorPath p, Pt a, Pt b, double size, CornerStyle style, Pt? corner = null)
    {
        switch (style)
        {
            case CornerStyle.Round:
                // Дуга: контрольные точки на краях на расстоянии kappa*size от угла.
                const double k = Kappa;
                var cornerPt = corner ?? new Pt(
                    Math.Abs(a.Y - b.Y) < 1e-9 ? a.X : b.X,
                    Math.Abs(a.X - b.X) < 1e-9 ? a.Y : b.Y);
                // c1: от a в сторону угла; c2: от b в сторону угла
                var dirToCornerFromA = new Pt(cornerPt.X - a.X, cornerPt.Y - a.Y);
                var dirToCornerFromB = new Pt(cornerPt.X - b.X, cornerPt.Y - b.Y);
                var c1 = new Pt(a.X + dirToCornerFromA.X * k, a.Y + dirToCornerFromA.Y * k);
                var c2 = new Pt(b.X + dirToCornerFromB.X * k, b.Y + dirToCornerFromB.Y * k);
                p.CubicTo(c1, c2, b);
                break;

            case CornerStyle.Chamfer:
                // Фаска: прямой срез от a к b.
                p.LineTo(b);
                break;

            case CornerStyle.Notch:
                // Выемка: вершина треугольника в точке прямого угла (внутрь фигуры).
                var nc = corner ?? new Pt(
                    Math.Abs(a.Y - b.Y) < 1e-9 ? a.X : b.X,
                    Math.Abs(a.X - b.X) < 1e-9 ? a.Y : b.Y);
                p.LineTo(nc);
                p.LineTo(b);
                break;

            default:
                p.LineTo(b);
                break;
        }
    }

    /// <summary>Пользовательский полигон по списку точек.</summary>
    public static VectorPath Polygon(IReadOnlyList<Pt> points)
    {
        if (points.Count < 2) throw new ArgumentException("Нужно минимум 2 точки");
        var p = new VectorPath(points[0]);
        for (var i = 1; i < points.Count; i++)
            p.LineTo(points[i]);
        p.Close();
        return p;
    }

    /// <summary>Овальное отверстие.</summary>
    public static VectorPath HoleEllipse(Pt center, double rx, double ry)
        => Ellipse(new Rect(center.X - rx, center.Y - ry, rx * 2, ry * 2));

    /// <summary>Щелевое отверстие (скруглённый прямоугольник малой высоты).</summary>
    public static VectorPath HoleSlot(Pt center, double width, double height)
    {
        var r = Math.Min(width, height) / 2;
        return RoundedRect(new Rect(center.X - width / 2, center.Y - height / 2, width, height), r, r, r, r);
    }
}

/// <summary>Стиль угла бирки.</summary>
public enum CornerStyle
{
    Round = 0,   // скругление
    Chamfer = 1, // фаска (срез)
    Notch = 2    // выемка (внутрь)
}
