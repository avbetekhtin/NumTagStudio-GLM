using NumTag.Core.Document;

namespace NumTag.Core.Rendering;

/// <summary>Измеренная строка текста в миллиметрах при заданном кегле.</summary>
public class MeasuredText
{
    /// <summary>Ширина строки с учётом межбуквенного интервала, мм.</summary>
    public required double WidthMm { get; init; }

    /// <summary>Расстояние от верхней границы строки до базовой линии, мм (положительное).</summary>
    public required double AscentMm { get; init; }
}

/// <summary>
/// Абстракция измерения текста. Реализация в слое приложения использует те же
/// шрифты и метрики SkiaSharp, что и предпросмотр, поэтому автоподгонка в экспорте
/// совпадает с тем, что видит пользователь.
/// </summary>
public interface ITextMeasurer
{
    /// <summary>Измерить строку при кегле <paramref name="fontSizeMm"/> (мм).</summary>
    MeasuredText Measure(string text, TextSettings settings, double fontSizeMm);
}

/// <summary>
/// Резервный измеритель для сценариев без графического слоя (тесты, консоль).
/// Даёт приблизительные метрики, достаточные для расчёта раскладки.
/// </summary>
public class FallbackTextMeasurer : ITextMeasurer
{
    public static readonly FallbackTextMeasurer Instance = new();

    public MeasuredText Measure(string text, TextSettings settings, double fontSizeMm)
    {
        var count = text?.Length ?? 0;
        var size = Math.Max(0.01, fontSizeMm);
        var spacing = count > 1 ? Math.Max(0, settings.LetterSpacing) * (count - 1) : 0;
        return new MeasuredText
        {
            WidthMm = Math.Max(0, count * size * 0.55 + spacing),
            AscentMm = size * 0.8
        };
    }
}
