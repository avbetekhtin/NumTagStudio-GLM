using NumTag.Core.Data;
using NumTag.Core.Document;
using NumTag.Core.Layout;
using NumTag.Core.Numbering;

namespace NumTag.Core.Tests;

public class NumberingTests
{
    [Fact]
    public void FormatNumber_LeadingZeros()
    {
        var fmt = new NumberFormat { LeadingZeros = 3 };
        Assert.Equal("001", PlaceholderResolver.FormatNumber(1, fmt));
        Assert.Equal("12345", PlaceholderResolver.FormatNumber(12345, fmt));
    }

    [Fact]
    public void FormatNumber_PrefixSuffix()
    {
        var fmt = new NumberFormat { Prefix = "NT-", Suffix = "-RU", LeadingZeros = 4 };
        Assert.Equal("NT-0042-RU", PlaceholderResolver.FormatNumber(42, fmt));
    }

    [Fact]
    public void Resolve_NumberPlaceholder()
    {
        var fmt = new NumberFormat { StartNumber = 10, Step = 2, LeadingZeros = 3 };
        var data = new TagData { Index = 3, Number = 16 };
        var result = PlaceholderResolver.Resolve("{{number}}", data, fmt);
        Assert.Equal("016", result);
    }

    [Fact]
    public void Resolve_RowColumn()
    {
        var fmt = new NumberFormat();
        var data = new TagData
        {
            Index = 0,
            Number = 1,
            Row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Фамилия"] = "Иванов"
            }
        };
        var result = PlaceholderResolver.Resolve("{{row.Фамилия}} №{{number}}", data, fmt);
        Assert.Contains("Иванов", result);
        Assert.Contains("№1", result); // по умолчанию без ведущих нулей
    }

    [Fact]
    public void Resolve_StaticTextWithoutPlaceholdersIsPreserved()
    {
        var fmt = new NumberFormat { Prefix = "№", StartNumber = 5, LeadingZeros = 2 };
        var data = new TagData { Index = 1 };
        var result = PlaceholderResolver.Resolve("static text", data, fmt);
        Assert.Equal("static text", result);
    }

    [Fact]
    public void ExtractColumnRefs_FindsColumns()
    {
        var cols = PlaceholderResolver.ExtractColumnRefs("{{row.Имя}} {{row.Телефон}} {{number}}");
        Assert.Contains("Имя", cols);
        Assert.Contains("Телефон", cols);
        Assert.Equal(2, cols.Count);
    }

    [Fact]
    public void BatchGenerator_FromCounter()
    {
        var project = new TagProject { TagCount = 5 };
        project.Template.Number.StartNumber = 100;
        var batch = BatchGenerator.Generate(project);
        Assert.Equal(5, batch.Count);
        Assert.Equal(100, batch[0].Number);
        Assert.Equal(104, batch[^1].Number);
    }

    [Fact]
    public void BatchGenerator_FromDataTable()
    {
        var table = new DataTable();
        table.Headers.Add("Имя");
        table.Rows.Add(new[] { "Анна" });
        table.Rows.Add(new[] { "Борис" });
        var project = new TagProject();
        var batch = BatchGenerator.Generate(project, table);
        Assert.Equal(2, batch.Count);
        Assert.Equal("Анна", batch[0].Row["Имя"]);
    }
}

public class LayoutTests
{
    [Fact]
    public void Layout_GridFitsSheet()
    {
        var project = new TagProject();
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        project.Sheet.Format = SheetFormat.A4;
        project.Sheet.MarginMm = 10;
        project.Layout.SpacingX = 3;
        project.Layout.SpacingY = 3;

        var batch = Enumerable.Range(0, 48).Select(i => new TagData { Index = i }).ToList();
        var engine = new SheetLayoutEngine();
        var layout = engine.Layout(project, batch);

        Assert.Equal(48, layout.TagCount);
        Assert.True(layout.Pages.Count >= 1);

        // Проверка границ
        var (sw, sh) = project.Sheet.GetSizeMm();
        foreach (var page in layout.Pages)
        {
            foreach (var tag in page.Tags)
            {
                Assert.InRange(tag.Position.X, 0, sw);
                Assert.InRange(tag.Position.Y, 0, sh);
            }
        }
    }

