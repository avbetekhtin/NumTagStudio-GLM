using System.Globalization;
using System.Text;
using NumTag.Core.Document;
using NumTag.Core.Geometry;
using SkiaSharp;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в EPS (PostScript Level 2). Контуры, номера и логотипы выводятся
/// в правильной системе координат (Y вверх), листы разносятся по вертикали.
/// Текст переводится в кривые через SkiaSharp, поэтому кириллица и пользовательские
/// шрифты не зависят от наличия шрифтов в просмотрщике. Логотипы встраиваются как
/// растровые изображения (RGB) с учётом прозрачности на белом фоне.
/// </summary>
public class EpsExporter
{
    private const double PtPerMm = 72.0 / 25.4;

    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        var pageCount = Math.Max(1, pages.Count);
        var totalHeightMm = sheetHeightMm * pageCount;
        var sb = new StringBuilder();
        sb.AppendLine("%!PS-Adobe-3.0 EPSF-3.0");
        sb.AppendLine("%%Creator: NumTag Studio");
        sb.AppendLine("%%Title: NumTag Studio export");
        sb.AppendLine($"%%BoundingBox: 0 0 {Math.Ceiling(sheetWidthMm * PtPerMm).ToString("0", CultureInfo.InvariantCulture)} {Math.Ceiling(totalHeightMm * PtPerMm).ToString("0", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"%%HiResBoundingBox: 0 0 {Fmt(sheetWidthMm * PtPerMm)} {Fmt(totalHeightMm * PtPerMm)}");
        sb.AppendLine("%%LanguageLevel: 2");
        sb.AppendLine("%%EndComments");
        sb.AppendLine("%%BeginProlog");
        sb.AppendLine("/m {moveto} bind def");
        sb.AppendLine("/l {lineto} bind def");
        sb.AppendLine("/c {curveto} bind def");
        sb.AppendLine("/S {stroke} bind def");
        sb.AppendLine("%%EndProlog");

        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var page = pages[pageIndex];
            var pageTopMm = totalHeightMm - pageIndex * sheetHeightMm;

            double ToX(double xMm) => xMm * PtPerMm;
            double ToY(double yMm) => (pageTopMm - yMm) * PtPerMm;

            foreach (var p in page.Paths)
            {
                EmitVectorPath(sb, p, ToX, ToY);
            }

            foreach (var img in page.Images)
            {
                EmitRasterImage(sb, img, pageTopMm, sheetHeightMm, sheetWidthMm, pages.Count);
            }

            foreach (var t in page.Texts)
            {
                EmitOutlinedText(sb, t, ToX, ToY);
            }
        }

        sb.AppendLine("showpage");
        sb.AppendLine("%%EOF");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static void EmitVectorPath(StringBuilder sb, ExportPath item,
        Func<double, double> toX, Func<double, double> toY)
    {
        var color = ParseColor(item.LayerColorHex);
        sb.AppendLine("gsave");
        sb.AppendLine($"{Fmt3(color.R)} {Fmt3(color.G)} {Fmt3(color.B)} setrgbcolor");
        sb.AppendLine($"{Fmt(0.25 * PtPerMm)} setlinewidth");
        sb.Append("newpath ");
        sb.Append($"{Fmt(toX(item.Path.Start.X))} {Fmt(toY(item.Path.Start.Y))} m ");
        foreach (var seg in item.Path.Segments)
        {
            if (seg.IsLine)
            {
                sb.Append($"{Fmt(toX(seg.P2.X))} {Fmt(toY(seg.P2.Y))} l ");
            }
            else
            {
                sb.Append($"{Fmt(toX(seg.C1!.Value.X))} {Fmt(toY(seg.C1.Value.Y))} " +
                          $"{Fmt(toX(seg.C2!.Value.X))} {Fmt(toY(seg.C2.Value.Y))} " +
                          $"{Fmt(toX(seg.P2.X))} {Fmt(toY(seg.P2.Y))} c ");
            }
        }
        if (item.Path.IsClosed) sb.Append("closepath ");
        sb.AppendLine("S grestore");
    }

    // Примитивный безопасный парсинг без зависимости от System.Drawing.ColorTranslator.
    private readonly record struct Rgb(double R, double G, double B);

