using NumTag.Core.Export;

namespace NumTag.App.Export;

/// <summary>
/// Экспорт в AI: PDF-совместимый файл с расширением .ai (открывается в Adobe Illustrator).
/// Нативный формат AI (PGF с данными Illustrator) — проприетарный; без лицензируемого
/// SDK создаём PDF-совместимый AI, полностью поддерживающий векторную графику и слои.
/// </summary>
public class AiPdfExporter
{
    private readonly PdfExporter _pdfExporter = new();

    public void Export(List<ExportPage> pages, string path, double sheetWidthMm, double sheetHeightMm)
    {
        _pdfExporter.Export(pages, path, sheetWidthMm, sheetHeightMm);
    }
}
