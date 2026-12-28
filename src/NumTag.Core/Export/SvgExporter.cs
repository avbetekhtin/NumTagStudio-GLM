using System.Text;
using System.Xml;
using NumTag.Core.Document;
using NumTag.Core.Geometry;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в SVG. Мм -> SVG user units, Y направлен вниз (как в SVG).
/// Слои — отдельные группы с исходными именами; текст и логотипы поворачиваются
/// вместе с биркой. Пользовательские шрифты встраиваются как @font-face.
/// </summary>
public class SvgExporter
{
    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        var pageCount = Math.Max(1, pages.Count);
        var documentHeightMm = sheetHeightMm * pageCount;
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine($"<svg version=\"1.1\" xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{Fmt(sheetWidthMm)}mm\" height=\"{Fmt(documentHeightMm)}mm\" " +
                      $"viewBox=\"0 0 {Fmt(sheetWidthMm)} {Fmt(documentHeightMm)}\">");

        var embeddedFonts = pages.SelectMany(page => page.Texts)
            .Select(text => text.FontFamily)
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((fontPath, index) => new { Path = fontPath, Family = $"NumTagFont{index}" })
            .ToList();
        if (embeddedFonts.Count > 0)
        {
            sb.AppendLine("  <defs><style>");
            foreach (var font in embeddedFonts)
            {
                var mime = Path.GetExtension(font.Path).Equals(".otf", StringComparison.OrdinalIgnoreCase) ? "font/otf" : "font/ttf";
                var format = mime == "font/otf" ? "opentype" : "truetype";
                var base64 = Convert.ToBase64String(File.ReadAllBytes(font.Path));
                sb.AppendLine($"    @font-face {{ font-family: '{font.Family}'; font-style: normal; font-weight: 100 900; src: url(data:{mime};base64,{base64}) format('{format}'); }}");
            }
            sb.AppendLine("  </style></defs>");
        }

        for (var i = 0; i < pages.Count; i++)
        {
            if (i > 0)
                sb.AppendLine($"  <!-- Лист {i + 1} -->");

            var page = pages[i];
            var pageOffsetY = i * sheetHeightMm;
            sb.AppendLine($"  <g id=\"page-{i + 1}\" data-page=\"{i + 1}\" transform=\"translate(0 {Fmt(pageOffsetY)})\">");

            var layerIndex = 0;
            foreach (var group in page.Paths.GroupBy(p => p.LayerName))
            {
                layerIndex++;
                sb.AppendLine($"    <g id=\"page-{i + 1}-layer-{layerIndex}\" data-layer=\"{Escape(group.Key)}\">");
                foreach (var p in group)
                {
                    sb.Append("      ");
                    sb.AppendLine(BuildPath(p));
                }
                sb.AppendLine("    </g>");
            }

            // Логотипы: нормализованный PNG (Corel-совместимый) либо исходный растр/SVG.
            // Логотип выводится до текста, чтобы номер оставался читаемым.
            foreach (var img in page.Images)
            {
                var href = BuildImageHref(img);
                if (href is null) continue;

                var cx = img.Rect.X + img.Rect.Width / 2;
                var cy = img.Rect.Y + img.Rect.Height / 2;
                var opacityAttr = Math.Abs(img.Opacity - 1.0) > 0.001 ? $" opacity=\"{Fmt(img.Opacity)}\"" : "";
                var rotateAttr = Math.Abs(img.RotationDeg) > 0.001
                    ? $" transform=\"rotate({Fmt(img.RotationDeg)} {Fmt(cx)} {Fmt(cy)})\""
                    : "";
                sb.AppendLine($"    <image x=\"{Fmt(cx - img.Rect.Width / 2)}\" y=\"{Fmt(cy - img.Rect.Height / 2)}\" " +
                              $"width=\"{Fmt(img.Rect.Width)}\" height=\"{Fmt(img.Rect.Height)}\"{opacityAttr}{rotateAttr} " +
                              $"data-layer=\"{Escape(img.LayerName)}\" xlink:href=\"{href}\" preserveAspectRatio=\"xMidYMid meet\"/>");
            }

            // Текст выводится поверх логотипа. Поворот согласован с контуром и предпросмотром.
            foreach (var t in page.Texts)
            {
                var anchor = t.Align switch
                {
                    TextAlignment.Left => "start",
                    TextAlignment.Right => "end",
                    _ => "middle"
                };
                var boldAttr = t.Bold ? " font-weight=\"bold\"" : "";
                var italicAttr = t.Italic ? " font-style=\"italic\"" : "";
                var fontFamily = embeddedFonts.FirstOrDefault(font =>
                    string.Equals(font.Path, t.FontFamily, StringComparison.OrdinalIgnoreCase))?.Family;
                if (fontFamily is null)
                {
                    fontFamily = !string.IsNullOrWhiteSpace(t.FontFamily) && File.Exists(t.FontFamily)
                        ? t.FontFamily
                        : IsPathLike(t.FontFamily) ? "Arial, sans-serif" : t.FontFamily;
                }
                var decorations = new List<string>();
                if (t.Underline) decorations.Add("underline");
                if (t.StrikeThrough) decorations.Add("line-through");
                var decorationAttr = decorations.Count > 0 ? $" text-decoration=\"{string.Join(' ', decorations)}\"" : "";
                var letterSpacingAttr = Math.Abs(t.LetterSpacingMm) > 0.0001
                    ? $" letter-spacing=\"{Fmt(t.LetterSpacingMm)}\""
                    : "";
                var rotateAttr = Math.Abs(t.RotationDeg) > 0.001
                    ? $" transform=\"rotate({Fmt(t.RotationDeg)} {Fmt(t.Position.X)} {Fmt(t.Position.Y)})\""
                    : "";
                sb.AppendLine($"    <text x=\"{Fmt(t.Position.X)}\" y=\"{Fmt(t.Position.Y)}\" " +
                              $"font-size=\"{Fmt(t.SizeMm)}\" font-family=\"{Escape(fontFamily)}\"{boldAttr}{italicAttr} " +
                              $"text-anchor=\"{anchor}\" fill=\"{Escape(t.ColorHex)}\"{letterSpacingAttr}{decorationAttr}{rotateAttr} " +
                              $"data-layer=\"{Escape(t.LayerName)}\">{Escape(t.Content)}</text>");
            }

            sb.AppendLine("  </g>");
        }

