using System.Xml;
using System.Xml.Linq;
using NumTag.Core.Document;
using NumTag.Core.Export;
using NumTag.Core.Export.Dwg;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;
using NumTag.Core.Units;

namespace NumTag.Core.Tests;

public class ExportTests : IDisposable
{
    private readonly string _dir;

    public ExportTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "numtag_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static (List<ExportPage>, TagProject) BuildSample(int tagCount = 6)
    {
        var project = new TagProject();
        var batch = Enumerable.Range(0, tagCount).Select(i => new TagData { Index = i }).ToList();
        var layout = new SheetLayoutEngine().Layout(project, batch);
        var pages = SheetGeometryBuilder.Build(project, layout, new ExportOptions());
        return (pages, project);
    }

    [Fact]
    public void SvgExport_ValidXml()
    {
        var (pages, project) = BuildSample();
        var path = Path.Combine(_dir, "test.svg");
        var (sw, sh) = project.Sheet.GetSizeMm();
        new SvgExporter().Export(pages, path, sw, sh);

        Assert.True(File.Exists(path));
        var xml = XDocument.Load(path);
        var ns = (string)xml.Root!.Attribute("width")!;
        Assert.Contains("mm", ns);
        // Пути присутствуют
        var paths = xml.Root.Descendants().Where(e => e.Name.LocalName == "path").ToList();
        Assert.True(paths.Count >= tag_count(pages));
    }

    [Fact]
    public void SvgExport_ContainsTextElement()
    {
        // Регрессия 1.0.5: текст (номер) должен попадать в экспорт
        var project = new TagProject();
        var batch = Enumerable.Range(0, 3).Select(i => new TagData { Index = i }).ToList();
        var layout = new SheetLayoutEngine().Layout(project, batch);
        var pages = SheetGeometryBuilder.Build(project, layout, new ExportOptions());
        var path = Path.Combine(_dir, "text.svg");
        new SvgExporter().Export(pages, path, 210, 297);

        var content = File.ReadAllText(path);
        Assert.Contains("<text", content);
        Assert.Contains("text-anchor", content); // выравнивание текста
    }

    [Fact]
    public void SvgExport_ContainsLogoWhenSet()
    {
        // Регрессия 1.0.5: логотип должен попадать в экспорт
        var project = new TagProject();
        var png = Path.Combine(_dir, "logo.png");
        // Минимальный валидный PNG 1x1
        File.WriteAllBytes(png, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjy9QgAAAABJRU5ErkJggg=="));

        project.Template.Logo.SourcePath = png;
        var batch = Enumerable.Range(0, 1).Select(i => new TagData { Index = i }).ToList();
        var layout = new SheetLayoutEngine().Layout(project, batch);
        var pages = SheetGeometryBuilder.Build(project, layout, new ExportOptions());
        var path = Path.Combine(_dir, "logo.svg");
        new SvgExporter().Export(pages, path, 210, 297);

        var content = File.ReadAllText(path);
        Assert.Contains("<image", content);
        // CorelDRAW читает только xlink:href — data-URI должен идти именно в нём.
        Assert.Contains("xlink:href=\"data:image/png;base64,", content);
        // Дубль href (SVG 2.0) не пишем: он удваивает размер файла и не нужен Corel.
        Assert.DoesNotContain(" href=\"data:", content);
    }

    [Fact]
    public void SvgExport_SvgLogoWithoutNormalizationIsSkipped()
    {
        // CorelDRAW не читает data:image/svg+xml внутри <image>: без нормализации
        // такой логотип молча пропадал при импорте. Теперь он не пишется вовсе.
        var project = new TagProject();
        project.Template.Logo.SourcePath = null;
        project.Template.Logo.Format = LogoFormat.Svg;
        project.Template.Logo.EmbeddedDataBase64 = Convert.ToBase64String(
            System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 50\"><rect width=\"100\" height=\"50\"/></svg>"));

        var batch = new[] { new TagData { Index = 0 } };
        var layout = new SheetLayoutEngine().Layout(project, batch);
        var pages = SheetGeometryBuilder.Build(project, layout, new ExportOptions());
        var path = Path.Combine(_dir, "svg-logo-no-override.svg");
        new SvgExporter().Export(pages, path, 210, 297);

        var content = File.ReadAllText(path);
        Assert.DoesNotContain("<image", content);
        Assert.DoesNotContain("image/svg+xml", content);
        XDocument.Load(path);
    }

