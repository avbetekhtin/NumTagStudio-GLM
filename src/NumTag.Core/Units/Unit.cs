namespace NumTag.Core.Units;

/// <summary>Единицы измерения проекта.</summary>
public enum UnitSystem
{
    Millimeters,
    Inches
}

/// <summary>Утилиты конвертации единиц.</summary>
public static class UnitsHelper
{
    public const double MmPerInch = 25.4;
    public const double PtPerMm = 72.0 / 25.4; // PDF points

    /// <summary>Конвертирует значение из одной системы единиц в базовую (мм).</summary>
    public static double ToMm(double value, UnitSystem unit) => unit switch
    {
        UnitSystem.Inches => value * MmPerInch,
        _ => value
    };

    /// <summary>Конвертирует значение из базовой (мм) в указанную систему.</summary>
    public static double FromMm(double mm, UnitSystem unit) => unit switch
    {
        UnitSystem.Inches => mm / MmPerInch,
        _ => mm
    };

    /// <summary>Символ единицы для отображения в UI.</summary>
    public static string Suffix(UnitSystem unit) => unit == UnitSystem.Inches ? "\"" : "мм";
}
