using System.Windows;
using System.Windows.Documents;

namespace NumTag.App.Views;

public partial class HelpWindow : Window
{
    private static readonly string[] Topics =
    {
        "О приложении",
        "Быстрый старт",
        "Переменные Excel",
        "Экспорт",
        "Частые вопросы (FAQ)",
        "Поддержка"
    };

    public HelpWindow()
    {
        InitializeComponent();
        TopicSelector.ItemsSource = Topics;
        TopicSelector.SelectedIndex = 0;
    }

    private void TopicSelector_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (TopicSelector.SelectedItem is not string topic) return;
        DocViewer.Document = topic switch
        {
            "О приложении" => BuildAboutDoc(),
            "Переменные Excel" => BuildExcelDoc(),
            "Экспорт" => BuildExportDoc(),
            "Частые вопросы (FAQ)" => BuildFaqDoc(),
            "Поддержка" => BuildSupportDoc(),
            _ => BuildQuickStartDoc()
        };
    }

    private static FlowDocument BuildAboutDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("О приложении") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "NumTag Studio — приложение для создания номерков и бирок, подготовки серий по данным Excel/CSV, раскладки на листе и экспорта в векторные форматы.")));
        doc.Blocks.Add(new Paragraph(new Run("Рекомендации по логотипу") { FontWeight = FontWeights.Bold, FontSize = 16 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Для качественного экспорта желательно использовать логотип в векторном формате EPS, AI, SVG, DXF, CDR и аналогичных форматах. Если используется растровый логотип, рекомендуется чёрно-белое 8-битное изображение с разрешением не менее 300 dpi.")));
        return doc;
    }

    private static FlowDocument BuildQuickStartDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Быстрый старт") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "1. Задайте размеры номерка в миллиметрах.\n" +
            "2. Выберите форму и настройте отверстие.\n" +
            "3. Укажите количество номерков или загрузите Excel/CSV.\n" +
            "4. Проверьте автоматически обновляемый предпросмотр.\n" +
            "5. Настройте раскладку на листе и нажмите «Экспорт...».")));
        doc.Blocks.Add(new Paragraph(new Run(
            "Горячие клавиши: Ctrl+N — новый, Ctrl+O — открыть, Ctrl+S — сохранить, Ctrl+E — экспорт, F1 — справка.")
            { FontStyle = FontStyles.Italic }));
        return doc;
    }

    private static FlowDocument BuildExcelDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Переменные Excel/CSV") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Первая строка файла — заголовки колонок. В шаблоне текста используйте плейсхолдеры:")));
        doc.Blocks.Add(new Paragraph(new Run(
            "{{number}} — номер по счётчику\n{{row.ИмяКолонки}} — значение из Excel\n{{index}} — порядковый индекс (с 1)\n{{date}} — дата\n{{sheet}} — номер листа")
            { FontFamily = new System.Windows.Media.FontFamily("Consolas") }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Пример: «{{row.Фамилия}} №{{number}}» даст «Иванов №001».")));
        return doc;
    }

    private static FlowDocument BuildExportDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Экспорт") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Поддерживаемые форматы: SVG, PDF, DXF, EPS, AI (PDF-совместимый), DWG (через ODA File Converter).\n\n" +
            "• Слои CUT/ENGRAVE/HOLE/LOGO/TEXT экспортируются именованными слоями.\n" +
            "• Кириллица: при экспорте текст переводится в кривые для совместимости.\n" +
            "• DWG — проприетарный формат Autodesk. Без установленного лицензируемого конвертера (ODA) сохраняется DXF.\n" +
            "• AI — PDF-совместимый файл, открывается в Adobe Illustrator.\n\n" +
            "Рекомендации по импорту логотипов:\n" +
            "• Для SVG используйте корректный SVG-файл с сохранёнными контурами и встроенными ресурсами.\n" +
            "• Для растровых PNG используйте разрешение не менее 300 dpi, предпочтительно чёрно-белое 8-битное изображение.\n" +
            "• Перед импортом проверьте масштаб, прозрачность и отсутствие внешних ссылок на файлы.")));
        return doc;
    }

    private static FlowDocument BuildFaqDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Частые вопросы") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "В: Кириллица ломается в экспорте?\nО: Текст переводится в кривые — проверьте версию программы.\n\n" +
            "В: DWG не создаётся?\nО: Установите ODA File Converter — иначе сохранится DXF.\n\n" +
            "В: Как перенести лицензию?\nО: Деактивируйте на старой машине, активируйте на новой.")));
        return doc;
    }

    private static FlowDocument BuildSupportDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Поддержка") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Telegram: @abetekhtin\n" +
            "E-mail: support@numtag.example\n\n" +
            "Перед обращением приложите файл журнала: %LOCALAPPDATA%\\NumTagStudio\\logs\\numtag-current.log\n" +
            "Укажите версию программы (О программе → версия).")));
        return doc;
    }
}
