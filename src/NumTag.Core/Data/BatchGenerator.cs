using NumTag.Core.Document;
using NumTag.Core.Numbering;

namespace NumTag.Core.Data;

/// <summary>
/// Генерирует список TagData для партии номерков:
/// либо из источника данных (по строкам), либо по счётчику TagCount.
/// </summary>
public class BatchGenerator
{
    /// <summary>Сгенерировать данные партии из проекта.</summary>
    public static List<TagData> Generate(TagProject project, DataTable? dataTable = null)
    {
        var fmt = project.Template.Number;
        var list = new List<TagData>();

        if (dataTable is { RowCount: > 0 })
        {
            for (var i = 0; i < dataTable.RowCount; i++)
            {
                list.Add(new TagData
                {
                    Index = i,
                    Number = fmt.StartNumber + (long)i * fmt.Step,
                    Row = dataTable.GetRowDict(i)
                });
            }
        }
        else
        {
            var count = Math.Max(1, project.TagCount);
            for (var i = 0; i < count; i++)
            {
                list.Add(new TagData
                {
                    Index = i,
                    Number = fmt.StartNumber + (long)i * fmt.Step
                });
            }
        }

        return list;
    }
}
