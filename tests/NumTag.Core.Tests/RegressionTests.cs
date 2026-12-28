using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClosedXML.Excel;
using netDxf;
using Newtonsoft.Json;
using NumTag.Core.Data;
using NumTag.Core.Document;
using NumTag.Core.Export;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;
using NumTag.Core.Rendering;
using NumTag.Core.Units;

namespace NumTag.Core.Tests;

/// <summary>Регрессионные тесты по дефектам, выявленным в QA-отчёте 1.0.18.</summary>
public class RegressionTests : IDisposable
{
    private readonly string _dir;
    private const string Png1x1Base64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAQAAAACCAIAAADwyuo0AAAAFElEQVR4nGO8IyfHAANMcBYDAwMAG0wBHEGLozIAAAAASUVORK5CYII=";

    public RegressionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "numtag_regression_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static List<ExportPage> BuildPages(TagProject project, DataTable? data = null, ExportOptions? options = null)
    {
        var batch = BatchGenerator.Generate(project, data);
        var layout = new SheetLayoutEngine().Layout(project, batch);
        return SheetGeometryBuilder.Build(project, layout, options ?? new ExportOptions());
    }

    [Fact]
    public void ProjectSaveLoad_DoesNotDuplicateLayersOrPolygonPoints()
    {
        var project = new TagProject();
        project.Layers[0].Name = "Мой рез";
        project.Layers[0].ColorHex = "#112233";

        var path = Path.Combine(_dir, "cycle.ntag");
        project.Save(path);
        var first = TagProject.Load(path);
        Assert.Equal(5, first.Layers.Count);
        Assert.Equal(5, first.Template.CustomPoly.Points.Count);
        Assert.Contains(first.Layers, l => l.Name == "Мой рез" && l.ColorHex == "#112233");

        first.Save(path);
        var second = TagProject.Load(path);
        Assert.Equal(5, second.Layers.Count);
        Assert.Equal(5, second.Template.CustomPoly.Points.Count);
        Assert.Equal(project.Template.CustomPoly.Points.Count, second.Template.CustomPoly.Points.Count);
    }

    [Fact]
    public void LegacyProjectWithDuplicatedCollections_IsRepairedOnLoad()
    {
        var legacy = new TagProject();
        foreach (var layer in LayerDefaults.CreateDefault()) legacy.Layers.Add(layer);
        foreach (var point in new CustomPolygon().Points) legacy.Template.CustomPoly.Points.Add(new[] { point[0], point[1] });
        Assert.Equal(10, legacy.Layers.Count);
        Assert.Equal(10, legacy.Template.CustomPoly.Points.Count);

        // Файл версии 1.0.18 мог быть обычным JSON, а не ZIP.
        var path = Path.Combine(_dir, "legacy.ntag");
        var settings = new JsonSerializerSettings
        {
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            NullValueHandling = NullValueHandling.Ignore
        };
        File.WriteAllText(path, JsonConvert.SerializeObject(legacy, settings));

        var loaded = TagProject.Load(path);
        Assert.Equal(5, loaded.Layers.Count);
        Assert.Equal(5, loaded.Template.CustomPoly.Points.Count);
    }

    [Fact]
    public void ProjectSaveLoad_EmbedsDataSource()
    {
        var csv = Path.Combine(_dir, "data.csv");
        File.WriteAllText(csv, "Имя;Город\nАнна;Москва\nБорис;Казань\n", new UTF8Encoding(false));
        var project = new TagProject { DataSourcePath = csv, TagCount = 48 };
        var path = Path.Combine(_dir, "data.ntag");
        project.Save(path);
        File.Delete(csv);

        var loaded = TagProject.Load(path);
        Assert.NotNull(loaded.DataSourcePath);
        Assert.True(File.Exists(loaded.DataSourcePath));
        var table = DataSourceFactory.Create(loaded.DataSourcePath!).Load();
        Assert.Equal(2, table.RowCount);
        Assert.Equal("Анна", table.GetValue(0, "Имя"));
        Assert.Equal(2, BatchGenerator.Generate(loaded, table).Count);
    }

    [Fact]
    public void ProjectSaveLoad_EmbedsCustomFont()
    {
        var font = Path.Combine(_dir, "custom.ttf");
        var fontBytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
        File.WriteAllBytes(font, fontBytes);
        var project = new TagProject();
        project.Template.Text.FontFamily = font;

        var path = Path.Combine(_dir, "font.ntag");
        project.Save(path);
        File.Delete(font);

        var loaded = TagProject.Load(path);
        Assert.True(File.Exists(loaded.Template.Text.FontFamily));
        Assert.Equal(fontBytes, File.ReadAllBytes(loaded.Template.Text.FontFamily));
    }

