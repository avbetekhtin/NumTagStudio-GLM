using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using NumTag.Core.Geometry;
using NumTag.Core.Units;
using Layer = netDxf.Tables.Layer;

namespace NumTag.Core.Export;

/// <summary>
/// Экспорт в DXF (AutoCAD). Кривые Безье аппроксимируются LWPOLYLINE (Polyline2D),
/// слои именованы как в проекте. Единицы задаются в заголовке (InsUnits).
/// </summary>
public class DxfExporter
{
    public void Export(List<ExportPage> pages, string path, UnitSystem units)
    {
        var doc = new DxfDocument();
        doc.DrawingVariables.InsUnits =
            units == UnitSystem.Inches ? netDxf.Units.DrawingUnits.Inches : netDxf.Units.DrawingUnits.Millimeters;

        foreach (var page in pages)
        {
            foreach (var p in page.Paths)
            {
                var layer = GetOrCreateLayer(doc, p.LayerName, p.LayerColorHex);
                var polyline = PathToPolyline(p.Path, layer);
                if (polyline != null)
                    doc.Entities.Add(polyline);
            }
        }

        doc.Save(path);
    }

    private static Layer GetOrCreateLayer(DxfDocument doc, string name, string colorHex)
    {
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

    private static Polyline2D? PathToPolyline(VectorPath path, Layer layer)
    {
        var pts = path.Flatten(0.05).Select(p => new Polyline2DVertex((float)p.X, (float)p.Y)).ToList();
        if (pts.Count < 2) return null;
        var pl = new Polyline2D(pts, path.IsClosed)
        {
            Layer = layer
        };
        return pl;
    }
}
