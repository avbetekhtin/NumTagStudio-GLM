using System.IO;
using NumTag.Core.Export;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SkiaSharp;

namespace NumTag.App.Export;

/// <summary>
/// Экспорт в PDF через QuestPDF. Каждый лист — страница с точными размерами в мм.
/// Векторная графика — через SKCanvas QuestPDF.Canvas.
/// </summary>
public class PdfExporter
{
    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        Document.Create(container =>
        {
            foreach (var page in pages)
            {
                var pageRef = page;
                container.Page(page =>
                {
                    page.Size((float)sheetWidthMm, (float)sheetHeightMm, Unit.Millimetre);
                    page.Margin(0);
                    page.Content().Canvas((canvas, _) =>
                    {
                        const float mmToPx = 96f / 25.4f;
                        DrawOnCanvas((SKCanvas)(object)canvas, mmToPx, pageRef);
                    });
                });
            }
        }).GeneratePdf(path);
    }

    private static void DrawOnCanvas(SKCanvas canvas, float mmToPx, ExportPage page)
    {
        canvas.Clear(SKColors.White);

        foreach (var p in page.Paths)
        {
            using var path = new SKPath();
            path.MoveTo((float)(p.Path.Start.X * mmToPx), (float)(p.Path.Start.Y * mmToPx));
            foreach (var seg in p.Path.Segments)
            {
                if (seg.IsLine)
                    path.LineTo((float)(seg.P2.X * mmToPx), (float)(seg.P2.Y * mmToPx));
                else
                    path.CubicTo(
                        (float)(seg.C1!.Value.X * mmToPx), (float)(seg.C1.Value.Y * mmToPx),
                        (float)(seg.C2!.Value.X * mmToPx), (float)(seg.C2.Value.Y * mmToPx),
                        (float)(seg.P2.X * mmToPx), (float)(seg.P2.Y * mmToPx));
            }

            if (p.Path.IsClosed) path.Close();

            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0.25f * mmToPx,
                Color = SKColor.TryParse(p.LayerColorHex, out var c) ? c : SKColors.Black,
                IsAntialias = true
            };
            canvas.DrawPath(path, paint);
        }

        foreach (var t in page.Texts)
        {
            using var typeface = LoadTypeface(t.FontFamily, t.Bold, t.Italic);
            using var font = new SKFont(typeface, (float)(t.SizeMm * mmToPx));
            using var paint = new SKPaint
            {
                Color = SKColor.TryParse(t.ColorHex, out var c) ? c : SKColors.Black,
                IsAntialias = true
            };

            // Горизонтальное выравнивание: сдвигаем x на ширину строки
            var glyphs = new ushort[t.Content.Length];
            for (var i = 0; i < t.Content.Length; i++) glyphs[i] = t.Content[i];
            var textWidth = font.MeasureText(glyphs, paint);
            var x = t.Align switch
            {
                NumTag.Core.Document.TextAlignment.Left => (float)(t.Position.X * mmToPx),
                NumTag.Core.Document.TextAlignment.Right => (float)(t.Position.X * mmToPx) - textWidth,
                _ => (float)(t.Position.X * mmToPx) - textWidth / 2
            };

            var cx = (float)(t.Position.X * mmToPx);
            var cy = (float)(t.Position.Y * mmToPx);
            if (Math.Abs(t.RotationDeg) > 0.01)
            {
                canvas.Save();
                canvas.RotateDegrees((float)t.RotationDeg, cx, cy);
            }
            canvas.DrawText(t.Content, x, (float)(t.Position.Y * mmToPx), font, paint);
            if (Math.Abs(t.RotationDeg) > 0.01)
                canvas.Restore();
        }

        // Логотипы
        foreach (var img in page.Images)
        {
            if (!File.Exists(img.SourcePath)) continue;
            using var bmp = SKBitmap.Decode(img.SourcePath);
            if (bmp == null) continue;
            using var paint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, (byte)(Math.Clamp(img.Opacity, 0, 1) * 255))
            };
            canvas.DrawBitmap(bmp, new SKRect(
                (float)(img.Rect.X * mmToPx), (float)(img.Rect.Y * mmToPx),
                (float)(img.Rect.Right * mmToPx), (float)(img.Rect.Bottom * mmToPx)), paint);
        }
    }

    private static SKTypeface LoadTypeface(string family, bool bold, bool italic)
    {
        var style = new SKFontStyle(
            bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        if (!string.IsNullOrEmpty(family) && File.Exists(family))
            return SKTypeface.FromFile(family) ?? SKTypeface.Default;
        return SKTypeface.FromFamilyName(family, style) ?? SKTypeface.Default;
    }
}
