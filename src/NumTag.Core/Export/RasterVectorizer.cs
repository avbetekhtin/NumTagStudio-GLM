using System.Globalization;
using System.Text;
using NumTag.Core.Document;
using SkiaSharp;

namespace NumTag.Core.Export;

internal sealed class VectorColorShape
{
    public required string ColorHex { get; init; }
    public required string PathData { get; init; }
}

/// <summary>
/// Трассировка растрового логотипа в векторные контуры для SVG.
/// Картинка уменьшается до разумного разрешения, раскладывается на ограниченную
/// палитру, после чего каждый цветовой слой обводится marching squares и
/// упрощается (коллинеарные точки и Дуглас–Пекер). Контуры с отверстиями
/// выводятся одним path с fill-rule="evenodd".
/// </summary>
internal static class RasterVectorizer
{
    private const int MaxTraceSide = 1024;
    private const int MaxColors = 10;
    private const int AlphaThreshold = 32;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly record struct PointD(double X, double Y);

    public static List<VectorColorShape> Trace(ExportImage image)
    {
        var result = new List<VectorColorShape>();
        var bytes = GetSourceBytes(image);
        if (bytes is null) return result;

        SKBitmap? original;
        try
        {
            original = SKBitmap.Decode(bytes);
        }
        catch
        {
            // SVG-логотип без нормализации в PNG сюда попадает как текст SVG;
            // трассировать его растровым декодером нельзя — пропускаем.
            return result;
        }
        using var decoded = original;
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0) return result;

        SKBitmap? owned = null;
        var traceBitmap = decoded;
        try
        {
            var maxSide = Math.Max(decoded.Width, decoded.Height);
            if (maxSide > MaxTraceSide)
            {
                var scale = MaxTraceSide / (double)maxSide;
                var nw = Math.Max(1, (int)Math.Round(decoded.Width * scale));
                var nh = Math.Max(1, (int)Math.Round(decoded.Height * scale));
                owned = new SKBitmap(new SKImageInfo(nw, nh, SKColorType.Rgba8888, SKAlphaType.Premul));
                using var canvas = new SKCanvas(owned);
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint { IsAntialias = true, FilterQuality = SKFilterQuality.High };
                canvas.DrawBitmap(decoded, new SKRect(0, 0, nw, nh), paint);
                traceBitmap = owned;
            }

            var w = traceBitmap.Width;
            var h = traceBitmap.Height;
            if (w <= 0 || h <= 0) return result;
            var pixels = traceBitmap.Pixels;
            var palette = BuildPalette(pixels, out var assignment);
            if (palette.Count == 0) return result;

            var rect = image.Rect;
            if (rect.Width <= 0 || rect.Height <= 0) return result;
            var cx = rect.X + rect.Width / 2;
            var cy = rect.Y + rect.Height / 2;
            var rad = image.RotationDeg * Math.PI / 180.0;
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);

            PointD Map(double px, double py)
            {
                var lx = px / w * rect.Width - rect.Width / 2;
                var ly = py / h * rect.Height - rect.Height / 2;
                return new PointD(cx + cos * lx - sin * ly, cy + sin * lx + cos * ly);
            }