    [Fact]
    public void CsvLoad_Windows1251_IsDecoded()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var path = Path.Combine(_dir, "cp1251.csv");
        File.WriteAllBytes(path, Encoding.GetEncoding(1251).GetBytes("Имя;Телефон\nИван;+7-900\n"));
        var table = new CsvDataSource(path).Load();
        Assert.Equal(new[] { "Имя", "Телефон" }, table.Headers);
        Assert.Equal("Иван", table.GetValue(0, "Имя"));
    }

    [Fact]
    public void CsvLoad_QuotedDelimitersAndTabs_AreDetected()
    {
        var quoted = Path.Combine(_dir, "quoted.csv");
        File.WriteAllText(quoted, "\"A;B;C\",D\n\"1;2\",value\n", new UTF8Encoding(false));
        var q = new CsvDataSource(quoted).Load();
        Assert.Equal(new[] { "A;B;C", "D" }, q.Headers);
        Assert.Equal("1;2", q.GetValue(0, "A;B;C"));

        var tsv = Path.Combine(_dir, "data.tsv.csv");
        File.WriteAllText(tsv, "Имя\tНомер\nИван\t1\n", new UTF8Encoding(false));
        var t = new CsvDataSource(tsv).Load();
        Assert.Equal(new[] { "Имя", "Номер" }, t.Headers);
        Assert.Equal("1", t.GetValue(0, "Номер"));
    }

    [Fact]
    public void Xlsx_HeaderGapNumericFormatAndEmptyFirstSheet_AreHandled()
    {
        var gapPath = Path.Combine(_dir, "gap.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Данные");
            ws.Cell("A1").Value = "Имя";
            ws.Cell("C1").Value = "Код";
            ws.Cell("D1").Value = "Город";
            ws.Cell("A2").Value = "Анна";
            ws.Cell("C2").Value = "001";
            ws.Cell("D2").Value = "Москва";
            wb.SaveAs(gapPath);
        }
        var gap = new XlsxDataSource(gapPath).Load();
        Assert.Equal(new[] { "Имя", "Код", "Город" }, gap.Headers);
        Assert.Equal("001", gap.GetValue(0, "Код"));
        Assert.Equal("Москва", gap.GetValue(0, "Город"));

        var numericPath = Path.Combine(_dir, "numeric.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Данные");
            ws.Cell("A1").Value = "Код";
            ws.Cell("A2").Value = 123;
            ws.Cell("A2").Style.NumberFormat.Format = "000000";
            wb.SaveAs(numericPath);
        }
        var numeric = new XlsxDataSource(numericPath).Load();
        Assert.Equal("000123", numeric.GetValue(0, "Код"));

        var secondPath = Path.Combine(_dir, "second.xlsx");
        using (var wb = new XLWorkbook())
        {
            wb.AddWorksheet("Пустой");
            var ws = wb.AddWorksheet("Данные");
            ws.Cell("A1").Value = "Имя";
            ws.Cell("A2").Value = "Анна";
            wb.SaveAs(secondPath);
        }
        var second = new XlsxDataSource(secondPath).Load();
        Assert.Equal(1, second.RowCount);
        Assert.Equal("Анна", second.GetValue(0, "Имя"));
    }

    [Fact]
    public void EmptyTable_DoesNotFallBackToCounter()
    {
        var table = new DataTable();
        table.Headers.Add("Имя");
        var project = new TagProject { TagCount = 50 };
        Assert.Empty(BatchGenerator.Generate(project, table));
    }

    [Fact]
    public void SpacesInColumnNames_AreSupported()
    {
        var data = new TagData
        {
            Index = 0,
            Number = 1,
            Row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Номер телефона"] = "+7-900-000-00-00"
            }
        };
        var template = "Тел: {{row.Номер телефона}}";
        Assert.Equal("Тел: +7-900-000-00-00", PlaceholderResolver.Resolve(template, data, new NumberFormat()));
        Assert.Contains("Номер телефона", PlaceholderResolver.ExtractColumnRefs(template));
    }

    [Fact]
    public void StaticTemplate_IsPreserved()
    {
        var result = PlaceholderResolver.Resolve("VIP", new TagData { Index = 0, Number = 99 },
            new NumberFormat { StartNumber = 1 });
        Assert.Equal("VIP", result);
    }

    [Fact]
    public void ResetNumberingPerSheet_Works()
    {
        var project = new TagProject { TagCount = 30 };
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        project.Layout.ResetNumberingPerSheet = true;
        var layout = new SheetLayoutEngine().Layout(project, BatchGenerator.Generate(project));
        Assert.Equal(2, layout.Pages.Count);
        var firstOnSecond = layout.Pages[1].Tags[0].Data;
        Assert.Equal(1, firstOnSecond.Number);
        Assert.Equal("1", PlaceholderResolver.Resolve("{{number}}", firstOnSecond, project.Template.Number));
        Assert.Equal(27, layout.Pages[0].Tags[^1].Data.Number);
    }

    [Fact]
    public void Defaults_MatchSpecification()
    {
        var project = new TagProject();
        Assert.Equal(50, project.Template.WidthMm);
        Assert.Equal(70, project.Template.HeightMm);
        Assert.Equal(20, project.Template.CornerRadiusMm);
        Assert.Equal(15, project.Template.Hole.Diameter);
        Assert.True(project.Template.Hole.OffsetFromEdge >= project.Template.Hole.Diameter / 2);
        Assert.Equal(SheetFormat.Custom, project.Sheet.Format);
        var (w, h) = project.Sheet.GetSizeMm();
        Assert.Equal(1220, w);
        Assert.Equal(610, h);
        Assert.Equal("#FF0000", project.Layers.Single(l => l.Kind == LayerKind.Cut).ColorHex);
        Assert.Equal("#FF0000", project.Layers.Single(l => l.Kind == LayerKind.Hole).ColorHex);
    }

    [Fact]
    public void Layout_CentersPartialRowAndSupportsAutoRotate()
    {
        var project = new TagProject { TagCount = 2 };
        var layout = new SheetLayoutEngine().Layout(project, BatchGenerator.Generate(project));
        var tags = layout.Pages[0].Tags;
        var union = tags[0].Bounds.Union(tags[1].Bounds);
        var center = union.X + union.Width / 2;
        Assert.Equal(project.Sheet.GetSizeMm().W / 2, center, 0.01);

        var rotated = new TagProject { TagCount = 1 };
        rotated.Sheet.Format = SheetFormat.Custom;
        rotated.Sheet.CustomWidthMm = 80;
        rotated.Sheet.CustomHeightMm = 110;
        rotated.Sheet.MarginMm = 10;
        rotated.Template.WidthMm = 64;
        rotated.Template.HeightMm = 55;
        rotated.Layout.Mode = LayoutMode.AutoNest;
        rotated.Layout.AutoRotate90 = true;
        var autoLayout = new SheetLayoutEngine().Layout(rotated, BatchGenerator.Generate(rotated));
        Assert.Single(autoLayout.Pages);
        Assert.Single(autoLayout.Pages[0].Tags);
        Assert.Equal(90, autoLayout.Pages[0].Tags[0].Rotation, 3);
    }

    [Fact]
    public void Svg_ConvertsTextAndLogoToVectorCurves()
    {
        var project = new TagProject { TagCount = 1 };
        project.Layout.Rotation = 90;
        project.Template.Text.SizeMm = 20;
        project.Template.Text.AutoFit = true;
        project.Template.Text.LetterSpacing = 3;
        project.Template.Text.Underline = true;
        project.Template.Text.StrikeThrough = true;
        project.Template.Number.StartNumber = 123456;
        project.Template.Logo.Format = LogoFormat.Png;
        project.Template.Logo.EmbeddedDataBase64 = Png1x1Base64;
        project.Template.Logo.WidthMm = 20;
        project.Template.Logo.HeightMm = 6;

        var options = new ExportOptions { TextMeasurer = new FixedTextMeasurer(10) };
        var pages = BuildPages(project, options: options);
        var text = Assert.Single(pages[0].Texts);
        Assert.True(text.SizeMm < 20, "Автоподгонка должна уменьшить кегль длинного номера.");
        Assert.Equal(3, text.LetterSpacingMm);
        Assert.True(text.Underline);
        Assert.True(text.StrikeThrough);
        Assert.Equal(90, text.RotationDeg);
        var image = Assert.Single(pages[0].Images);
        Assert.Equal(90, image.RotationDeg);
        Assert.Equal(20, image.Rect.Width, 3);
        Assert.Equal(6, image.Rect.Height, 3);

        var path = Path.Combine(_dir, "rotation.svg");
        new SvgExporter().Export(pages, path, 210, 297);
        var content = File.ReadAllText(path);
        var doc = XDocument.Load(path);
        var elements = doc.Descendants().ToList();
        Assert.DoesNotContain(elements, e => e.Name.LocalName is "image" or "text");
        Assert.DoesNotContain("data:image", content);

        var textGroup = elements.First(e =>
            e.Name.LocalName == "g" && e.Attribute("data-layer")?.Value == "TEXT");
        Assert.Contains("rotate(90", textGroup.Attribute("transform")?.Value);
        var textPaths = textGroup.Elements().Where(e => e.Name.LocalName == "path").ToList();
        Assert.True(textPaths.Count >= 2, "Ожидались контуры текста и линия декорации.");
        Assert.Contains(textPaths, p =>
            string.Equals(p.Attribute("fill")?.Value, "#000000", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(textPaths, p =>
            string.Equals(p.Attribute("stroke")?.Value, "#000000", StringComparison.OrdinalIgnoreCase));

        var logoGroup = elements.First(e =>
            e.Name.LocalName == "g" && e.Attribute("data-layer")?.Value == "LOGO");
        var logoPaths = logoGroup.Elements().Where(e => e.Name.LocalName == "path").ToList();
        Assert.NotEmpty(logoPaths);
        Assert.All(logoPaths, p => Assert.False(string.IsNullOrWhiteSpace(p.Attribute("d")?.Value)));
    }

    [Fact]
    public void Svg_RespectsLayerVisibilityAndRenamedLogoLayer()
    {
        var project = new TagProject { TagCount = 1 };
        project.Layers[0].IsVisible = false;
        project.Layers[3].Name = "Бренд";
        project.Template.Logo.Format = LogoFormat.Png;
        project.Template.Logo.EmbeddedDataBase64 = Png1x1Base64;
        var pages = BuildPages(project);
        var path = Path.Combine(_dir, "layers.svg");
        new SvgExporter().Export(pages, path, 210, 297);
        var doc = XDocument.Load(path);

        Assert.DoesNotContain(doc.Descendants(), e => e.Attribute("data-layer")?.Value == "CUT");
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName is "image" or "text");
        var logoGroup = doc.Descendants().First(e =>
            e.Name.LocalName == "g" && e.Attribute("data-layer")?.Value == "Бренд");
        Assert.NotEmpty(logoGroup.Elements().Where(e => e.Name.LocalName == "path"));
    }

    [Fact]
    public void Dxf_ContainsPathsTextsAndImages_WithoutPageOverlap()
    {
        var project = new TagProject { TagCount = 48 };
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        project.Template.Logo.Format = LogoFormat.Png;
        project.Template.Logo.EmbeddedDataBase64 = Png1x1Base64;
        var pages = BuildPages(project);
        var path = Path.Combine(_dir, "multi.dxf");
        new DxfExporter().Export(pages, path, UnitSystem.Millimeters, 210, 297);

        var doc = DxfDocument.Load(path);
        Assert.NotNull(doc);
        Assert.Equal(96, doc.Entities.Polylines2D.Count());
        Assert.Equal(48, doc.Entities.Texts.Count());
        Assert.Equal(48, doc.Entities.Images.Count());

        var texts = doc.Entities.Texts.ToDictionary(t => t.Value, t => t.Position.Y);
        Assert.True(texts["28"] < texts["1"], "Второй лист должен быть расположен ниже первого в координатах CAD.");
        Assert.True(Directory.Exists(Path.Combine(_dir, "multi_files")));
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "multi_files"), "*.png"));
    }

    [Fact]
    public void Eps_UsesVectorOutlinesAndStacksPages()
    {
        var project = new TagProject { TagCount = 48 };
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        project.Template.Logo.Format = LogoFormat.Png;
        project.Template.Logo.EmbeddedDataBase64 = Png1x1Base64;
        var pages = BuildPages(project);
        var path = Path.Combine(_dir, "multi.eps");
        new EpsExporter().Export(pages, path, 210, 297);

        var content = File.ReadAllText(path);
        Assert.StartsWith("%!PS-Adobe-3.0 EPSF-3.0", content);
        Assert.EndsWith("%%EOF" + Environment.NewLine, content);
        Assert.Contains("%%BoundingBox: 0 0 596 1684", content);
        Assert.DoesNotContain("findfont", content);
        Assert.Equal(48, Regex.Matches(content, "colorimage").Count);
        Assert.Contains("closepath", content);
        Assert.Contains("fill", content);
    }

    private sealed class FixedTextMeasurer(double charWidth) : ITextMeasurer
    {
        public MeasuredText Measure(string text, TextSettings settings, double fontSizeMm)
            => new() { WidthMm = (text?.Length ?? 0) * charWidth, AscentMm = fontSizeMm * 0.8 };
    }
}
