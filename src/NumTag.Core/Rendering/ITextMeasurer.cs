using NumTag.Core.Document;
using NumTag.Core.Geometry;

namespace NumTag.Core.Rendering;

/// <summary>
/// Измеренная строка текста: позиции глифов относительно базовой линии.
/// </summary>
public class MeasuredText
{
    public required string Text { get; init; }
    public required double WidthMm { get; init; }
    public required double HeightMm { get; init; }
    public required double BaselineOffsetMm { get; init; }
}

/// <summary>
/// Абстракция измерения текста (реализация — SkiaSharp в слое приложения).
/// Нужна Core для автоподгонки текста и расчёта компоновки.
/// </summary>
public interface ITextMeasurer
{
    MeasuredText Measure(string text, TextSettings settings, double maxWidthMm);
}

/// <summary>
/// Пробуем измерить текст через рендерер, если недоступен — грубая оценка.
/// </summary>
public class FallbackTextMeasurer : ITextMeasurer
{
    public static readonly FallbackTextMeasurer Instance = new();

    public MeasuredText Measure(string text, TextSettings settings, double maxWidthMm)
    {
        // Грубая оценка: средняя ширина символа 0.55 от кегля
        var ch = text.Length > 0 ? text : "0";
        var width = ch.Length * settings.SizeMm * 0.55;
        return new MeasuredText
        {
            Text = text,
            WidthMm = width,
            HeightMm = settings.SizeMm * 1.2,
            BaselineOffsetMm = settings.SizeMm * 0.8
        };
    }
}
