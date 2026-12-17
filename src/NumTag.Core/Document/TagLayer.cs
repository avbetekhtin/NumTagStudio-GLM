using System.Runtime.CompilerServices;
using System.Collections.ObjectModel;
using Newtonsoft.Json;

namespace NumTag.Core.Document;

/// <summary>
/// Назначение слоя — определяет, как экспортеры обрабатывают элементы:
/// рез, гравировка, отверстия, логотип, текст.
/// </summary>
public enum LayerKind
{
    Cut = 0,
    Engrave = 1,
    Hole = 2,
    Logo = 3,
    Text = 4
}

/// <summary>
/// Слой проекта. Каждый элемент ссылается на слой по индексу.
/// Слой задаёт имя и цвет, под которым контуры попадают в экспорт.
/// </summary>
public class TagLayer : ObservableObject
{
    private string _name = "Layer";
    private LayerKind _kind = LayerKind.Cut;
    private string _colorHex = "#1E5AFF";
    private bool _isVisible = true;
    private bool _isLocked;

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public LayerKind Kind
    {
        get => _kind;
        set => SetProperty(ref _kind, value);
    }

    public string ColorHex
    {
        get => _colorHex;
        set => SetProperty(ref _colorHex, value);
    }

    public bool IsVisible
    {
        get => _isVisible;
        set => SetProperty(ref _isVisible, value);
    }

    public bool IsLocked
    {
        get => _isLocked;
        set => SetProperty(ref _isLocked, value);
    }
}

/// <summary>Список слоёв по умолчанию (CUT/ENGRAVE/HOLE/LOGO/TEXT).</summary>
public static class LayerDefaults
{
    public static readonly IReadOnlyList<(string Name, LayerKind Kind, string Color)> Standard =
        new[]
        {
            ("CUT", LayerKind.Cut, "#FF0000"),     // красный — контур реза
            ("ENGRAVE", LayerKind.Engrave, "#0000FF"),
            ("HOLE", LayerKind.Hole, "#00AA00"),
            ("LOGO", LayerKind.Logo, "#1E5AFF"),   // синий — логотип
            ("TEXT", LayerKind.Text, "#000000")    // чёрный — номер
        };

    public static ObservableCollection<TagLayer> CreateDefault() => new(
        Standard.Select(l => new TagLayer { Name = l.Name, Kind = l.Kind, ColorHex = l.Color }));
}

/// <summary>
/// Класс ObservableObject для Core-модели (без зависимости от WPF).
/// </summary>
public abstract class ObservableObject
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        RaisePropertyChanged(propertyName);
        return true;
    }
}

public delegate void PropertyChangedEventHandler(object? sender, PropertyChangedEventArgs e);

public class PropertyChangedEventArgs : EventArgs
{
    public PropertyChangedEventArgs(string? propertyName)
    {
        PropertyName = propertyName;
    }

    public string? PropertyName { get; }
}
