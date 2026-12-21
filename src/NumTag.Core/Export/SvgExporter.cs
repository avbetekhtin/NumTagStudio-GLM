using System.Text;
using System.Xml;using NumTag.Core.Document;
using NumTag.Core.Geometry;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в SVG. Мм -> SVG user units, Y инвертируется (SVG Y вниз).
/// Слои — отдельные <g> с именами (совместимо с Illustrator/Inkscape).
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
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((path, index) => new { Path = path, Family = $"NumTagFont{index}" })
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
            foreach (var group in page.Paths.GroupBy(p => p.LayerName))
            {
                sb.AppendLine($"    <g id=\"page-{i + 1}-{Escape(group.Key)}\" data-layer=\"{Escape(group.Key)}\">");
                foreach (var p in group)
                {
                    sb.Append("      ");
                    sb.AppendLine(BuildPath(p));
                }
                sb.AppendLine("    </g>");
            }

            // Логотипы: всегда Corel-совместимый PNG в data-URI (SVG/WebP/крупные растры
            // нормализуются на уровне App). xlink:href обязателен: парсер SVG в CorelDRAW
            // не читает SVG 2.0 href без xlink-пространства.
            foreach (var img in page.Images)
            {
                var pngBase64 = img.NormalizedPngBase64;
                if (pngBase64 is null)
                {
                    var sourcePath = img.SourcePath ?? string.Empty;
                    var isRasterPng = img.Format != LogoFormat.Svg
                        && !Path.GetExtension(sourcePath).Equals(".svg", StringComparison.OrdinalIgnoreCase);
                    var embeddedBytes = string.IsNullOrEmpty(img.EmbeddedDataBase64) ? null : Convert.FromBase64String(img.EmbeddedDataBase64);

                    pngBase64 = isRasterPng
                        ? Convert.ToBase64String(embeddedBytes ?? (File.Exists(sourcePath) ? File.ReadAllBytes(sourcePath) : Array.Empty<byte>()))
                        : null;
                }

                if (string.IsNullOrEmpty(pngBase64))
                    continue; // SVG/WebP-исходник без нормализации в SVG не пишем: Corel его не читает

                var opacityAttr = Math.Abs(img.Opacity - 1.0) > 0.001 ? $" opacity=\"{Fmt(img.Opacity)}\"" : "";
                var dataUri = $"data:image/png;base64,{pngBase64}";
                sb.AppendLine($"    <image x=\"{Fmt(img.Rect.X)}\" y=\"{Fmt(img.Rect.Y)}\" width=\"{Fmt(img.Rect.Width)}\" height=\"{Fmt(img.Rect.Height)}\"{opacityAttr} data-layer=\"{Escape(img.LayerName)}\" xlink:href=\"{dataUri}\" preserveAspectRatio=\"xMidYMid meet\"/>");
            }

            // Текст выводится поверх логотипа.
            foreach (var t in page.Texts)
            {
                var anchor = t.Align switch
                {
                    NumTag.Core.Document.TextAlignment.Left => "start",
                    NumTag.Core.Document.TextAlignment.Right => "end",
                    _ => "middle"
                };
                var boldAttr = t.Bold ? " font-weight=\"bold\"" : "";
                var italicAttr = t.Italic ? " font-style=\"italic\"" : "";
                var fontFamily = embeddedFonts.FirstOrDefault(font => string.Equals(font.Path, t.FontFamily, StringComparison.OrdinalIgnoreCase))?.Family ?? t.FontFamily;
                sb.AppendLine($"    <text x=\"{Fmt(t.Position.X)}\" y=\"{Fmt(t.Position.Y)}\" " +
                              $"font-size=\"{Fmt(t.SizeMm)}\" font-family=\"{Escape(fontFamily)}\"{boldAttr}{italicAttr} " +
                              $"text-anchor=\"{anchor}\" fill=\"{t.ColorHex}\" data-layer=\"{Escape(t.LayerName)}\">{Escape(t.Content)}</text>");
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
        sb.Append($"\" stroke=\"{p.LayerColorHex}\" fill=\"none\" stroke-width=\"0.25\" />");
        return sb.ToString();
    }

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static string Escape(string s) => s
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;");

}
