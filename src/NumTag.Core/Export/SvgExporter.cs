using System.Text;
using System.Xml;
using NumTag.Core.Document;
using NumTag.Core.Geometry;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в SVG. Мм -> SVG user units, Y направлен вниз (как в SVG).
/// Весь текст переводится в кривые, растровые логотипы трассируются в векторные
/// контуры. В итоговом файле нет ни &lt;image&gt;, ни &lt;text&gt;: шрифты и
/// логотипы являются векторными и не зависят от установленных шрифтов.
/// </summary>
public class SvgExporter
{
    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        var pageCount = Math.Max(1, pages.Count);
        var documentHeightMm = sheetHeightMm * pageCount;
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine($"<svg version=\"1.1\" xmlns=\"http://www.w3.org/2000/svg\" width=\"{Fmt(sheetWidthMm)}mm\" height=\"{Fmt(documentHeightMm)}mm\" " +
                      $"viewBox=\"0 0 {Fmt(sheetWidthMm)} {Fmt(documentHeightMm)}\">");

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

            // Растровые логотипы превращаются в векторные цветовые слои (path).
            var logoIndex = 0;
            foreach (var img in page.Images)
            {
                var shapes = RasterVectorizer.Trace(img);
                if (shapes.Count == 0) continue;
                logoIndex++;
                var opacityAttr = Math.Abs(img.Opacity - 1.0) > 0.001 ? $" opacity=\"{Fmt(img.Opacity)}\"" : "";
                sb.AppendLine($"    <g id=\"page-{i + 1}-logo-{logoIndex}\" data-layer=\"{Escape(img.LayerName)}\"{opacityAttr}>");
                foreach (var shape in shapes)
                    sb.AppendLine($"      <path d=\"{shape.PathData}\" fill=\"{Escape(shape.ColorHex)}\" fill-rule=\"evenodd\"/>");
                sb.AppendLine("    </g>");
            }

            // Текст: каждый глиф — заполненный контур; декорации — векторные линии.
            var textIndex = 0;
            foreach (var t in page.Texts)
            {
                using var outline = SkiaOutlineBuilder.BuildTextOutline(t);
                if (outline is null) continue;
                textIndex++;
                var transform = $"translate({Fmt(t.Position.X)} {Fmt(t.Position.Y)})";
                if (Math.Abs(t.RotationDeg) > 0.001)
                    transform += $" rotate({Fmt(t.RotationDeg)})";
                sb.AppendLine($"    <g id=\"page-{i + 1}-text-{textIndex}\" data-layer=\"{Escape(t.LayerName)}\" transform=\"{transform}\">");
                foreach (var fillPath in outline.FillPaths)
                {
                    var data = SkiaOutlineBuilder.ToPathData(fillPath);
                    if (data.Length == 0) continue;
                    sb.AppendLine($"      <path d=\"{data}\" fill=\"{Escape(t.ColorHex)}\" fill-rule=\"nonzero\"/>");
                }
                if (outline.DecorationLines.Count > 0)
                {
                    var lines = new StringBuilder();
                    foreach (var line in outline.DecorationLines)
                        lines.Append($"M {Fmt(line.X1)} {Fmt(line.Y1)} L {Fmt(line.X2)} {Fmt(line.Y2)} ");
                    sb.AppendLine($"      <path d=\"{lines.ToString().Trim()}\" fill=\"none\" stroke=\"{Escape(t.ColorHex)}\" " +
                                  $"stroke-width=\"{Fmt(outline.DecorationWidth)}\" stroke-linecap=\"butt\"/>");
                }
                sb.AppendLine("    </g>");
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
        sb.Append($"\" stroke=\"{Escape(p.LayerColorHex)}\" fill=\"none\" stroke-width=\"0.25\" />");
        return sb.ToString();
    }

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static string Escape(string? s) => (s ?? string.Empty)
        .Replace("&", "&amp;")
        .Replace("<", "&lt;")
        .Replace(">", "&gt;")
        .Replace("\"", "&quot;");
}
