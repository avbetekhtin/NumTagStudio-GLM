using System.IO;
using NumTag.App.Services;
using NumTag.Core.Document;
using SkiaSharp;

namespace NumTag.App.Export;

/// <summary>
/// Результат нормализации логотипа: Corel-совместимый PNG в base64
/// либо причина, по которой нормализация не удалась (для статуса экспорта).
/// </summary>
public sealed class LogoNormalizationResult
{
    public string? PngBase64 { get; init; }
    public string? Warning { get; init; }
}

/// <summary>
/// Приводит логотип любого поддерживаемого формата к Corel-совместимому PNG:
/// SVG растеризуется через Svg.Skia, прочие растры декодируются SkiaSharp,
/// слишком крупный растр ужмается до печатного разрешения. PNG приемлемого
/// размера проходит насквозь без перекодирования.
/// </summary>
public static class LogoNormalizer
{
    /// <summary>Пикселей на мм при 600 dpi.</summary>
    private const double PixelsPerMm = 600.0 / 25.4;

    /// <summary>Потолок пикселей по длинной стороне итогового PNG.</summary>
    private const int MaxPixels = 4000;

    /// <summary>Потолок размера PNG: крупнее старые Corel молча отбрасывают image (байт).</summary>
    private const long MaxPngBytes = 3_000_000;

    public static LogoNormalizationResult Normalize(LogoSettings logo)
    {
        var (sourceBytes, warning) = GetSourceBytes(logo);
        if (sourceBytes is null)
            return new LogoNormalizationResult { Warning = warning ?? "Файл логотипа не найден." };

        var isSvg = logo.Format == LogoFormat.Svg
                    || Path.GetExtension(logo.SourcePath ?? string.Empty).Equals(".svg", StringComparison.OrdinalIgnoreCase);

        // Приемлемый PNG идёт насквозь: перекодирование только добавило бы размытия.
        if (!isSvg && HasPngSignature(sourceBytes) && sourceBytes.Length <= MaxPngBytes)
            return new LogoNormalizationResult { PngBase64 = Convert.ToBase64String(sourceBytes) };

        try
        {
            using var bitmap = isSvg ? DecodeSvg(sourceBytes) : SKBitmap.Decode(sourceBytes);
            if (bitmap is null)
                return new LogoNormalizationResult
                {
                    Warning = isSvg
                        ? "SVG-логотип не разобран: откройте файл в браузере и пересохраните."
                        : "Логотип не декодирован: пересохраните его в PNG."
                };

            var png = EncodeWithinLimits(bitmap, logo.WidthMm, logo.HeightMm);
            if (png is null)
                return new LogoNormalizationResult { Warning = "Логотип не вписался в лимиты встраивания (снизьте разрешение файла)." };

            return new LogoNormalizationResult { PngBase64 = Convert.ToBase64String(png) };
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Logo normalize: " + ex.Message);
            return new LogoNormalizationResult { Warning = "Ошибка обработки логотипа: " + ex.Message };
        }
    }

    private static (byte[]?, string?) GetSourceBytes(LogoSettings logo)
    {
        if (!string.IsNullOrEmpty(logo.EmbeddedDataBase64))
            return (Convert.FromBase64String(logo.EmbeddedDataBase64), null);
        if (!string.IsNullOrEmpty(logo.SourcePath) && File.Exists(logo.SourcePath))
            return (File.ReadAllBytes(logo.SourcePath), null);
        return (null, "Файл логотипа не найден.");
    }

    private static bool HasPngSignature(byte[] bytes)
        => bytes.Length > 8
           && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
           && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;

    private static SKBitmap? DecodeSvg(byte[] svgBytes)
    {
        using var stream = new MemoryStream(svgBytes, writable: false);
        using var svg = new Svg.Skia.SKSvg();
        svg.Load(stream);
        if (svg.Picture is null)
            return null;

        var bounds = svg.Picture.CullRect;
        var scale = Math.Min(1f, MaxPixels / Math.Max(bounds.Width, bounds.Height));
        var width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        var height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface is null)
            return null;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.Scale(scale);
        canvas.DrawPicture(svg.Picture);

        using var snapshot = surface.Snapshot();
        return SKBitmap.FromImage(snapshot);
    }

    /// <summary>
    /// Растеризация с целевым разрешением 600 dpi по размеру логотипа в мм,
    /// с понижением разрешения при превышении лимитов.
    /// </summary>
    private static byte[]? EncodeWithinLimits(SKBitmap source, double widthMm, double heightMm)
    {
        var targetW = (int)Math.Round(Math.Max(source.Width, widthMm * PixelsPerMm));
        var targetH = (int)Math.Round(Math.Max(source.Height, heightMm * PixelsPerMm));

        var longSide = Math.Max(targetW, targetH);
        if (longSide > MaxPixels)
        {
            var k = (double)MaxPixels / longSide;
            targetW = Math.Max(1, (int)(targetW * k));
            targetH = Math.Max(1, (int)(targetH * k));
        }

        // До трёх итераций: 100% -> 70% -> 49% достаточно, чтобы уложиться в потолок.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var png = EncodeScaled(source, targetW, targetH);
            if (png is null)
                return null;
            if (png.Length <= MaxPngBytes)
                return png;

            targetW = Math.Max(1, (int)(targetW * 0.7));
            targetH = Math.Max(1, (int)(targetH * 0.7));
        }

        return null;
    }

    private static byte[]? EncodeScaled(SKBitmap source, int width, int height)
    {
        using var scaled = new SKBitmap(width, height);
        using var canvas = new SKCanvas(scaled);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
        canvas.DrawBitmap(source, new SKRect(0, 0, width, height), paint);

        using var image = SKImage.FromBitmap(scaled);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }
}