    private static Rgb ParseColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && SKColor.TryParse(hex, out var c))
            return new Rgb(c.Red / 255.0, c.Green / 255.0, c.Blue / 255.0);
        return new Rgb(0, 0, 0);
    }

    private static void EmitOutlinedText(StringBuilder sb, ExportText t,
        Func<double, double> toX, Func<double, double> toY)
    {
        if (string.IsNullOrEmpty(t.Content) || t.SizeMm <= 0) return;

        using var typeface = LoadTypeface(t.FontFamily, t.Bold, t.Italic);
        using var paint = new SKPaint
        {
            Typeface = typeface,
            TextSize = (float)t.SizeMm,
            IsAntialias = false
        };
        var elements = new List<string>();
        var e = StringInfo.GetTextElementEnumerator(t.Content);
        while (e.MoveNext()) elements.Add(e.GetTextElement());
        if (elements.Count == 0) return;

        var spacing = (float)t.LetterSpacingMm;
        var width = paint.MeasureText(t.Content) + Math.Max(0, elements.Count - 1) * spacing;
        var startX = t.Align switch
        {
            TextAlignment.Left => 0f,
            TextAlignment.Right => -width,
            _ => -width / 2f
        };
        var angleRad = t.RotationDeg * Math.PI / 180.0;
        var cos = Math.Cos(angleRad);
        var sin = Math.Sin(angleRad);

        (double X, double Y) ToPsPoint(float lx, float ly)
        {
            var sx = t.Position.X + cos * lx - sin * ly;
            var sy = t.Position.Y + sin * lx + cos * ly;
            return (toX(sx), toY(sy));
        }

        var color = ParseColor(t.ColorHex);
        sb.AppendLine("gsave");
        sb.AppendLine($"{Fmt3(color.R)} {Fmt3(color.G)} {Fmt3(color.B)} setrgbcolor");

        if (Math.Abs(spacing) < 0.0001f)
        {
            using var path = paint.GetTextPath(t.Content, startX, 0);
            if (path is not null)
                EmitFilledSkPath(sb, path, ToPsPoint);
        }
        else
        {
            var currentX = startX;
            foreach (var element in elements)
            {
                using var path = paint.GetTextPath(element, currentX, 0);
                if (path is not null)
                    EmitFilledSkPath(sb, path, ToPsPoint);
                currentX += paint.MeasureText(element) + spacing;
            }
        }

        if (t.Underline || t.StrikeThrough)
        {
            var thickness = Math.Max(0.1, t.SizeMm * 0.08);
            sb.AppendLine($"{Fmt(thickness * PtPerMm)} setlinewidth");
            if (t.Underline)
                EmitLine(sb, ToPsPoint(startX, (float)(t.SizeMm * 0.12)), ToPsPoint(startX + width, (float)(t.SizeMm * 0.12)));
            if (t.StrikeThrough)
                EmitLine(sb, ToPsPoint(startX, (float)(-t.SizeMm * 0.35)), ToPsPoint(startX + width, (float)(-t.SizeMm * 0.35)));
        }
        sb.AppendLine("grestore");
    }

    private static void EmitLine(StringBuilder sb, (double X, double Y) a, (double X, double Y) b)
    {
        sb.AppendLine($"newpath {Fmt(a.X)} {Fmt(a.Y)} m {Fmt(b.X)} {Fmt(b.Y)} l S");
    }

    private static void EmitFilledSkPath(StringBuilder sb, SKPath path,
        Func<float, float, (double X, double Y)> transform)
    {
        sb.AppendLine("newpath");
        using var iterator = path.CreateRawIterator();
        var pts = new SKPoint[4];
        while (true)
        {
            var verb = iterator.Next(pts);
            if (verb == SKPathVerb.Done) break;
            switch (verb)
            {
                case SKPathVerb.Move:
                {
                    var p = transform(pts[0].X, pts[0].Y);
                    sb.AppendLine($"{Fmt(p.X)} {Fmt(p.Y)} m");
                    break;
                }
                case SKPathVerb.Line:
                {
                    var p = transform(pts[1].X, pts[1].Y);
                    sb.AppendLine($"{Fmt(p.X)} {Fmt(p.Y)} l");
                    break;
                }
                case SKPathVerb.Quad:
                case SKPathVerb.Conic:
                {
                    var p0 = pts[0];
                    var p1 = pts[1];
                    var p2 = pts[2];
                    var c1 = new SKPoint(p0.X + 2f / 3f * (p1.X - p0.X), p0.Y + 2f / 3f * (p1.Y - p0.Y));
                    var c2 = new SKPoint(p2.X + 2f / 3f * (p1.X - p2.X), p2.Y + 2f / 3f * (p1.Y - p2.Y));
                    EmitCurve(sb, transform, c1, c2, p2);
                    break;
                }
                case SKPathVerb.Cubic:
                {
                    EmitCurve(sb, transform, pts[1], pts[2], pts[3]);
                    break;
                }
                case SKPathVerb.Close:
                    sb.AppendLine("closepath");
                    break;
            }
        }
        sb.AppendLine(path.FillType == SKPathFillType.EvenOdd ? "eofill" : "fill");
    }

    private static void EmitCurve(StringBuilder sb,
        Func<float, float, (double X, double Y)> transform, SKPoint c1, SKPoint c2, SKPoint p2)
    {
        var a = transform(c1.X, c1.Y);
        var b = transform(c2.X, c2.Y);
        var c = transform(p2.X, p2.Y);
        sb.AppendLine($"{Fmt(a.X)} {Fmt(a.Y)} {Fmt(b.X)} {Fmt(b.Y)} {Fmt(c.X)} {Fmt(c.Y)} c");
    }

    private static SKTypeface LoadTypeface(string family, bool bold, bool italic)
    {
        var style = new SKFontStyle(
            bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        if (!string.IsNullOrWhiteSpace(family) && File.Exists(family))
            return SKTypeface.FromFile(family) ?? SKTypeface.Default;
        return SKTypeface.FromFamilyName(family, style) ?? SKTypeface.Default;
    }

    private static void EmitRasterImage(StringBuilder sb, ExportImage img, double pageTopMm,
        double sheetHeightMm, double sheetWidthMm, int pageCount)
    {
        byte[]? data = null;
        if (!string.IsNullOrEmpty(img.NormalizedPngBase64))
            data = Convert.FromBase64String(img.NormalizedPngBase64);
        else if (!string.IsNullOrEmpty(img.EmbeddedDataBase64))
            data = Convert.FromBase64String(img.EmbeddedDataBase64);
        else if (!string.IsNullOrEmpty(img.SourcePath) && File.Exists(img.SourcePath))
            data = File.ReadAllBytes(img.SourcePath);
        if (data is null) return;

        using var decoded = SKBitmap.Decode(data);
        if (decoded is null) return;

        var targetW = Math.Clamp((int)Math.Ceiling(img.Rect.Width / 25.4 * 200.0), 1, 400);
        var targetH = Math.Clamp((int)Math.Ceiling(img.Rect.Height / 25.4 * 200.0), 1, 400);
        // Не раздуваем мелкие логотипы и не позволяем длинной стороне выйти за 400 px.
        var longSide = Math.Max(targetW, targetH);
        if (longSide > 400)
        {
            var k = 400.0 / longSide;
            targetW = Math.Max(1, (int)(targetW * k));
            targetH = Math.Max(1, (int)(targetH * k));
        }

        using var composed = new SKBitmap(new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(composed))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, (byte)(Math.Clamp(img.Opacity, 0, 1) * 255)),
                FilterQuality = SKFilterQuality.Medium,
                IsAntialias = true
            };
            canvas.DrawBitmap(decoded, new SKRect(0, 0, targetW, targetH), paint);
        }

        // Матрица отображает единичный квадрат изображения (0..1, 0..1 сверху вниз)
        // в координаты страницы с учётом поворота и Y-инверсии PostScript.
        var w = img.Rect.Width;
        var h = img.Rect.Height;
        var cx = img.Rect.X + w / 2;
        var cy = img.Rect.Y + h / 2;
        var rad = img.RotationDeg * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var ux = cos * w;
        var uy = sin * w;
        var vx = -sin * h;
        var vy = cos * h;
        var baseX = cx - (ux + vx) / 2;
        var baseY = cy - (uy + vy) / 2;

        var a = ux * PtPerMm;
        var b = -uy * PtPerMm;
        var c = vx * PtPerMm;
        var d = -vy * PtPerMm;
        var tx = baseX * PtPerMm;
        var ty = (pageTopMm - baseY) * PtPerMm;

        sb.AppendLine("gsave");
        // PostScript рисует изображение в единичном квадрате текущей системы координат.
        // CTM задаёт положение/поворот/масштаб картинки, а матрица colorimage —
        // соответствие единичного квадрата пиксельной сетке (W×H, сверху вниз).
        sb.AppendLine($"[{Fmt(a)} {Fmt(b)} {Fmt(c)} {Fmt(d)} {Fmt(tx)} {Fmt(ty)}] concat");
        sb.AppendLine($"{targetW} {targetH} 8 [{targetW} 0 0 -{targetH} 0 {targetH}]");
        sb.Append($"{{currentfile {targetW * 3} string readhexstring pop}} false 3 colorimage");
        sb.AppendLine();

        var line = new StringBuilder(96);
        for (var y = 0; y < targetH; y++)
        {
            for (var x = 0; x < targetW; x++)
            {
                var px = composed.GetPixel(x, y);
                line.Append(px.Red.ToString("X2")).Append(px.Green.ToString("X2")).Append(px.Blue.ToString("X2"));
                if (line.Length >= 72)
                {
                    sb.AppendLine(line.ToString());
                    line.Clear();
                }
            }
        }
        if (line.Length > 0) sb.AppendLine(line.ToString());
        sb.AppendLine("grestore");
    }

    private static string Fmt(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Fmt3(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