            for (var colorIndex = 0; colorIndex < palette.Count; colorIndex++)
            {
                var mask = new byte[w * h];
                var any = false;
                for (var i = 0; i < assignment.Length; i++)
                {
                    if (assignment[i] != colorIndex) continue;
                    mask[i] = 1;
                    any = true;
                }
                if (!any) continue;

                var contours = TraceMask(mask, w, h);
                if (contours.Count == 0) continue;

                var pathData = new StringBuilder();
                foreach (var contour in contours)
                {
                    var first = Map(contour[0].X, contour[0].Y);
                    pathData.Append($"M {Fmt(first.X)} {Fmt(first.Y)} ");
                    for (var i = 1; i < contour.Count; i++)
                    {
                        var p = Map(contour[i].X, contour[i].Y);
                        pathData.Append($"L {Fmt(p.X)} {Fmt(p.Y)} ");
                    }
                    pathData.Append("Z ");
                }

                var c = palette[colorIndex];
                result.Add(new VectorColorShape
                {
                    ColorHex = $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}",
                    PathData = pathData.ToString().Trim()
                });
            }
        }
        finally
        {
            owned?.Dispose();
        }

        return result;
    }

    private static byte[]? GetSourceBytes(ExportImage img)
    {
        if (!string.IsNullOrEmpty(img.NormalizedPngBase64))
            return Convert.FromBase64String(img.NormalizedPngBase64);
        if (!string.IsNullOrEmpty(img.EmbeddedDataBase64))
            return Convert.FromBase64String(img.EmbeddedDataBase64);
        if (!string.IsNullOrEmpty(img.SourcePath) && File.Exists(img.SourcePath))
            return File.ReadAllBytes(img.SourcePath);
        return null;
    }

    private static List<SKColor> BuildPalette(SKColor[] pixels, out int[] assignment)
    {
        var bins = new Dictionary<int, (int Count, long R, long G, long B)>();

        void Collect(int alphaThreshold)
        {
            bins.Clear();
            foreach (var px in pixels)
            {
                if (px.Alpha < alphaThreshold) continue;
                var key = ((px.Red >> 3) << 10) | ((px.Green >> 3) << 5) | (px.Blue >> 3);
                bins.TryGetValue(key, out var cur);
                bins[key] = (cur.Count + 1, cur.R + px.Red, cur.G + px.Green, cur.B + px.Blue);
            }
        }

        Collect(128);
        if (bins.Count == 0) Collect(AlphaThreshold);

        var palette = new List<SKColor>();
        foreach (var entry in bins.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key))
        {
            var v = entry.Value;
            var r = (int)Math.Round(v.R / (double)v.Count);
            var g = (int)Math.Round(v.G / (double)v.Count);
            var b = (int)Math.Round(v.B / (double)v.Count);
            var tooClose = false;
            foreach (var existing in palette)
            {
                var dr = existing.Red - r;
                var dg = existing.Green - g;
                var db = existing.Blue - b;
                if (dr * dr + dg * dg + db * db < 50 * 50)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;
            palette.Add(new SKColor((byte)r, (byte)g, (byte)b));
            if (palette.Count >= MaxColors) break;
        }

        assignment = new int[pixels.Length];
        if (palette.Count == 0)
        {
            Array.Fill(assignment, -1);
            return palette;
        }

        for (var i = 0; i < pixels.Length; i++)
        {
            var px = pixels[i];
            if (px.Alpha < AlphaThreshold)
            {
                assignment[i] = -1;
                continue;
            }
            var best = 0;
            var bestDist = int.MaxValue;
            for (var p = 0; p < palette.Count; p++)
            {
                var c = palette[p];
                var dr = c.Red - px.Red;
                var dg = c.Green - px.Green;
                var db = c.Blue - px.Blue;
                var d = dr * dr + dg * dg + db * db;
                if (d < bestDist)
                {
                    bestDist = d;
                    best = p;
                }
            }
            assignment[i] = best;
        }

        return palette;
    }

    private static List<List<PointD>> TraceMask(byte[] mask, int w, int h)
    {
        var pw = w + 2;
        var ph = h + 2;
        var padded = new byte[pw * ph];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                padded[(y + 1) * pw + (x + 1)] = mask[y * w + x];

        var adjacency = new Dictionary<int, List<int>>();
        void AddEdge(int a, int b)
        {
            if (!adjacency.TryGetValue(a, out var la))
            {
                la = new List<int>(2);
                adjacency[a] = la;
            }
            la.Add(b);
            if (!adjacency.TryGetValue(b, out var lb))
            {
                lb = new List<int>(2);
                adjacency[b] = lb;
            }
            lb.Add(a);
        }

        static int Encode(int u, int v) => (u << 16) | v;

        for (var cy = 0; cy < ph - 1; cy++)
        {
            for (var cx = 0; cx < pw - 1; cx++)
            {
                var a = padded[cy * pw + cx];
                var b = padded[cy * pw + cx + 1];
                var c = padded[(cy + 1) * pw + cx + 1];
                var d = padded[(cy + 1) * pw + cx];
                var code = (a << 3) | (b << 2) | (c << 1) | d;
                if (code is 0 or 15) continue;

                var t = Encode(2 * cx + 1, 2 * cy);
                var r = Encode(2 * cx + 2, 2 * cy + 1);
                var bb = Encode(2 * cx + 1, 2 * cy + 2);
                var l = Encode(2 * cx, 2 * cy + 1);

                switch (code)
                {
                    case 1: AddEdge(l, bb); break;
                    case 2: AddEdge(bb, r); break;
                    case 3: AddEdge(l, r); break;
                    case 4: AddEdge(t, r); break;
                    case 5: AddEdge(t, r); AddEdge(l, bb); break;
                    case 6: AddEdge(t, bb); break;
                    case 7: AddEdge(t, l); break;
                    case 8: AddEdge(t, l); break;
                    case 9: AddEdge(t, bb); break;
                    case 10: AddEdge(t, l); AddEdge(bb, r); break;
                    case 11: AddEdge(t, r); break;
                    case 12: AddEdge(l, r); break;
                    case 13: AddEdge(bb, r); break;
                    case 14: AddEdge(l, bb); break;
                }
            }
        }

        static long EdgeKey(int a, int b)
        {
            var lo = (uint)Math.Min(a, b);
            var hi = (uint)Math.Max(a, b);
            return ((long)lo << 32) | hi;
        }

        var visited = new HashSet<long>();
        var loops = new List<List<PointD>>();
        foreach (var start in adjacency.Keys.ToList())
        {
            foreach (var first in adjacency[start].ToList())
            {
                var startEdge = EdgeKey(start, first);
                if (visited.Contains(startEdge)) continue;

                var keys = new List<int> { start };
                visited.Add(startEdge);
                var prev = start;
                var cur = first;
                var closed = false;
                while (true)
                {
                    if (cur == start)
                    {
                        closed = true;
                        break;
                    }
                    keys.Add(cur);
                    if (!adjacency.TryGetValue(cur, out var neighbors) || neighbors.Count != 2)
                        break;
                    var next = neighbors[0] == prev ? neighbors[1] : neighbors[0];
                    var edge = EdgeKey(cur, next);
                    if (!visited.Add(edge)) break;
                    prev = cur;
                    cur = next;
                    if (keys.Count > adjacency.Count + 1) break;
                }
                if (!closed || keys.Count < 3) continue;

                var points = new List<PointD>(keys.Count);
                foreach (var key in keys)
                {
                    var u = key >> 16;
                    var v = key & 0xFFFF;
                    points.Add(new PointD(u * 0.5 - 0.5, v * 0.5 - 0.5));
                }

                points = RemoveCollinearClosed(RemoveDuplicatesClosed(points));
                if (points.Count >= 4)
                    points = SimplifyClosed(points, 0.15);
                if (points.Count >= 3)
                    loops.Add(points);
            }
        }

        return loops;
    }

    private static List<PointD> RemoveDuplicatesClosed(List<PointD> points)
    {
        var result = new List<PointD>(points.Count);
        foreach (var p in points)
        {
            if (result.Count > 0 && Math.Abs(result[^1].X - p.X) < 1e-9 && Math.Abs(result[^1].Y - p.Y) < 1e-9)
                continue;
            result.Add(p);
        }
        if (result.Count > 1 && Math.Abs(result[0].X - result[^1].X) < 1e-9 && Math.Abs(result[0].Y - result[^1].Y) < 1e-9)
            result.RemoveAt(result.Count - 1);
        return result;
    }

    private static List<PointD> RemoveCollinearClosed(List<PointD> points)
    {
        var list = new List<PointD>(points);
        var changed = true;
        while (changed && list.Count > 3)
        {
            changed = false;
            for (var i = 0; i < list.Count; i++)
            {
                var a = list[(i - 1 + list.Count) % list.Count];
                var b = list[i];
                var c = list[(i + 1) % list.Count];
                var cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                if (Math.Abs(cross) < 1e-9)
                {
                    list.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }
        return list;
    }

    private static List<PointD> SimplifyClosed(List<PointD> points, double tolerance)
    {
        if (points.Count <= 4) return points;
        var closed = new List<PointD>(points) { points[0] };
        var simplified = DouglasPeucker(closed, 0, closed.Count - 1, tolerance);
        if (simplified.Count > 1) simplified.RemoveAt(simplified.Count - 1);
        return simplified;
    }

    private static List<PointD> DouglasPeucker(List<PointD> points, int first, int last, double tolerance)
    {
        var maxDist = 0.0;
        var maxIndex = first;
        var a = points[first];
        var b = points[last];
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var abLen = abx * abx + aby * aby;
        for (var i = first + 1; i < last; i++)
        {
            var p = points[i];
            double dist;
            if (abLen < 1e-12)
            {
                var dx = p.X - a.X;
                var dy = p.Y - a.Y;
                dist = dx * dx + dy * dy;
            }
            else
            {
                var t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / abLen;
                t = Math.Clamp(t, 0.0, 1.0);
                var projX = a.X + t * abx;
                var projY = a.Y + t * aby;
                var dx = p.X - projX;
                var dy = p.Y - projY;
                dist = dx * dx + dy * dy;
            }
            if (dist > maxDist)
            {
                maxDist = dist;
                maxIndex = i;
            }
        }

        if (maxDist <= tolerance * tolerance) return new List<PointD> { a, b };
        var left = DouglasPeucker(points, first, maxIndex, tolerance);
        var right = DouglasPeucker(points, maxIndex, last, tolerance);
        left.RemoveAt(left.Count - 1);
        left.AddRange(right);
        return left;
    }

    private static string Fmt(double v) => v.ToString("0.###", Inv);
}
