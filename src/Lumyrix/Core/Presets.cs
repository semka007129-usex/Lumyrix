namespace Lumyrix.Core;

public enum PresetGroup { Basic, Comfort, Creative, Access }

/// <summary>Готовый режим экрана.</summary>
public sealed class Preset
{
    public required string Id;
    public required PresetGroup Group;
    public required string Ru, En, DescRu, DescEn;
    public required Color C1, C2;
    public required ColorState State;
    /// <summary>false — режим не трогает текущую яркость пользователя.</summary>
    public bool SetsBrightness;
    /// <summary>Для режимов дальтонизма — фильтр симуляции (для проверки дизайна).</summary>
    public FilterKind SimFilter = FilterKind.None;

    public string Name => Loc.En ? En : Ru;
    public string Desc => Loc.En ? DescEn : DescRu;
}

public static class Presets
{
    static Preset P(string id, PresetGroup g, string ru, string en, string dru, string den, string c1, string c2,
        Action<ColorState>? setup = null, FilterKind sim = FilterKind.None)
    {
        var s = new ColorState();
        setup?.Invoke(s);
        return new Preset
        {
            Id = id, Group = g, Ru = ru, En = en, DescRu = dru, DescEn = den,
            C1 = ColorTranslator.FromHtml(c1), C2 = ColorTranslator.FromHtml(c2),
            State = s, SetsBrightness = s.Brightness != 100, SimFilter = sim,
        };
    }

