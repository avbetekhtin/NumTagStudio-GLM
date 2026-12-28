using System.Security.Cryptography;
using netDxf;
using netDxf.Entities;
using netDxf.Objects;
using netDxf.Tables;
using NumTag.Core.Geometry;
using NumTag.Core.Units;
using Layer = netDxf.Tables.Layer;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в DXF (AutoCAD). Кривые Безье аппроксимируются LWPOLYLINE, номера
/// выводятся объектами TEXT, логотипы — IMAGE со ссылкой на копию PNG рядом с DXF.
/// Листы разносятся по вертикали (в системе координат CAD Y вверх), поэтому не
/// накладываются друг на друга.
/// </summary>
public class DxfExporter
{
    private const double PageGapMm = 10.0;

    public void Export(List<ExportPage> pages, string path, UnitSystem units,
        double sheetWidthMm = 210, double sheetHeightMm = 297)
    {
        var doc = new DxfDocument();
        var scale = units == UnitSystem.Inches ? 1.0 / UnitsHelper.MmPerInch : 1.0;
        doc.DrawingVariables.InsUnits =
            units == UnitSystem.Inches ? netDxf.Units.DrawingUnits.Inches : netDxf.Units.DrawingUnits.Millimeters;

        var fullPath = Path.GetFullPath(path);
        var outputDir = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(outputDir);
        var folderName = Path.GetFileNameWithoutExtension(fullPath) + "_files";
        var pageStep = (sheetHeightMm + PageGapMm) * scale;
        var imageCache = new Dictionary<string, (ImageDefinition Definition, string FileName)>(StringComparer.Ordinal);

        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var page = pages[pageIndex];
            var pageTop = pageIndex * pageStep;

            double ToX(double xMm) => xMm * scale;
            double ToY(double yMm) => -(pageTop + yMm * scale);

            foreach (var p in page.Paths)
            {
                var layer = GetOrCreateLayer(doc, p.LayerName, p.LayerColorHex);
                var polyline = PathToPolyline(p.Path, layer, ToX, ToY);
                if (polyline != null) doc.Entities.Add(polyline);
            }

            foreach (var t in page.Texts)
            {
                if (string.IsNullOrEmpty(t.Content)) continue;
                var layer = GetOrCreateLayer(doc, t.LayerName, t.ColorHex);
                var height = Math.Max(0.01, t.SizeMm * 0.72 * scale);
                var text = new Text(t.Content, new Vector3(ToX(t.Position.X), ToY(t.Position.Y), 0), height)
                {
                    Layer = layer,
                    Rotation = NormalizeAngle(-t.RotationDeg),
                    Alignment = t.Align switch
                    {
                        NumTag.Core.Document.TextAlignment.Left => TextAlignment.BaselineLeft,
                        NumTag.Core.Document.TextAlignment.Right => TextAlignment.BaselineRight,
                        _ => TextAlignment.BaselineCenter
                    }
                };
                doc.Entities.Add(text);
            }

            foreach (var img in page.Images)
            {
                var imageInfo = GetOrCreateImageDefinition(doc, img, outputDir, folderName, imageCache);
                if (imageInfo is null) continue;
                var layer = GetOrCreateLayer(doc, img.LayerName, img.LayerColorHex);

                var w = img.Rect.Width;
                var h = img.Rect.Height;
                var cx = img.Rect.X + w / 2;
                var cy = img.Rect.Y + h / 2;
                var localCorner = new Pt(-w / 2, h / 2);
                var rotated = Matrix2D.Rotation(img.RotationDeg).Apply(localCorner);
                var bottomLeftX = cx + rotated.X;
                var bottomLeftY = cy + rotated.Y;

                var image = new Image(imageInfo.Value.Definition, new Vector2(ToX(bottomLeftX), ToY(bottomLeftY)),
                    w * scale, h * scale)
                {
                    Layer = layer,
                    Rotation = NormalizeAngle(-img.RotationDeg)
                };
                doc.Entities.Add(image);
            }
        }

        doc.Save(fullPath);
    }

    private static (ImageDefinition Definition, string FileName)? GetOrCreateImageDefinition(
        DxfDocument doc, ExportImage img, string outputDir, string folderName,
        Dictionary<string, (ImageDefinition Definition, string FileName)> cache)
    {
        byte[]? png = null;
        if (!string.IsNullOrEmpty(img.NormalizedPngBase64))
            png = Convert.FromBase64String(img.NormalizedPngBase64);
        else if (!string.IsNullOrEmpty(img.EmbeddedDataBase64))
        {
            var bytes = Convert.FromBase64String(img.EmbeddedDataBase64);
            if (IsPng(bytes)) png = bytes;
        }
        if (png is null && !string.IsNullOrEmpty(img.SourcePath) && File.Exists(img.SourcePath))
        {
            var bytes = File.ReadAllBytes(img.SourcePath);
            if (IsPng(bytes)) png = bytes;
        }
        if (png is null || !TryGetPngSize(png, out var widthPx, out var heightPx)) return null;

        var hash = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant();
        if (cache.TryGetValue(hash, out var cached)) return cached;

        var imageDir = Path.Combine(outputDir, folderName);
        Directory.CreateDirectory(imageDir);
        var fileName = "logo_" + hash[..12] + ".png";
        var filePath = Path.Combine(imageDir, fileName);
        if (!File.Exists(filePath)) File.WriteAllBytes(filePath, png);

        var definitionName = "NumTagLogo_" + hash[..12];
        var definition = new ImageDefinition(definitionName, $"{folderName}/{fileName}",
            widthPx, widthPx, heightPx, heightPx, netDxf.Units.ImageResolutionUnits.Unitless);
        var added = doc.ImageDefinitions.Add(definition) ?? definition;
        var result = (added, fileName);
        cache[hash] = result;
        return result;
    }

    private static bool IsPng(byte[] bytes)
        => bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;

    private static bool TryGetPngSize(byte[] png, out int width, out int height)
    {
        width = height = 0;
        if (!IsPng(png)) return false;
        width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return width > 0 && height > 0;
    }

    private static double NormalizeAngle(double angle)
    {
        angle %= 360.0;
        if (angle < 0) angle += 360.0;
        return angle;
    }

    private static Layer GetOrCreateLayer(DxfDocument doc, string name, string colorHex)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "0";
        var existing = doc.Layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;
        var layer = new Layer(name)
        {
            Color = new AciColor(ParseColor(colorHex))
        };
        doc.Layers.Add(layer);
        return layer;
    }

    private static System.Drawing.Color ParseColor(string hex)
    {
        try
        {
            return System.Drawing.ColorTranslator.FromHtml(hex);
        }
        catch
        {
            return System.Drawing.Color.Black;
        }
    }

    private static Polyline2D? PathToPolyline(VectorPath path, Layer layer,
        Func<double, double> toX, Func<double, double> toY)
    {
        var pts = path.Flatten(0.05).Select(p => new Polyline2DVertex((float)toX(p.X), (float)toY(p.Y))).ToList();
        if (pts.Count < 2) return null;
        return new Polyline2D(pts, path.IsClosed) { Layer = layer };
    }
}