        sb.AppendLine("</svg>");
        var svgText = sb.ToString();
        try
        {
            using var reader = XmlReader.Create(new StringReader(svgText), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            while (reader.Read()) { }
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"Сформирован некорректный SVG: строка {ex.LineNumber}, позиция {ex.LinePosition}.", ex);
        }

        File.WriteAllText(path, svgText, new UTF8Encoding(false));
    }

    private static string? BuildImageHref(ExportImage img)
    {
        if (!string.IsNullOrEmpty(img.NormalizedPngBase64))
            return $"data:image/png;base64,{img.NormalizedPngBase64}";

        byte[]? bytes = null;
        if (!string.IsNullOrEmpty(img.EmbeddedDataBase64))
            bytes = Convert.FromBase64String(img.EmbeddedDataBase64);
        else if (!string.IsNullOrEmpty(img.SourcePath) && File.Exists(img.SourcePath))
            bytes = File.ReadAllBytes(img.SourcePath);

        var sourcePath = img.SourcePath ?? string.Empty;
        if (bytes is not null && bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
        if (bytes is not null && bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return $"data:image/jpeg;base64,{Convert.ToBase64String(bytes)}";

        // SVG без нормализации в PNG не встраиваем: старые CorelDRAW такой <image>
        // молча отбрасывают. Уровень приложения всегда передаёт NormalizedPngBase64.
        return null;
    }

    private static string BuildPath(ExportPath p)
    {
        var sb = new StringBuilder();
        sb.Append($"<path d=\"M {Fmt(p.Path.Start.X)} {Fmt(p.Path.Start.Y)} ");
        foreach (var seg in p.Path.Segments)
        {
            if (seg.IsLine)
            {
                sb.Append($"L {Fmt(seg.P2.X)} {Fmt(seg.P2.Y)} ");
            }
            else
            {
                sb.Append($"C {Fmt(seg.C1!.Value.X)} {Fmt(seg.C1.Value.Y)} {Fmt(seg.C2!.Value.X)} {Fmt(seg.C2.Value.Y)} {Fmt(seg.P2.X)} {Fmt(seg.P2.Y)} ");
            }
        }

        if (p.Path.IsClosed) sb.Append("Z ");
        sb.Append($"\" stroke=\"{Escape(p.LayerColorHex)}\" fill=\"none\" stroke-width=\"0.25\" />");
        return sb.ToString();
    }

    private static bool IsPathLike(string value)
        => !string.IsNullOrWhiteSpace(value) &&
           (value.Contains('\\') || value.Contains('/') || value.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
            value.EndsWith(".otf", StringComparison.OrdinalIgnoreCase));

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static string Escape(string? s) => (s ?? string.Empty)
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;");
}
