namespace Lumyrix;

/// <summary>Локализация: ключ — русская строка, значение — английский перевод.</summary>
public static partial class Loc
{
    public static string Lang = "ru";
    public static bool En => Lang == "en";

    public static string T(string ru) => En && Map.TryGetValue(ru, out var en) ? en : ru;
}
