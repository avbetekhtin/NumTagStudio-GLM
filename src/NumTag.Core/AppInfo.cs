// Единый источник номера сборки NumTag Studio.
// Правило нумерации: каждая корректировка приложения получает следующий
// номер сборки (инкремент патч-части): 1.0.0 -> 1.0.1 -> 1.0.2 ...
// Обновляйте константу ниже при каждой корректировке.
namespace NumTag.Core;

public static class AppInfo
{
    /// <summary>Текущий номер сборки (обновляется при каждой корректировке).</summary>
    public const string Version = "1.0.11";

    public const string Name = "NumTag Studio";
    public const string NameRu = "Номерок Мастер";
    public const string SupportEmail = "support@numtag.example";
}
