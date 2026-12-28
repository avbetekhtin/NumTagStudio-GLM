using NumTag.Core.Document;
using NumTag.Core.Numbering;

namespace NumTag.Core.Data;

/// <summary>
/// Генерирует список TagData для партии номерков:
/// из источника данных (по строкам) либо по счётчику TagCount.
/// Если источник передан, но пуст, возвращается пустая партия — подменять данные
/// счётчиком нельзя, иначе пользователь молча получает не тот тираж.
/// </summary>
public class BatchGenerator
{
    public static List<TagData> Generate(TagProject project, DataTable? dataTable = null)
    {
        var fmt = project.Template.Number;
        var list = new List<TagData>();

        if (dataTable is not null)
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
