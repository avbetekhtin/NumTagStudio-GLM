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
        "Техподдержка"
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
            "Техподдержка" => BuildSupportDoc(),
            _ => BuildQuickStartDoc()
        };
    }

    private static FlowDocument BuildAboutDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("О приложении") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "NumTag Studio — приложение для создания номерков и бирок, подготовки серий по данным Excel/CSV, раскладки на листе и экспорта в векторные форматы SVG, PDF, AI, DXF, EPS и DWG.")));
        doc.Blocks.Add(new Paragraph(new Run("Логотипы") { FontWeight = FontWeights.Bold, FontSize = 16 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Поддерживаются PNG и SVG. Логотип встраивается в .ntag. При экспорте в SVG растровый логотип трассируется в векторные контуры (в SVG нет растровых изображений), а весь текст переводится в кривые. Для PDF/EPS/DXF готовится PNG до 600 dpi. Для растрового логотипа рекомендуется разрешение не менее 300 dpi.")));
        return doc;
    }

    private static FlowDocument BuildQuickStartDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Быстрый старт") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "По умолчанию: номерок 50×70 мм, скругление 20 мм, отверстие 15 мм, лист 1220×610 мм; контуры реза и отверстий красные.\n" +
            "1. Задайте размеры номерка в миллиметрах и при необходимости точки пользовательского полигона.\n" +
            "2. Выберите форму, отверстие, шрифт и логотип.\n" +
            "3. Укажите количество номерков или загрузите Excel/CSV. При ошибке в данных или отсутствующей колонке экспорт блокируется.\n" +
            "4. Проверьте автоматически обновляемый предпросмотр (кнопки ◀ ▶ переключают листы). Векторный предпросмотр перерисовывается в разрешении экрана и остаётся чётким при масштабе 25–400% и панорамировании.\n" +
            "5. Настройте формат листа, раскладку и слои, затем нажмите «Экспорт...».")));
        doc.Blocks.Add(new Paragraph(new Run(
            "Горячие клавиши: Ctrl+N — новый, Ctrl+O — открыть, Ctrl+S — сохранить, Ctrl+E — экспорт, Ctrl+Z — отменить, Ctrl+Y — повторить, F1 — справка. При закрытии с несохранёнными изменениями приложение предложит их сохранить.")
            { FontStyle = FontStyles.Italic }));
        return doc;
    }

    private static FlowDocument BuildExcelDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Переменные Excel/CSV") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Для XLSX читается первый лист, на котором есть данные; первая непустая строка — заголовки. Пустые ячейки между заголовками не обрывают импорт. CSV читается в UTF-8, UTF-16 и Windows-1251; разделитель определяется автоматически (, ; TAB |). Значения из XLSX учитывают числовой формат ячеек, поэтому ведущие нули сохраняются.")));
        doc.Blocks.Add(new Paragraph(new Run(
            "{{number}} — номер по счётчику\n{{row.Имя колонки}} — значение из таблицы (имя может содержать пробелы)\n{{index}} — порядковый индекс (с 1)\n{{date}} — дата\n{{time}} — время\n{{datetime}} — дата и время\n{{sheet}} — номер листа")
            { FontFamily = new System.Windows.Media.FontFamily("Consolas") }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Пример: «{{row.Фамилия}} №{{number}}» даст «Иванов №001». Текст без {{...}} выводится как есть. «{{number}}» учитывает префикс, суффикс, ведущие нули, старт, шаг и сброс нумерации по листам.")));
        doc.Blocks.Add(new Paragraph(new Run(
            "Источник данных встраивается в .ntag при сохранении, поэтому проект можно переносить вместе с CSV/XLSX. При отсутствии или ошибке файла приложение показывает ошибку и не подменяет партию счётчиком.")));
        return doc;
    }

    private static FlowDocument BuildExportDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Экспорт") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Доступные форматы: SVG, PDF, AI (PDF-совместимый), DXF, EPS, DWG (через ODA File Converter; без него сохраняется DXF).\n\n" +
            "• SVG: группы слоёв; весь текст переведён в кривые, растровый логотип трассирован в векторные контуры. В файле нет <text> и <image>, поэтому шрифты и логотип не зависят от установленных шрифтов и корректно импортируются в CorelDRAW.\n" +
            "• PDF/AI: страницы по размеру листа, векторные контуры и текст, 1 лист = страница; слои не сохраняются.\n" +
            "• DXF: контуры LWPOLYLINE, номера TEXT, PNG-логотипы IMAGE; листы разносятся по вертикали. Папку <имя>_files с копиями логотипов нужно переносить вместе с файлом.\n" +
            "• EPS: PostScript Level 2; контуры и текст в кривых, кириллица и пользовательские шрифты не зависят от шрифтов просмотрщика; логотипы — встроенные растровые изображения; листы разносятся по вертикали.\n\n" +
            "Скрытые слои не экспортируются. Пользовательский шрифт, логотип и источник данных сохраняются внутри .ntag.")));
        return doc;
    }

    private static FlowDocument BuildFaqDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Частые вопросы") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "В: Кириллица или пользовательский шрифт пропадают при экспорте?\nО: В SVG и EPS весь текст переводится в кривые, поэтому шрифт не требуется. В PDF/AI текст остаётся векторным, шрифт подбирается из системы или пользовательского файла.\n\n" +
            "В: Почему экспорт недоступен?\nО: Проверьте панель «Данные» и сообщение в статусной строке: ошибка входных чисел, отсутствующая колонка или пустая таблица блокируют экспорт.\n\n" +
            "В: Куда сохраняется логотип и источник данных?\nО: Внутрь .ntag (ZIP). После открытия проекта на другом компьютере они извлекаются автоматически.\n\n" +
            "В: Где журнал?\nО: %LOCALAPPDATA%\\NumTagStudio\\logs\\numtag-ГГГГ-ММ-ДД.log.")));
        return doc;
    }

    private static FlowDocument BuildSupportDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph(new Run("Техподдержка") { FontWeight = FontWeights.Bold, FontSize = 20 }));
        doc.Blocks.Add(new Paragraph(new Run(
            "Telegram: @abetekhtin\n" +
            "E-mail: avbetekhtin@yandex.ru\n\n" +
            "Перед обращением приложите файл журнала: %LOCALAPPDATA%\\NumTagStudio\\logs\\numtag-ГГГГ-ММ-ДД.log\n" +
            "Укажите версию программы (О программе → версия).")));
        return doc;
    }
}
