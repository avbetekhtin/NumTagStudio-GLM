using SkiaSharp;
using NumTag.Core.Document;
using NumTag.Core.Geometry;
using NumTag.Core.Numbering;
using System.IO;
using Svg.Skia;
using NumTag.App.Services;

namespace NumTag.App.Rendering;

/// <summary>
/// SkiaSharp-рендерер бирок. Все координаты — в мм: превью листа задаёт canvas.Scale(px/мм)
/// один раз, рендерер работает целиком в миллиметрах. Слои, их цвета и видимость
/// берутся из проекта, поэтому предпросмотр совпадает с экспортом.
/// </summary>
public class SkiaTagRenderer
{
    private const float MmToPx = 96f / 25.4f;

    /// <summary>Рендерит один номерок в растровое превью (px = 96 DPI).</summary>
    public SKBitmap RenderTag(TagTemplate template, TagData data, TagProject? project = null)
    {
        var w = (float)template.WidthMm * MmToPx + 20;
        var h = (float)template.HeightMm * MmToPx + 20;
        var bmp = new SKBitmap((int)w, (int)h);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.White);
        canvas.Translate(10, 10);
        canvas.Scale(MmToPx);
        DrawTagOnCanvas(canvas, template, data, project);
        return bmp;
    }

    /// <summary>
    /// Рисует бирку в координатах листа (ММ!). Canvas должен быть
    /// предварительно отмасштабирован (px/мм) вызывающим кодом.
    /// </summary>
    public void DrawTagAt(SKCanvas canvas, TagTemplate template, TagData data, TagProject project,
        double cxMm, double cyMm, double rotationDeg)
    {
        using var _ = new SKAutoCanvasRestore(canvas);
        canvas.Translate((float)cxMm, (float)cyMm);
        if (Math.Abs(rotationDeg) > 0.01)
            canvas.RotateDegrees((float)rotationDeg);
        canvas.Translate(-(float)(template.WidthMm / 2), -(float)(template.HeightMm / 2));
        DrawTagOnCanvas(canvas, template, data, project);
    }

    public void DrawTagOnCanvas(SKCanvas canvas, TagTemplate template, TagData data, TagProject? project)
    {
        var outline = TagGeometryBuilder.BuildOutline(template);
        var hole = TagGeometryBuilder.BuildHole(template);
        var text = PlaceholderResolver.Resolve(template.Number.Template, data, template.Number);

        var cutLayer = ResolveLayer(project, template.CutLayerIndex, LayerKind.Cut);
        var holeLayer = ResolveLayer(project, template.HoleLayerIndex, LayerKind.Hole);
        var logoLayer = ResolveLayer(project, template.Logo.LayerIndex, LayerKind.Logo);
        var textLayer = ResolveLayer(project, template.TextLayerIndex, LayerKind.Text);

        // 1. Контур бирки
        if (IsVisible(cutLayer))
        {
            using var outlinePath = ToSkiaPath(outline);
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0.25f,
                Color = ParseColor(cutLayer?.ColorHex, SKColors.Red),
                IsAntialias = true
            };
            canvas.DrawPath(outlinePath, paint);
        }

        // 2. Отверстие
        if (hole is not null && IsVisible(holeLayer))
        {
            using var holePath = ToSkiaPath(hole);
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 0.25f,
                Color = ParseColor(holeLayer?.ColorHex, SKColors.Red),
                IsAntialias = true
            };
            canvas.DrawPath(holePath, paint);
        }

        // Логотип рисуется до номера, чтобы номер оставался читаемым.
        var hasLogo = !string.IsNullOrEmpty(template.Logo.SourcePath) ||
                      !string.IsNullOrEmpty(template.Logo.EmbeddedDataBase64);
        if (hasLogo && IsVisible(logoLayer))
        {
            try
            {
                using var logoStream = GetLogoStream(template.Logo);
                using var bmp = template.Logo.Format == LogoFormat.Svg
                    ? DecodeSvg(logoStream)
                    : SKBitmap.Decode(logoStream);
                if (bmp is not null)
                {
                    ComputeLogoRect(template, out var x, out var y);
                    using var paint = new SKPaint
                    {
                        IsAntialias = true,
                        FilterQuality = SKFilterQuality.High,
                        Color = new SKColor(255, 255, 255, (byte)Math.Clamp(template.Logo.Opacity * 255, 0, 255))
                    };
                    canvas.DrawBitmap(bmp, new SKRect(
                        (float)x, (float)y,
                        (float)(x + template.Logo.WidthMm),
                        (float)(y + template.Logo.HeightMm)), paint);
                }
                else
                    AppLogger.Warn($"Logo decode returned no image: {template.Logo.SourcePath}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Logo draw error: {ex.Message}");
            }
        }

        // Номер остаётся поверх логотипа.
        if (!string.IsNullOrWhiteSpace(text) && IsVisible(textLayer))
            DrawText(canvas, template, text, ParseColor(textLayer?.ColorHex, SKColors.Black));
    }

    private static TagLayer? ResolveLayer(TagProject? project, int index, LayerKind kind)
    {
        if (project?.Layers is null) return null;
        if (index >= 0 && index < project.Layers.Count && project.Layers[index] is not null)
            return project.Layers[index];
        return project.Layers.FirstOrDefault(l => l.Kind == kind);
    }

    private static bool IsVisible(TagLayer? layer) => layer?.IsVisible ?? true;

    private static Stream GetLogoStream(LogoSettings logo)
    {
        if (!string.IsNullOrEmpty(logo.EmbeddedDataBase64))
            return new MemoryStream(Convert.FromBase64String(logo.EmbeddedDataBase64), writable: false);
        if (!string.IsNullOrEmpty(logo.SourcePath) && File.Exists(logo.SourcePath))
            return File.OpenRead(logo.SourcePath);
        throw new FileNotFoundException("Логотип не найден.", logo.SourcePath);
    }

    private static SKBitmap? DecodeSvg(Stream stream)
    {
        using var svg = new SKSvg();
        svg.Load(stream);
        if (svg.Picture is null)
            return null;

        var bounds = svg.Picture.CullRect;
        var width = Math.Max(1, (int)Math.Ceiling(bounds.Width));
        var height = Math.Max(1, (int)Math.Ceiling(bounds.Height));
        var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(svg.Picture);
        return bitmap;
    }

    /// <summary>Прямоугольник логотипа в локальных координатах бирки (мм).</summary>
    private static void ComputeLogoRect(TagTemplate t, out double x, out double y)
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
    }

    private void DrawText(SKCanvas canvas, TagTemplate template, string text, SKColor color)
    {
        var settings = template.Text;
        using var typeface = SkiaTextHelper.LoadTypeface(settings);
        using var font = new SKFont(typeface, (float)Math.Max(0.01, settings.SizeMm));
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true
        };

        var area = TagGeometryBuilder.GetTextArea(template);
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var letterSpacing = (float)settings.LetterSpacing;
        var textWidth = lines.Length == 0 ? 0 : lines.Max(line => SkiaTextHelper.MeasureTextWidth(line, font, paint, letterSpacing));
        if (settings.AutoFit && textWidth > area.Width && textWidth > 0)
        {
            var scaleFactor = area.Width / textWidth;
            font.Size *= (float)scaleFactor;
        }

        var lineH = font.Size * (float)Math.Max(0.01, settings.LineSpacing);
        var totalHeight = lineH * lines.Length;
        var metrics = font.Metrics;
        double startY = settings.VAlign switch
        {
            TextVerticalAlign.Top => area.Top,
            TextVerticalAlign.Bottom => area.Bottom - totalHeight,
            _ => area.Center.Y - totalHeight / 2
        };

        for (var i = 0; i < lines.Length; i++)
        {
            var lineY = startY + lineH * i - metrics.Ascent;
            var lineWidth = SkiaTextHelper.MeasureTextWidth(lines[i], font, paint, letterSpacing);
            var lineX = settings.Align switch
            {
                TextAlignment.Left => area.Left,
                TextAlignment.Right => area.Left + area.Width - lineWidth,
                _ => area.Center.X - lineWidth / 2
            };
            SkiaTextHelper.DrawTextLine(canvas, lines[i], (float)lineX, (float)lineY, font, paint,
                letterSpacing, settings.Underline, settings.StrikeThrough);
        }
    }

    private static SKPath ToSkiaPath(VectorPath path)
    {
        var sk = new SKPath();
        sk.MoveTo((float)path.Start.X, (float)path.Start.Y);
        foreach (var seg in path.Segments)
        {
            if (seg.IsLine)
            {
                sk.LineTo((float)seg.P2.X, (float)seg.P2.Y);
            }
            else
            {
                sk.CubicTo(
                    (float)seg.C1!.Value.X, (float)seg.C1.Value.Y,
                    (float)seg.C2!.Value.X, (float)seg.C2.Value.Y,
                    (float)seg.P2.X, (float)seg.P2.Y);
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