    public static readonly Preset[] All =
    [
        // ---- Основные ----
        P("normal", PresetGroup.Basic, "Обычный", "Normal", "Исходные цвета без изменений", "Original colors, no changes", "#E8ECF5", "#9AA6C0"),
        P("night", PresetGroup.Basic, "Ночной", "Night", "Тёплый свет и мягкая яркость", "Warm light, softer brightness", "#FF9A4D", "#5B3A8C",
            s => { s.Temperature = 3400; s.Brightness = 75; }),
        P("warm", PresetGroup.Basic, "Тёплый", "Warm", "Уютный тёплый оттенок", "Cozy warm tint", "#FFC27A", "#FF8A4D",
            s => s.Temperature = 4700),
        P("cool", PresetGroup.Basic, "Холодный", "Cool", "Свежий голубоватый оттенок", "Fresh bluish tint", "#BFE0FF", "#4D8CFF",
            s => s.Temperature = 8200),
        P("dim", PresetGroup.Basic, "Приглушённый", "Dimmed", "Тусклее, без смены цвета", "Dimmer, same colors", "#8C93A8", "#3A3F52",
            s => s.Brightness = 55),
        P("vivid", PresetGroup.Basic, "Сочный", "Vivid", "Насыщенные яркие цвета", "Saturated punchy colors", "#FF4D8C", "#4DD2FF",
            s => { s.Saturation = 135; s.Contrast = 108; }),

        // ---- Комфорт для глаз ----
        P("reading", PresetGroup.Comfort, "Чтение", "Reading", "Как бумага: тёплый и спокойный", "Paper-like, calm and warm", "#F5E6C8", "#C8A878",
            s => { s.Temperature = 4600; s.Saturation = 70; s.Contrast = 104; }),
        P("eyecare", PresetGroup.Comfort, "Забота о глазах", "Eye care", "Меньше синего и бликов", "Less blue light and glare", "#FFD9A8", "#8CC8A0",
            s => { s.Temperature = 5200; s.Brightness = 85; s.Contrast = 95; }),
        P("office", PresetGroup.Comfort, "Офис", "Office", "Чёткий текст, лёгкое тепло", "Crisp text, slight warmth", "#F0F0F0", "#B0B8C8",
            s => { s.Temperature = 5600; s.Contrast = 106; }),
        P("candle", PresetGroup.Comfort, "Свеча", "Candlelight", "Очень тёплый свет перед сном", "Very warm light before sleep", "#FF8C1A", "#6B2A0A",
            s => { s.Temperature = 1900; s.Brightness = 60; }),
        P("sunset", PresetGroup.Comfort, "Закат", "Sunset", "Золотой вечерний свет", "Golden evening light", "#FFB347", "#FF5E62",
            s => { s.Temperature = 2900; s.Saturation = 112; s.Brightness = 85; }),
        P("rednight", PresetGroup.Comfort, "Красная ночь", "Red night", "Сохраняет ночное зрение", "Preserves night vision", "#FF3030", "#400000",
            s => { s.Filter = FilterKind.RedNight; s.Brightness = 55; }),
        P("eco", PresetGroup.Comfort, "Экономия", "Power saver", "Меньше яркость и насыщенность", "Lower brightness and saturation", "#9CD67A", "#3F7A3A",
            s => { s.Brightness = 60; s.Temperature = 5800; s.Saturation = 90; }),

        // ---- Креативные ----
        P("cinema", PresetGroup.Creative, "Кино", "Cinema", "Глубокие тени, киношный контраст", "Deep shadows, filmic contrast", "#2B2B40", "#D4A24D",
            s => { s.Temperature = 6000; s.Contrast = 112; s.Gamma = 90; s.Saturation = 108; }),
        P("gaming", PresetGroup.Creative, "Игры", "Gaming", "Видно врагов в тени", "Spot enemies in the shadows", "#7CFF4D", "#4D7CFF",
            s => { s.Contrast = 115; s.Saturation = 125; s.Gamma = 115; }),
        P("arctic", PresetGroup.Creative, "Арктика", "Arctic", "Ледяной холодный тон", "Icy cold tone", "#E0F7FF", "#3FA9D9",
            s => { s.Temperature = 9500; s.Saturation = 85; s.Contrast = 104; }),
        P("neon", PresetGroup.Creative, "Неон", "Neon", "Кислотная насыщенность", "Acid-level saturation", "#FF00D4", "#00FFE1",
            s => { s.Saturation = 175; s.Contrast = 112; }),
        P("mono", PresetGroup.Creative, "Монохром", "Monochrome", "Чёрно-белый экран", "Black and white screen", "#FFFFFF", "#202020",
            s => s.Filter = FilterKind.Grayscale),
        P("noir", PresetGroup.Creative, "Нуар", "Noir", "Контрастное ч/б кино", "High-contrast b&w film", "#D0D0D0", "#000000",
            s => { s.Filter = FilterKind.Grayscale; s.Contrast = 135; s.Gamma = 90; }),
        P("sepia", PresetGroup.Creative, "Сепия", "Sepia", "Старая фотография", "Old photograph", "#E0C090", "#704214",
            s => s.Filter = FilterKind.Sepia),
        P("polaroid", PresetGroup.Creative, "Полароид", "Polaroid", "Плёночные цвета", "Instant-film colors", "#F2D7B5", "#6FA3A8",
            s => { s.Filter = FilterKind.Polaroid; s.Contrast = 95; s.Temperature = 5800; }),
        P("dusk", PresetGroup.Creative, "Сумерки", "Dusk", "Приглушённая лиловая дымка", "Muted lilac haze", "#B79CD9", "#3D2B5C",
            s => { s.Filter = FilterKind.Dusk; s.Brightness = 85; }),
        P("amber", PresetGroup.Creative, "Янтарь", "Amber", "Янтарный монохром для фокуса", "Amber monochrome for focus", "#FFB000", "#5A3A00",
            s => s.Filter = FilterKind.Amber),
        P("nightvision", PresetGroup.Creative, "Ночное видение", "Night vision", "Зелёный прибор ночного видения", "Green night-vision scope", "#5CFF5C", "#003A00",
            s => s.Filter = FilterKind.NightVision),
        P("cyano", PresetGroup.Creative, "Цианотипия", "Cyanotype", "Синий чертёж", "Blueprint blue", "#7FC8FF", "#002A5C",
            s => s.Filter = FilterKind.Cyanotype),
        P("alien", PresetGroup.Creative, "Другая планета", "Alien world", "Сдвиг всех оттенков", "All hues shifted", "#7CFFB2", "#B24DFF",
            s => s.Hue = 150),
        P("invert", PresetGroup.Creative, "Инверсия", "Inverted", "Негатив: светлое становится тёмным", "Negative: light turns dark", "#000000", "#FFFFFF",
            s => s.Invert = true),

        // ---- Для дальтоников ----
        P("protan", PresetGroup.Access, "Протанопия", "Protanopia", "Слабое восприятие красного", "Weak red perception", "#FF4040", "#40A0FF",
            s => s.Filter = FilterKind.ProtanCorrect, FilterKind.ProtanSim),
        P("deutan", PresetGroup.Access, "Дейтеранопия", "Deuteranopia", "Слабое восприятие зелёного", "Weak green perception", "#40D040", "#D040D0",
            s => s.Filter = FilterKind.DeutanCorrect, FilterKind.DeutanSim),
        P("tritan", PresetGroup.Access, "Тританопия", "Tritanopia", "Слабое восприятие синего", "Weak blue perception", "#4060FF", "#FFD040",
            s => s.Filter = FilterKind.TritanCorrect, FilterKind.TritanSim),
        P("achroma", PresetGroup.Access, "Ахроматопсия", "Achromatopsia", "Контрастное ч/б без цвета", "High-contrast grayscale", "#F0F0F0", "#303030",
            s => { s.Filter = FilterKind.Grayscale; s.Contrast = 125; }, FilterKind.Grayscale),
        P("contrast", PresetGroup.Access, "Высокий контраст", "High contrast", "Для слабого зрения", "For low vision", "#FFFF00", "#000000",
            s => { s.Contrast = 140; s.Saturation = 120; }),
    ];

    public static Preset? Get(string? id) => All.FirstOrDefault(p => p.Id == id);
}
