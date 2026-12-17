using System.Globalization;
using System.Windows.Media;
using SkiaSharp;
using NumTag.Core.Document;
using NumTag.Core.Geometry;
using NumTag.Core.Rendering;
using NumTag.Core.Numbering;
using System.IO;

namespace NumTag.App.Rendering;

/// <summary>
/// SkiaSharp-рендерер бирок. Рисует векторные пути, текст и логотипы.
/// Координаты: мм, Y вниз. МАСШТАБ 1:1 при 72 DPI базовой настройки.
/// </summary>
public class SkiaTagRenderer
{
    /// <summary>DPI превью.</summary>
    public const float RenderDpi = 96f;

    private const float MmToPx = 96f / 25.4f;

    /// <summary>Рендерит один номерок в растровое превью.</summary>
    public SKBitmap RenderTag(TagTemplate template, TagData data, TagProject? project = null)
    {
        var w = (float)template.WidthMm * MmToPx + 20;
        var h = (float)template.HeightMm * MmToPx + 20;
        var bmp = new SKBitmap((int)w, (int)h);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.White);
        // Смещение бирки внутрь на 10 px отступа
        canvas.Translate(10, 10);
        DrawTagOnCanvas(canvas, template, data, project);
        return bmp;
    }

    /// <summary>Рисует бирку в координатах центра (cx, cy) с поворотом.</summary>
    public void DrawTagAt(SKCanvas canvas, TagTemplate template, TagData data, TagProject project,
        double cxMm, double cyMm, double rotationDeg)
    {
        using var _ = new SKAutoCanvasRestore(canvas);
        canvas.Translate((float)(cxMm * MmToPx), (float)(cyMm * MmToPx));
        if (Math.Abs(rotationDeg) > 0.01)
            canvas.RotateDegrees((float)rotationDeg);
        canvas.Translate(-(float)(template.WidthMm / 2 * MmToPx), -(float)(template.HeightMm / 2 * MmToPx));
        DrawTagOnCanvas(canvas, template, data, project);
    }

    public void DrawTagOnCanvas(SKCanvas canvas, TagTemplate template, TagData data, TagProject? project)
    {
        var outline = TagGeometryBuilder.BuildOutline(template);
        var hole = TagGeometryBuilder.BuildHole(template);
        var text = PlaceholderResolver.Resolve(template.Number.Template, data, template.Number);

        var cutLayer = project?.Layers.FirstOrDefault(l => l.Kind == LayerKind.Cut);
        var holeLayer = project?.Layers.FirstOrDefault(l => l.Kind == LayerKind.Hole);
        var textLayer = project?.Layers.FirstOrDefault(l => l.Kind == LayerKind.Text);

        // 1. Контур бирки
        using (var outlinePath = ToSkiaPath(outline))
        {
            var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                Color = ParseColor(cutLayer?.ColorHex, SKColors.Red)
            };
            canvas.DrawPath(outlinePath, paint);
        }

        // 2. Отверстие
        if (hole != null)
        {
            using var holePath = ToSkiaPath(hole);
            var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.5f,
                Color = ParseColor(holeLayer?.ColorHex, SKColors.Green)
            };
            canvas.DrawPath(holePath, paint);
        }

        // 3. Текст
        if (!string.IsNullOrWhiteSpace(text))
        {
            DrawText(canvas, template, text, ParseColor(textLayer?.ColorHex, SKColors.Black));
        }

        // 4. Логотип
        if (!string.IsNullOrEmpty(template.Logo.SourcePath) && File.Exists(template.Logo.SourcePath) &&
            template.Logo.Format == LogoFormat.Png)
        {
            try
            {
                using var bmp = SKBitmap.Decode(template.Logo.SourcePath);
                if (bmp != null)
                {
                    ComputeLogoRect(template, out var x, out var y);
                    var alpha = (byte)(template.Logo.Opacity * 255);
                    using var paint = new SKPaint { Color = new SKColor(255, 255, 255, alpha) };
                    canvas.DrawBitmap(bmp, new SKRect(
                        (float)(x * MmToPx), (float)(y * MmToPx),
                        (float)((x + template.Logo.WidthMm) * MmToPx),
                        (float)((y + template.Logo.HeightMm) * MmToPx)));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Logo draw error: {ex.Message}");
            }
        }
    }

    /// <summary>Прямоугольник логотипа в локальных координатах бирки.</summary>
    private LogoAnchor ComputeLogoRect(TagTemplate t, out double x, out double y)
    {
        var (lw, lh) = (t.Logo.WidthMm, t.Logo.HeightMm);
        var ox = t.Logo.OffsetXMm;
        var oy = t.Logo.OffsetYMm;
        x = t.Logo.Anchor switch
        {
            LogoAnchor.TopLeft or LogoAnchor.MiddleLeft or LogoAnchor.BottomLeft => ox,
            LogoAnchor.TopCenter or LogoAnchor.Center or LogoAnchor.BottomCenter => (t.WidthMm - lw) / 2 + ox,
            _ => t.WidthMm - lw + ox
        };
        y = t.Logo.Anchor switch
        {
            LogoAnchor.TopLeft or LogoAnchor.TopCenter or LogoAnchor.TopRight => oy,
            LogoAnchor.MiddleLeft or LogoAnchor.Center or LogoAnchor.MiddleRight => (t.HeightMm - lh) / 2 + oy,
            _ => t.HeightMm - lh + oy
        };
        return t.Logo.Anchor;
    }

    private void DrawText(SKCanvas canvas, TagTemplate template, string text, SKColor color)
    {
        var settings = template.Text;
        using var typeface = LoadTypeface(settings);
        using var font = new SKFont(typeface, (float)settings.SizeMm * MmToPx);
        var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true
        };

        var area = TagGeometryBuilder.GetTextArea(template);
        double x, y;
        switch (settings.Align)
        {
            case TextAlignment.Left:
                x = area.Left;
                break;
            case TextAlignment.Right:
                x = area.Right;
                break;
            default:
                x = area.Center.X;
                break;
        }

        var lines = text.Split('\n');
        var lineH = settings.SizeMm * settings.LineSpacing * MmToPx;
        var totalH = lineH * lines.Length;
        double startY;
        switch (settings.VAlign)
        {
            case TextVerticalAlign.Top:
                startY = area.Top;
                break;
            case TextVerticalAlign.Bottom:
                startY = area.Bottom - totalH;
                break;
            default:
                startY = area.Center.Y - totalH / 2;
                break;
        }

        var textWidth = MeasureTextWidth(text, settings) * MmToPx;
        if (settings.AutoFit && textWidth > area.Width * MmToPx)
        {
            var scale = area.Width * MmToPx / textWidth;
            font.Size = (float)(font.Size * scale);
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var lineY = startY + lineH * i + settings.SizeMm * MmToPx * 0.8;
            var lineX = settings.Align switch
            {
                TextAlignment.Left => x * MmToPx,
                TextAlignment.Right => x * MmToPx - MeasureTextWidth(lines[i], settings) * MmToPx,
                _ => x * MmToPx - MeasureTextWidth(lines[i], settings) * MmToPx / 2
            };
            canvas.DrawText(lines[i], (float)lineX, (float)(lineY * MmToPx), font, paint);
        }
    }

    private float MeasureTextWidth(string text, TextSettings settings)
    {
        // SkiaSharp 2.88: MeasureText принимает ReadOnlySpan<ushort> (UTF-16 glyphs).
        var glyphs = new ushort[text.Length];
        for (var i = 0; i < text.Length; i++) glyphs[i] = text[i];

        using var typeface = LoadTypeface(settings);
        using var font = new SKFont(typeface, (float)settings.SizeMm * MmToPx);
        using var paint = new SKPaint();
        var w = font.MeasureText(glyphs, paint);
        return w / MmToPx;
    }

    private SKTypeface LoadTypeface(TextSettings settings)
    {
        if (!string.IsNullOrEmpty(settings.FontFamily))
        {
            // Поддержка пользовательских шрифтов через путь к файлу
            if (File.Exists(settings.FontFamily))
            {
                return SKTypeface.FromFile(settings.FontFamily) ?? SKTypeface.Default;
            }
            var style = new SKFontStyle(
                settings.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                SKFontStyleWidth.Normal,
                settings.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            return SKTypeface.FromFamilyName(settings.FontFamily, style) ?? SKTypeface.Default;
        }
        return SKTypeface.Default;
    }

    private static SKPath ToSkiaPath(VectorPath path)
    {
        var sk = new SKPath();
        sk.MoveTo((float)(path.Start.X * MmToPx), (float)(path.Start.Y * MmToPx));
        foreach (var seg in path.Segments)
        {
            if (seg.IsLine)
            {
                sk.LineTo((float)(seg.P2.X * MmToPx), (float)(seg.P2.Y * MmToPx));
            }
            else
            {
                sk.CubicTo(
                    (float)(seg.C1!.Value.X * MmToPx), (float)(seg.C1.Value.Y * MmToPx),
                    (float)(seg.C2!.Value.X * MmToPx), (float)(seg.C2.Value.Y * MmToPx),
                    (float)(seg.P2.X * MmToPx), (float)(seg.P2.Y * MmToPx));
            }
        }
        if (path.IsClosed)
            sk.Close();
        return sk;
    }

    private static SKColor ParseColor(string? hex, SKColor fallback)
    {
        if (string.IsNullOrEmpty(hex)) return fallback;
        return SKColor.TryParse(hex, out var c) ? c : fallback;
    }
}
