using Microsoft.Win32;

namespace Lumyrix.UI;

/// <summary>Цвета, шрифты и масштаб интерфейса.</summary>
public static class Theme
{
    public static float Scale = 1f;
    public static bool Dark = true;

    public static Color Bg, Side, Card, CardHover, Border, Fg, Dim, Muted, Track, Danger, Success, Accent, AccentFg;

    public static readonly (string Id, Color Color, string Ru, string En)[] Accents =
    [
        ("violet", ColorTranslator.FromHtml("#B1A1FF"), "Фиалка", "Violet"),
        ("amber", ColorTranslator.FromHtml("#FFA94D"), "Янтарь", "Amber"),
        ("cyan", ColorTranslator.FromHtml("#33C3F0"), "Лазурь", "Azure"),
        ("pink", ColorTranslator.FromHtml("#FF6BB0"), "Фуксия", "Fuchsia"),
        ("green", ColorTranslator.FromHtml("#3DD68C"), "Мята", "Mint"),
    ];

    public static int D(double v) => (int)Math.Round(v * Scale);

    public static bool SystemIsDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return true; }
    }

    public static void Apply(string theme, string accent)
    {
        Dark = theme switch { "light" => false, "system" => SystemIsDark(), _ => true };
        Accent = Accents.FirstOrDefault(a => a.Id == accent).Color;
        if (Accent.IsEmpty) Accent = Accents[0].Color;
        AccentFg = Color.FromArgb(26, 25, 30);
        if (!Dark)
        {
            Accent = Mix(Accent, Color.Black, 0.43);
            AccentFg = Color.White;
        }
        Danger = ColorTranslator.FromHtml("#FF5C6C");
        Success = ColorTranslator.FromHtml("#3DD68C");
        if (Dark)
        {
            Bg = ColorTranslator.FromHtml("#292929");
            Side = ColorTranslator.FromHtml("#212223");
            Card = ColorTranslator.FromHtml("#303031");
            CardHover = ColorTranslator.FromHtml("#434345");
            Border = ColorTranslator.FromHtml("#414143");
            Fg = ColorTranslator.FromHtml("#F4F4F4");
            Dim = ColorTranslator.FromHtml("#C4C4C7");
            Muted = ColorTranslator.FromHtml("#A9A9AE");
            Track = ColorTranslator.FromHtml("#525256");
        }
        else
        {
            Bg = ColorTranslator.FromHtml("#F3F4F8");
            Side = ColorTranslator.FromHtml("#FFFFFF");
            Card = ColorTranslator.FromHtml("#FFFFFF");
            CardHover = ColorTranslator.FromHtml("#EEF0F6");
            Border = ColorTranslator.FromHtml("#DDE1EA");
            Fg = ColorTranslator.FromHtml("#1A1D26");
            Dim = ColorTranslator.FromHtml("#596075");
            Muted = ColorTranslator.FromHtml("#646B7D");
            Track = ColorTranslator.FromHtml("#DCE0EA");
        }
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // ---- Шрифты ----
    static readonly Dictionary<string, Font> Fonts = [];
    public static Font F(float size, bool semibold = false, bool bold = false)
    {
        var key = $"{size}|{semibold}|{bold}";
        if (Fonts.TryGetValue(key, out var f)) return f;
        f = semibold
            ? new Font("Segoe UI Semibold", size, FontStyle.Regular)
            : new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
        return Fonts[key] = f;
    }

    static string? _iconFamily;
    public static string IconFamily => _iconFamily ??= new System.Drawing.Text.InstalledFontCollection()
        .Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public static Font Icon(float size)
    {
        var key = $"icon|{size}";
        if (Fonts.TryGetValue(key, out var f)) return f;
        return Fonts[key] = new Font(IconFamily, size);
    }
}

/// <summary>Глифы Segoe Fluent Icons / MDL2.</summary>
public static class Glyph
{
    public const string Sun = "", Palette = "", Equalizer = "", Clock = "",
        Settings = "", Info = "", Reset = "", Add = "", Delete = "",
        Moon = "", Monitor = "", Eye = "", Minus = "", Plus = "",
        Folder = "", Shield = "", Keyboard = "", Power = "", Play = "",
        Link = "", Copy = "", Doc = "", Close = "", Save = "", Star = "";
}
