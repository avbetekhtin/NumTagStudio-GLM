using System.Text;
using NumTag.Core.Geometry;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в EPS (Encapsulated PostScript).
/// Текст — живой PostScript-текст с /FontName findfont, кириллица — через встроение не требуется,
/// однобайтовая кодировка — для совместимости переводим текст в кривые на уровне рисования
/// в AI/PDF; в EPS оставляем текстовое поле (Level 1 совместимо).
/// </summary>
public class EpsExporter
{
    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        var sb = new StringBuilder();
        var boundPs = Math.Max(sheetHeightMm * 72.0 / 25.4, 1);
        var boundPtX = sheetWidthMm * 72.0 / 25.4;
        var boundPtY = boundPs;

        sb.AppendLine("%!PS-Adobe-3.0 EPSF-3.0");
        sb.AppendLine("%%Creator: NumTag Studio");
        sb.AppendLine($"%%BoundingBox: 0 0 {(int)Math.Ceiling(boundPtX)} {(int)Math.Ceiling(boundPtY)}");
        sb.AppendLine("%%LanguageLevel: 2");
        sb.AppendLine("%%EndComments");
        sb.AppendLine("%%BeginProlog");
        sb.AppendLine("/m {moveto} bind def");
        sb.AppendLine("/l {lineto} bind def");
        sb.AppendLine("/c {curveto} bind def");
        sb.AppendLine("/S {stroke} bind def");
        sb.AppendLine("%%EndProlog");

        foreach (var page in pages)
        {
            foreach (var p in page.Paths.GroupBy(x => x.LayerName))
            {
                sb.AppendLine($"% layer: {p.Key}");
                foreach (var item in p)
                {
                    EmitPath(sb, item);
                }
            }

            // Текст
            foreach (var t in page.Texts)
            {
                var pt = MmToPt(t.Position);
                sb.AppendLine($"gsave {Escape(t.Content)} {Fmt(t.SizeMm * 72.0 / 25.4)} /{FontPsName(t.FontFamily)} findfont exch scalefont setfont {Fmt(pt.X)} {Fmt(boundPtY - pt.Y)} moveto show grestore");
            }
        }

        sb.AppendLine("showpage");
        sb.AppendLine("%%EOF");
        File.WriteAllText(path, sb.ToString(), new EncodingHelper());
    }

    private static void EmitPath(StringBuilder sb, ExportPath item)
    {
        var color = ParseRgb(item.LayerColorHex);
        sb.AppendLine($"% color {color.r} {color.g} {color.b}");
        sb.AppendLine("gsave");
        sb.AppendLine($"{Fmt3(color.r)} {Fmt3(color.g)} {Fmt3(color.b)} setrgbcolor");
        sb.AppendLine("0.25 setlinewidth");

        sb.Append($"{Fmt(item.Path.Start.X * PtPerMm)} {Fmt(item.Path.Start.Y * PtPerMm)} m ");
        foreach (var seg in item.Path.Segments)
        {
            if (seg.IsLine)
            {
                sb.Append($"{Fmt(seg.P2.X * PtPerMm)} {Fmt(seg.P2.Y * PtPerMm)} l ");
            }
            else
            {
                sb.Append($"{Fmt(seg.C1!.Value.X * PtPerMm)} {Fmt(seg.C1.Value.Y * PtPerMm)} " +
                          $"{Fmt(seg.C2!.Value.X * PtPerMm)} {Fmt(seg.C2.Value.Y * PtPerMm)} " +
                          $"{Fmt(seg.P2.X * PtPerMm)} {Fmt(seg.P2.Y * PtPerMm)} c ");
            }
        }

        if (item.Path.IsClosed) sb.Append("closepath ");
        sb.AppendLine("S grestore");
    }

    private const double PtPerMm = 72.0 / 25.4;

    private static (double r, double g, double b) ParseRgb(string hex)
    {
        try
        {
            var c = System.Drawing.ColorTranslator.FromHtml(hex);
            return (c.R / 255.0, c.G / 255.0, c.B / 255.0);
        }
        catch
        {
            return (0, 0, 0);
        }
    }

    private static (double X, double Y) MmToPt(Pt p) => (p.X * PtPerMm, p.Y * PtPerMm);

    private static string FontPsName(string family) =>
        string.IsNullOrEmpty(family) ? "Helvetica" : family.Replace(" ", "-");

    private static string Escape(string s) => s.Replace("\\", @"\\").Replace("(", @"\(").Replace(")", @"\)");

    private static string Fmt(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    private static string Fmt3(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private sealed class EncodingHelper : UTF8Encoding
    {
    }
}
