using System.Globalization;
using System.Text;
using NumTag.Core.Document;
using SkiaSharp;

namespace NumTag.Core.Export;

/// <summary>Векторный контур строки текста в локальных координатах (базовая линия y=0).</summary>
internal sealed class TextOutlineData : IDisposable
{
    public required List<SKPath> FillPaths { get; init; }
    public required List<(float X1, float Y1, float X2, float Y2)> DecorationLines { get; init; }
    public required float DecorationWidth { get; init; }

    public void Dispose()
    {
        foreach (var path in FillPaths) path.Dispose();
    }
}

/// <summary>
/// Преобразует текст в кривые через SkiaSharp. Используется SVG-экспортом:
/// шрифт не требуется в итоговом файле, кириллица и пользовательские шрифты
/// выводятся одинаково на любой системе.
/// </summary>
internal static class SkiaOutlineBuilder
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static TextOutlineData? BuildTextOutline(ExportText t)
    {
        if (string.IsNullOrEmpty(t.Content) || t.SizeMm <= 0) return null;

        using var typeface = LoadTypeface(t.FontFamily, t.Bold, t.Italic);
        using var paint = new SKPaint
        {
            Typeface = typeface,
            TextSize = (float)t.SizeMm,
            IsAntialias = false
        };

        var spacing = (float)t.LetterSpacingMm;
        var paths = new List<SKPath>();
        float width;
        float startX;

        if (Math.Abs(spacing) < 0.0001f)
        {
            width = Math.Max(0, paint.MeasureText(t.Content));
            startX = StartX(t.Align, width);
            var path = paint.GetTextPath(t.Content, startX, 0);
            if (path is not null) paths.Add(path);
        }
        else
        {
            var elements = GetTextElements(t.Content);
            if (elements.Count == 0) return null;
            width = Math.Max(0, elements.Sum(e => paint.MeasureText(e)) + spacing * (elements.Count - 1));
            startX = StartX(t.Align, width);
            var x = startX;
            foreach (var element in elements)
            {
                var path = paint.GetTextPath(element, x, 0);
                if (path is not null) paths.Add(path);
                x += paint.MeasureText(element) + spacing;
            }
        }

        if (paths.Count == 0) return null;

        var lines = new List<(float, float, float, float)>();
        if (t.Underline)
            lines.Add((startX, (float)(t.SizeMm * 0.12), startX + width, (float)(t.SizeMm * 0.12)));
        if (t.StrikeThrough)
            lines.Add((startX, (float)(-t.SizeMm * 0.35), startX + width, (float)(-t.SizeMm * 0.35)));

        return new TextOutlineData
        {
            FillPaths = paths,
            DecorationLines = lines,
            DecorationWidth = (float)Math.Max(0.1, t.SizeMm * 0.08)
        };
    }

    private static float StartX(TextAlignment align, float width) => align switch
    {
        TextAlignment.Left => 0f,
        TextAlignment.Right => -width,
        _ => -width / 2f
    };

    private static List<string> GetTextElements(string text)
    {
        var list = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) list.Add(e.GetTextElement());
        return list;
    }

    public static SKTypeface LoadTypeface(string family, bool bold, bool italic)
    {
        var style = new SKFontStyle(
            bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        if (!string.IsNullOrWhiteSpace(family) && File.Exists(family))
            return SKTypeface.FromFile(family) ?? SKTypeface.Default;
        return SKTypeface.FromFamilyName(family, style) ?? SKTypeface.Default;
    }

    /// <summary>Сериализует SKPath в атрибут d для SVG (M/L/C/Z, абсолютные координаты).</summary>
    public static string ToPathData(SKPath path)
    {
        var sb = new StringBuilder();
        using var iterator = path.CreateRawIterator();
        var pts = new SKPoint[4];
        while (true)
        {
            var verb = iterator.Next(pts);
            if (verb == SKPathVerb.Done) break;
            switch (verb)
            {
                case SKPathVerb.Move:
                    sb.Append($"M {Fmt(pts[0].X)} {Fmt(pts[0].Y)} ");
                    break;
                case SKPathVerb.Line:
                    sb.Append($"L {Fmt(pts[1].X)} {Fmt(pts[1].Y)} ");
                    break;
                case SKPathVerb.Quad:
                case SKPathVerb.Conic:
                {
                    var p0 = pts[0];
                    var p1 = pts[1];
                    var p2 = pts[2];
                    var c1 = new SKPoint(p0.X + 2f / 3f * (p1.X - p0.X), p0.Y + 2f / 3f * (p1.Y - p0.Y));
                    var c2 = new SKPoint(p2.X + 2f / 3f * (p1.X - p2.X), p2.Y + 2f / 3f * (p1.Y - p2.Y));
                    sb.Append($"C {Fmt(c1.X)} {Fmt(c1.Y)} {Fmt(c2.X)} {Fmt(c2.Y)} {Fmt(p2.X)} {Fmt(p2.Y)} ");
                    break;
                }
                case SKPathVerb.Cubic:
                    sb.Append($"C {Fmt(pts[1].X)} {Fmt(pts[1].Y)} {Fmt(pts[2].X)} {Fmt(pts[2].Y)} {Fmt(pts[3].X)} {Fmt(pts[3].Y)} ");
                    break;
                case SKPathVerb.Close:
                    sb.Append("Z ");
                    break;
            }
        }
        return sb.ToString().Trim();
    }

    internal static string Fmt(double v) => v.ToString("0.###", Inv);
}
