using System.IO;
using System.Text.RegularExpressions;
using NumTag.App.Export;
using NumTag.Core.Data;
using NumTag.Core.Document;
using NumTag.Core.Export;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;

namespace NumTag.App.Tests;

public class PdfExportTests : IDisposable
{
    private readonly string _dir;

    public PdfExportTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "numtag_pdf_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static List<ExportPage> BuildPages(int count)
    {
        var project = new TagProject { TagCount = count };
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        var layout = new SheetLayoutEngine().Layout(project, BatchGenerator.Generate(project));
        return SheetGeometryBuilder.Build(project, layout, new ExportOptions());
    }

    [Fact]
    public void PdfAndAi_AreValidPdfDocuments_WithExpectedPages()
    {
        var pages = BuildPages(48);
        Assert.Equal(2, pages.Count);

        foreach (var ext in new[] { ".pdf", ".ai" })
        {
            var path = Path.Combine(_dir, "out" + ext);
            if (ext == ".pdf") new PdfExporter().Export(pages, path, 210, 297);
            else new AiPdfExporter().Export(pages, path, 210, 297);

            Assert.True(File.Exists(path));
            var bytes = File.ReadAllBytes(path);
            var content = System.Text.Encoding.ASCII.GetString(bytes);
            Assert.StartsWith("%PDF-", content);
            Assert.True(bytes.Length > 1000, "PDF не должен быть пустым.");
            Assert.Contains("%%EOF", content);
            Assert.Contains("/MediaBox", content);
            var pageObjects = Regex.Matches(content, @"/Type\s*/Page\b(?!s)").Count;
            Assert.True(pageObjects == 2, $"Ожидалось 2 страницы, найдено {pageObjects}. Фрагмент PDF: {content[..Math.Min(1500, content.Length)]}");
            Assert.Contains("NumTag Studio", content);
        }
    }
}
