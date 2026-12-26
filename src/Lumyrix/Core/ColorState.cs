namespace Lumyrix.Core;

/// <summary>Цветовые фильтры, применяемые через цветовую матрицу.</summary>
public enum FilterKind
{
    None,
    ProtanCorrect, DeutanCorrect, TritanCorrect,
    ProtanSim, DeutanSim, TritanSim,
    Grayscale, Sepia, RedNight, NightVision, Amber, Cyanotype, Polaroid, Dusk,
}

/// <summary>Способ применения настроек.</summary>
public enum ApplyMethod { Auto, Gamma, Matrix }

/// <summary>Полное описание того, как должен выглядеть экран.</summary>
public sealed class ColorState
{
    public int Brightness = 100;     // 0..100 % (ниже 10 — режим ночной работы ПК, 0 — чёрный экран)
    public int Temperature = 6500;   // 1900..10000 K
    public int Contrast = 100;       // 50..150 %
    public int Gamma = 100;          // 50..250 (×0.01)
    public int Saturation = 100;     // 0..200 %
    public int Hue;                  // -180..180°
    public int Red = 100, Green = 100, Blue = 100; // 0..100 %
    public bool Invert;
    public FilterKind Filter;
    public int FilterStrength = 100; // 0..100 %

    public ColorState Clone() => (ColorState)MemberwiseClone();

    public bool IsNeutral =>
        Brightness == 100 && Temperature == 6500 && Contrast == 100 && Gamma == 100 &&
        Saturation == 100 && Hue == 0 && Red == 100 && Green == 100 && Blue == 100 &&
        !Invert && (Filter == FilterKind.None || FilterStrength == 0);

    public void Sanitize()
    {
        Brightness = Math.Clamp(Brightness, 0, 100);
        Temperature = Math.Clamp(Temperature, 1900, 10000);
        Contrast = Math.Clamp(Contrast, 50, 150);
        Gamma = Math.Clamp(Gamma, 50, 250);
        Saturation = Math.Clamp(Saturation, 0, 200);
        Hue = Math.Clamp(Hue, -180, 180);
        Red = Math.Clamp(Red, 0, 100);
        Green = Math.Clamp(Green, 0, 100);
        Blue = Math.Clamp(Blue, 0, 100);
        FilterStrength = Math.Clamp(FilterStrength, 0, 100);
        if (!Enum.IsDefined(Filter)) Filter = FilterKind.None;
    }

    /// <summary>Плавный переход числовых параметров; дискретные берутся из конечного состояния.</summary>
    public static ColorState Lerp(ColorState a, ColorState b, double t)
    {
        int L(int x, int y) => (int)Math.Round(x + (y - x) * t);
        var r = b.Clone();
        r.Brightness = L(a.Brightness, b.Brightness);
        r.Temperature = L(a.Temperature, b.Temperature);
        r.Contrast = L(a.Contrast, b.Contrast);
        r.Gamma = L(a.Gamma, b.Gamma);
        r.Red = L(a.Red, b.Red);
        r.Green = L(a.Green, b.Green);
        r.Blue = L(a.Blue, b.Blue);
        return r;
    }
}