    [Fact]
    public void Layout_Rotation90_SwapsTagDimensions()
    {
        var project = new TagProject();
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        project.Layout.Rotation = 90;

        var layout = new SheetLayoutEngine().Layout(project, new[] { new TagData { Index = 0 } });
        var tag = layout.Pages[0].Tags[0];
        Assert.Equal(25, tag.Bounds.Width, 3);
        Assert.Equal(50, tag.Bounds.Height, 3);
    }

    [Fact]
    public void Layout_TooLargeTag_ProducesWarning()
    {
        var project = new TagProject();
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 500;
        project.Template.HeightMm = 400;

        var layout = new SheetLayoutEngine().Layout(project, new[] { new TagData { Index = 0 } });
        Assert.Contains(layout.Warnings, w => w.Contains("не помещается"));
    }

    [Fact]
    public void Layout_MultiplePages_WhenExceedsSheet()
    {
        var project = new TagProject();
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 100;
        project.Template.HeightMm = 100;
        project.Sheet.MarginMm = 10;

        // A4 с полями 10: область 190x277 -> 1 колонка, 2 строки на лист
        var batch = Enumerable.Range(0, 3).Select(i => new TagData { Index = i }).ToList();
        var layout = new SheetLayoutEngine().Layout(project, batch);
        Assert.True(layout.Pages.Count >= 2);
        Assert.Equal(3, layout.TagCount);
    }

    [Fact]
    public void Layout_LargeBatch_NotStuckAt27()
    {
        // Регрессия: 100 бирок должны разложиться полностью, на нескольких листах
        var project = new TagProject();
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        project.Sheet.MarginMm = 10;
        project.Layout.SpacingX = 3;
        project.Layout.SpacingY = 3;

        var batch = Enumerable.Range(0, 100).Select(i => new TagData { Index = i }).ToList();
        var layout = new SheetLayoutEngine().Layout(project, batch);

        Assert.Equal(100, layout.TagCount);
        Assert.True(layout.Pages.Count >= 2, $"Ожидалось несколько листов, получено {layout.Pages.Count}");

        // Все бирки в границах листа
        var (sw, sh) = project.Sheet.GetSizeMm();
        foreach (var page in layout.Pages)
        foreach (var tag in page.Tags)
        {
            Assert.InRange(tag.Position.X, 0, sw);
            Assert.InRange(tag.Position.Y, 0, sh);
        }
    }

    [Fact]
    public void Layout_DefaultA4_FitsExpectedPerSheet()
    {
        // Явно задаём A4 и бирку 50x25: поля 10, расстояние 3 -> 3 колонки x 9 строк = 27 на лист
        var project = new TagProject();
        project.Sheet.Format = SheetFormat.A4;
        project.Template.WidthMm = 50;
        project.Template.HeightMm = 25;
        var batch = Enumerable.Range(0, 30).Select(i => new TagData { Index = i }).ToList();
        var layout = new SheetLayoutEngine().Layout(project, batch);

        Assert.Equal(30, layout.TagCount);
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal(27, layout.Pages[0].Tags.Count);
        Assert.Equal(3, layout.Pages[1].Tags.Count);
    }
}

public class CsvDataTests
{
    [Fact]
    public void CsvLoad_SemicolonDelimiter()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "Имя;Телефон\nИванов;+7-900\nПетров;+7-911\n", System.Text.Encoding.UTF8);
        try
        {
            var source = new CsvDataSource(path);
            var table = source.Load();
            Assert.Equal(2, table.Headers.Count);
            Assert.Equal(2, table.RowCount);
            Assert.Equal("Иванов", table.GetValue(0, "Имя"));
            Assert.Equal("+7-911", table.GetValue(1, "Телефон"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Validator_ReportsMissingRequiredColumnAsError()
    {
        var table = new DataTable();
        table.Headers.Add("A");
        table.Rows.Add(new[] { "v1" });

        var result = DataValidator.Validate(table, new[] { "A", "Отсутствующая" });
        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
        Assert.Empty(result.Warnings);
    }
}
