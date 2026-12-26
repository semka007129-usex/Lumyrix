using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Lumyrix.Core;

public sealed class CustomMode
{
    public string Name = "";
    public ColorState State = new();
}

/// <summary>Настройки программы (%LocalAppData%\Lumyrix\settings.json).</summary>
public sealed class AppSettings
{
    // Интерфейс
    public string Language = "ru";
    public string Theme = "dark";     // dark | light | system
    public string Accent = "violet";  // violet | amber | cyan | pink | green

    // Запуск
    public bool Autostart;
    public bool StartMinimized;
    public bool CloseToTray = true;
    public bool RestoreOnStart = true;
    public bool ResetOnExit = true;

    // Поведение
    public bool Smooth = true;
    public int TransitionMs = 450;
    public int BrightnessStep = 5;
    public bool Hotkeys = true;
    public bool Osd = true;
    public ApplyMethod Method = ApplyMethod.Auto;
    public string Monitor = "";

    // Состояние экрана
    public bool Enabled = true;
    public ColorState Current = new();
    public string? ActivePreset = "normal";
    public bool Simulate;
    public List<CustomMode> Custom = [];

    // Расписание
    public bool ScheduleOn;
    public string NightStart = "21:00";
    public string NightEnd = "07:00";
    public int FadeMinutes = 30;
    public int NightTemp = 3400;
    public int NightBrightness = 80;

    // Полное затемнение (ночная работа ПК)
    public uint LightMods = 0x2 | 0x1;   // Ctrl + Alt
    public int LightKey = (int)Keys.B;
    public int LightReturnBrightness = 10; // яркость, которую возвращает горячая клавиша
    public int DimReturnMinutes;         // 0 — не возвращать автоматически
    public int DimReturnBrightness = 50; // яркость после возврата по таймеру
    public bool DimHideCursor = true;
    public bool DimBacklight = true;
    public bool CursorHidden;            // курсор скрыт программой (для восстановления после сбоя)

    public bool TrayHintShown;

    /// <summary>Текст сочетания клавиш, например «Ctrl + Alt + B».</summary>
    public static string HotkeyText(uint mods, int key)
    {
        var parts = new List<string>();
        if ((mods & 0x2) != 0) parts.Add("Ctrl");
        if ((mods & 0x1) != 0) parts.Add("Alt");
        if ((mods & 0x4) != 0) parts.Add("Shift");
        if ((mods & 0x8) != 0) parts.Add("Win");
        var k = (Keys)key;
        parts.Add(k switch
        {
            >= Keys.D0 and <= Keys.D9 => ((int)k - (int)Keys.D0).ToString(),
            Keys.Up => "↑", Keys.Down => "↓", Keys.Left => "←", Keys.Right => "→",
            Keys.OemPeriod => ".", Keys.Oemcomma => ",", Keys.OemMinus => "-", Keys.Oemplus => "=",
            _ => k.ToString(),
        });
        return string.Join(" + ", parts);
    }

    public string LightHotkeyText => HotkeyText(LightMods, LightKey);

    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lumyrix");
    static string FilePath => Path.Combine(DataDir, "settings.json");

    static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load() => LoadFrom(FilePath);

    internal static AppSettings LoadFrom(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
                if (s is not null)
                {
                    s.Current ??= new ColorState();
                    s.Current.Sanitize();
                    s.Custom ??= [];
                    s.Custom.RemoveAll(c => c is null || string.IsNullOrWhiteSpace(c.Name));
                    foreach (var c in s.Custom) { c.State ??= new ColorState(); c.State.Sanitize(); }
                    if (s.Language is not ("ru" or "en")) s.Language = "ru";
                    if (s.Theme is not ("dark" or "light" or "system")) s.Theme = "dark";
                    s.Accent ??= "violet";
                    s.Monitor ??= "";
                    if (!Enum.IsDefined(s.Method)) s.Method = ApplyMethod.Auto;
                    if (!TryParseTime(s.NightStart, out _)) s.NightStart = "21:00";
                    if (!TryParseTime(s.NightEnd, out _)) s.NightEnd = "07:00";
                    s.FadeMinutes = Math.Clamp(s.FadeMinutes, 0, 120);
                    s.DimReturnMinutes = Math.Clamp(s.DimReturnMinutes, 0, 600);
                    s.LightReturnBrightness = Math.Clamp(s.LightReturnBrightness, 10, 100);
                    s.DimReturnBrightness = Math.Clamp(s.DimReturnBrightness, 10, 100);
                    s.TransitionMs = Math.Clamp(s.TransitionMs, 0, 3000);
                    s.BrightnessStep = Math.Clamp(s.BrightnessStep, 1, 25);
                    s.NightTemp = Math.Clamp(s.NightTemp, 1900, 6500);
                    s.NightBrightness = Math.Clamp(s.NightBrightness, 10, 100);
                    s.LightMods &= 0xF;
                    if (s.LightMods == 0 || s.LightKey is <= 0 or > 254) { s.LightMods = 0x3; s.LightKey = (int)Keys.B; }
                    return s;
                }
            }
        }
        catch { }
        var d = new AppSettings();
        if (!System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase))
            d.Language = "en";
        return d;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }

    // ---- Автозапуск ----
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue("Lumyrix", $"\"{Environment.ProcessPath}\" --tray");
            else k.DeleteValue("Lumyrix", false);
        }
        catch { }
    }

    public static bool IsAutostart()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("Lumyrix") is string;
        }
        catch { return false; }
    }

    // ---- Ограничение диапазона гаммы Windows ----
    const string IcmKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM";

    public static bool GammaRangeUnlocked()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(IcmKey);
            return k?.GetValue("GdiIcmGammaRange") is int v && v >= 256;
        }
        catch { return false; }
    }

    // ---- Расписание ----
    public static int ParseTime(string? s) => TryParseTime(s, out var minutes) ? minutes : 0;

    static bool TryParseTime(string? s, out int minutes)
    {
        var ok = TimeOnly.TryParseExact(s, ["H:mm", "HH:mm"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var time);
        minutes = time.Hour * 60 + time.Minute;
        return ok;
    }

    /// <summary>Доля «ночи» (0..1) на текущий момент.</summary>
    public double NightFactor(DateTime now)
    {
        if (!ScheduleOn) return 0;
        var start = ParseTime(NightStart);
        var end = ParseTime(NightEnd);
        var dur = ((end - start) % 1440 + 1440) % 1440;
        if (dur == 0) dur = 1440;
        var m = ((now.Hour * 60 + now.Minute - start) % 1440 + 1440) % 1440 + now.Second / 60.0;
        if (m >= dur) return 0;
        if (FadeMinutes <= 0) return 1;
        return Math.Clamp(Math.Min(m / FadeMinutes, (dur - m) / FadeMinutes), 0, 1);
    }
}
