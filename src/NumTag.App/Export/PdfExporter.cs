using System.IO;
using NumTag.App.Rendering;
using NumTag.Core.Document;
using NumTag.Core.Export;
using NumTag.Core.Units;
using SkiaSharp;
using Svg.Skia;

namespace NumTag.App.Export;

/// <summary>
/// Экспорт в PDF через SkiaSharp (SKDocument). Каждый лист — отдельная страница
/// точного размера в миллиметрах. Векторные контуры, текст и логотипы рисуются
/// тем же кодом, что и предпросмотр, поэтому поворот, автоподгонка, интервалы и
/// прозрачность логотипа совпадают с тем, что видит пользователь.
/// </summary>
public class PdfExporter
{
    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        if (sheetWidthMm <= 0 || sheetHeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(sheetWidthMm), "Размер страницы должен быть положительным.");

        using var ms = new MemoryStream();
        var metadata = new SKDocumentPdfMetadata
        {
            Title = "NumTag Studio",
            Author = "NumTag Studio",
            Creator = "NumTag Studio",
            Producer = "NumTag Studio"
        };
        using (var document = SKDocument.CreatePdf(ms, metadata)
                              ?? throw new InvalidOperationException("Не удалось создать PDF-документ."))
        {
            var pageWidthPt = (float)(sheetWidthMm * UnitsHelper.PtPerMm);
            var pageHeightPt = (float)(sheetHeightMm * UnitsHelper.PtPerMm);
            foreach (var page in pages)
            {
                using var canvas = document.BeginPage(pageWidthPt, pageHeightPt);
                canvas.Clear(SKColors.White);
                canvas.Scale((float)UnitsHelper.PtPerMm);
                DrawPage(canvas, page);
                document.EndPage();
            }
            document.Close();
        }

        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, ms.ToArray());
    }

    private static void DrawPage(SKCanvas canvas, ExportPage page)
    {
        foreach (var p in page.Paths)
        {
            using var skPath = ToSkiaPath(p.Path);
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0.25f,
                Color = ParseColor(p.LayerColorHex, SKColors.Black),
                IsAntialias = true
            };
            canvas.DrawPath(skPath, paint);
        }

        foreach (var img in page.Images)
        {
            using var bitmap = DecodeImage(img);
            if (bitmap is null) continue;
            var cx = (float)(img.Rect.X + img.Rect.Width / 2);
            var cy = (float)(img.Rect.Y + img.Rect.Height / 2);
            using var paint = new SKPaint
            {
                IsAntialias = true,
                FilterQuality = SKFilterQuality.High,
                Color = new SKColor(255, 255, 255, (byte)(Math.Clamp(img.Opacity, 0, 1) * 255))
            };
            canvas.Save();
            canvas.Translate(cx, cy);
            if (Math.Abs(img.RotationDeg) > 0.001)
                canvas.RotateDegrees((float)img.RotationDeg);
            canvas.DrawBitmap(bitmap,
                new SKRect((float)(-img.Rect.Width / 2), (float)(-img.Rect.Height / 2),
                    (float)(img.Rect.Width / 2), (float)(img.Rect.Height / 2)), paint);
            canvas.Restore();
        }

        foreach (var t in page.Texts)
        {
            if (string.IsNullOrEmpty(t.Content) || t.SizeMm <= 0) continue;
            using var typeface = SkiaTextHelper.LoadTypeface(t.FontFamily, t.Bold, t.Italic);
            using var font = new SKFont(typeface, (float)t.SizeMm);
            using var paint = new SKPaint
            {
                Color = ParseColor(t.ColorHex, SKColors.Black),
                IsAntialias = true
            };
            var spacing = (float)t.LetterSpacingMm;
            var width = SkiaTextHelper.MeasureTextWidth(t.Content, font, paint, spacing);
            var offsetX = t.Align switch
            {
                TextAlignment.Left => 0f,
                TextAlignment.Right => -width,
                _ => -width / 2f
            };
            canvas.Save();
            canvas.Translate((float)t.Position.X, (float)t.Position.Y);
            if (Math.Abs(t.RotationDeg) > 0.001)
                canvas.RotateDegrees((float)t.RotationDeg);
            SkiaTextHelper.DrawTextLine(canvas, t.Content, offsetX, 0, font, paint, spacing,
                t.Underline, t.StrikeThrough);
            canvas.Restore();
        }
    }

    private static SKBitmap? DecodeImage(ExportImage img)
    {
        byte[]? bytes = null;
        if (!string.IsNullOrEmpty(img.NormalizedPngBase64))
            bytes = Convert.FromBase64String(img.NormalizedPngBase64);
        else if (!string.IsNullOrEmpty(img.EmbeddedDataBase64))
            bytes = Convert.FromBase64String(img.EmbeddedDataBase64);
        else if (!string.IsNullOrEmpty(img.SourcePath) && File.Exists(img.SourcePath))
            bytes = File.ReadAllBytes(img.SourcePath);
        if (bytes is null) return null;

        var isSvg = img.Format == LogoFormat.Svg ||
                    Path.GetExtension(img.SourcePath ?? string.Empty).Equals(".svg", StringComparison.OrdinalIgnoreCase);
        if (!isSvg) return SKBitmap.Decode(bytes);

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var svg = new SKSvg();
            svg.Load(stream);
            if (svg.Picture is null) return null;
            var bounds = svg.Picture.CullRect;
            var targetW = Math.Clamp((int)Math.Ceiling(img.Rect.Width / 25.4 * 300.0), 1, 2048);
            var targetH = Math.Clamp((int)Math.Ceiling(img.Rect.Height / 25.4 * 300.0), 1, 2048);
            var bmp = new SKBitmap(targetW, targetH);
            using var canvas = new SKCanvas(bmp);
            canvas.Clear(SKColors.Transparent);
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                canvas.Scale(targetW / bounds.Width, targetH / bounds.Height);
                canvas.Translate(-bounds.Left, -bounds.Top);
            }
            canvas.DrawPicture(svg.Picture);
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static SKPath ToSkiaPath(NumTag.Core.Geometry.VectorPath path)
    {
        var sk = new SKPath();
        sk.MoveTo((float)path.Start.X, (float)path.Start.Y);
        foreach (var seg in path.Segments)
        {
            if (seg.IsLine)
                sk.LineTo((float)seg.P2.X, (float)seg.P2.Y);
            else
                sk.CubicTo((float)seg.C1!.Value.X, (float)seg.C1.Value.Y,
                    (float)seg.C2!.Value.X, (float)seg.C2.Value.Y, (float)seg.P2.X, (float)seg.P2.Y);
        }
        if (path.IsClosed) sk.Close();
        return sk;
    }

    private static SKColor ParseColor(string? hex, SKColor fallback)
        => !string.IsNullOrEmpty(hex) && SKColor.TryParse(hex, out var c) ? c : fallback;
}
