using System.IO;
using NumTag.Core.Document;
using NumTag.Core.Rendering;
using SkiaSharp;

namespace NumTag.App.Rendering;

/// <summary>
/// Общие операции с текстом для предпросмотра и PDF-экспорта. Благодаря этому
/// ширина строки, межбуквенный интервал и отрисовка совпадают в обоих путях.
/// </summary>
internal static class SkiaTextHelper
{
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

    public static SKTypeface LoadTypeface(TextSettings settings)
        => LoadTypeface(settings.FontFamily, settings.Bold, settings.Italic);

    public static ushort[] GetGlyphs(SKFont font, string text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<ushort>();
        var glyphCount = font.CountGlyphs(text);
        if (glyphCount <= 0) return Array.Empty<ushort>();
        var glyphs = new ushort[glyphCount];
        font.GetGlyphs(text, glyphs);
        return glyphs;
    }

    public static float MeasureGlyph(SKFont font, SKPaint paint, ushort glyph)
    {
        Span<ushort> oneGlyph = stackalloc ushort[1];
        oneGlyph[0] = glyph;
        return font.MeasureText(oneGlyph, paint);
    }

    public static float MeasureTextWidth(string text, SKFont font, SKPaint paint, float letterSpacing)
    {
        var glyphs = GetGlyphs(font, text);
        if (glyphs.Length == 0) return 0;
        var width = font.MeasureText(glyphs, paint) + (glyphs.Length - 1) * letterSpacing;
        return Math.Max(0, width);
    }

    public static float MeasureTextWidth(string text, TextSettings settings, float fontSizeMm)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        using var typeface = LoadTypeface(settings);
        using var font = new SKFont(typeface, Math.Max(0.01f, fontSizeMm));
        using var paint = new SKPaint { IsAntialias = true };
        return MeasureTextWidth(text, font, paint, (float)settings.LetterSpacing);
    }

    public static void DrawTextLine(SKCanvas canvas, string text, float x, float baselineY, SKFont font,
        SKPaint paint, float letterSpacing, bool underline, bool strikeThrough)
    {
        if (string.IsNullOrEmpty(text)) return;

        if (Math.Abs(letterSpacing) < 0.0001f)
        {
            canvas.DrawText(text, x, baselineY, font, paint);
            DrawDecoration(canvas, x, baselineY, MeasureTextWidth(text, font, paint, 0), font.Size, paint,
                underline, strikeThrough);
            return;
        }

        var glyphs = GetGlyphs(font, text);
        if (glyphs.Length == 0) return;
        var positions = new SKPoint[glyphs.Length];
        var currentX = x;
        for (var index = 0; index < glyphs.Length; index++)
        {
            positions[index] = new SKPoint(currentX, baselineY);
            currentX += MeasureGlyph(font, paint, glyphs[index]);
            if (index + 1 < glyphs.Length) currentX += letterSpacing;
        }

        using var builder = new SKTextBlobBuilder();
        builder.AddPositionedRun(glyphs, font, positions);
        using var blob = builder.Build();
        if (blob is not null) canvas.DrawText(blob, 0, 0, paint);
        var width = MeasureTextWidth(text, font, paint, letterSpacing);
        DrawDecoration(canvas, x, baselineY, width, font.Size, paint, underline, strikeThrough);
    }

    public static void DrawDecoration(SKCanvas canvas, float x, float baseline, float width, float size,
        SKPaint source, bool underline, bool strikeThrough)
    {
        if ((!underline && !strikeThrough) || width <= 0) return;
        using var decoration = new SKPaint
        {
            Color = source.Color,
            IsAntialias = true,
            StrokeWidth = Math.Max(0.1f, size * 0.08f),
            Style = SKPaintStyle.Stroke
        };
        if (underline)
            canvas.DrawLine(x, baseline + size * 0.12f, x + width, baseline + size * 0.12f, decoration);
        if (strikeThrough)
            canvas.DrawLine(x, baseline - size * 0.35f, x + width, baseline - size * 0.35f, decoration);
    }
}

/// <summary>Skia-измеритель текста с теми же метриками, что использует предпросмотр.</summary>
public sealed class SkiaTextMeasurer : ITextMeasurer
{
    public MeasuredText Measure(string text, TextSettings settings, double fontSizeMm)
    {
        var size = (float)Math.Max(0.01, fontSizeMm);
        using var typeface = SkiaTextHelper.LoadTypeface(settings);
        using var font = new SKFont(typeface, size);
        using var paint = new SKPaint { IsAntialias = true };
        var width = SkiaTextHelper.MeasureTextWidth(text ?? string.Empty, font, paint, (float)settings.LetterSpacing);
        var ascent = -font.Metrics.Ascent;
        return new MeasuredText { WidthMm = width, AscentMm = ascent };
    }
}