    [Fact]
    public void SvgExport_SvgLogoWithPngOverrideIsEmbedded()
    {
        // Нормализация на уровне App подменяет SVG-логотип Corel-совместимым PNG.
        var project = new TagProject();
        project.Template.Logo.SourcePath = null;
        project.Template.Logo.Format = LogoFormat.Svg;
        project.Template.Logo.EmbeddedDataBase64 = Convert.ToBase64String(
            System.Text.Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 50\"><rect width=\"100\" height=\"50\"/></svg>"));

        var options = new ExportOptions
        {
            LogoPngOverrideBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjy9QgAAAABJRU5ErkJggg=="
        };
        var batch = new[] { new TagData { Index = 0 } };
        var layout = new SheetLayoutEngine().Layout(project, batch);
        var pages = SheetGeometryBuilder.Build(project, layout, options);
        var path = Path.Combine(_dir, "svg-logo-override.svg");
        new SvgExporter().Export(pages, path, 210, 297);

        var content = File.ReadAllText(path);
        // Логотип выводится до текста, чтобы номер оставался читаемым.
        Assert.True(content.IndexOf("<image", StringComparison.Ordinal) < content.IndexOf("<text", StringComparison.Ordinal));
        Assert.Contains("xlink:href=\"data:image/png;base64,", content);
        Assert.DoesNotContain(" href=\"data:", content);
        Assert.Contains("preserveAspectRatio=\"xMidYMid meet\"", content);
        XDocument.Load(path);
    }

    private static int tag_count(List<ExportPage> pages) => pages.Sum(p => p.Paths.Count);

    [Fact]
    public void SvgExport_ContainsCutLayer()
    {
        var (pages, project) = BuildSample();
        var path = Path.Combine(_dir, "cut.svg");
        var (sw, sh) = project.Sheet.GetSizeMm();
        new SvgExporter().Export(pages, path, sw, sh);

        var content = File.ReadAllText(path);
        Assert.Contains("CUT", content);
        Assert.Contains("HOLE", content);
    }

    [Fact]
    public void EpsExport_HasPostScriptHeader()
    {
        var (pages, project) = BuildSample();
        var path = Path.Combine(_dir, "test.eps");
        var (sw, sh) = project.Sheet.GetSizeMm();
        new EpsExporter().Export(pages, path, sw, sh);

        var content = File.ReadAllText(path);
        Assert.StartsWith("%!PS-Adobe-3.0 EPSF-3.0", content);
        Assert.Contains("%%BoundingBox", content);
        Assert.Contains("%%EOF", content);
    }

    [Fact]
    public void DxfExport_ValidDxf()
    {
        var (pages, _) = BuildSample();
        var path = Path.Combine(_dir, "test.dxf");
        new DxfExporter().Export(pages, path, UnitSystem.Millimeters);

        Assert.True(File.Exists(path));
        var content = File.ReadAllText(path);
        Assert.Contains("CUT", content);
        // Валидный DXF заканчивается EOF
        Assert.True(content.TrimEnd().EndsWith("EOF"));
    }

    [Fact]
    public void ProjectSaveLoad_RoundTrip()
    {
        var project = new TagProject();
        project.Template.WidthMm = 77.5;
        project.Template.Number.StartNumber = 100;
        project.TagCount = 33;

        var path = Path.Combine(_dir, "test.ntag");
        project.Save(path);

        var loaded = TagProject.Load(path);
        Assert.Equal(77.5, loaded.Template.WidthMm);
        Assert.Equal(100, loaded.Template.Number.StartNumber);
        Assert.Equal(33, loaded.TagCount);
        Assert.True(loaded.Layers.Count >= 5, $"Ожидалось минимум 5 слоёв, получено {loaded.Layers.Count}");
        Assert.Contains(loaded.Layers, l => l.Name == "CUT");
        Assert.Contains(loaded.Layers, l => l.Name == "HOLE");
    }

    [Fact]
    public void DwgFallback_CreatesDxf()
    {
        var converter = new DxfFallbackDwgConverter();
        Assert.True(converter.IsAvailable);

        var dxfPath = Path.Combine(_dir, "src.dxf");
        File.WriteAllText(dxfPath, "0\nSECTION\n0\nEOF\n");

        var dwgPath = Path.Combine(_dir, "out.dwg");
        var result = converter.ConvertAsync(dxfPath, dwgPath).GetAwaiter().GetResult();
        Assert.True(result.Success);
        Assert.True(File.Exists(Path.ChangeExtension(dwgPath, ".dxf")));
    }
}
