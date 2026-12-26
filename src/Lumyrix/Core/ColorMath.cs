namespace Lumyrix.Core;

/// <summary>
/// Цветовая математика. Матрицы 5×5 — в формате Magnification API (вектор-строка):
/// [r g b a 1] × M. Элемент M[i,j] — вклад входного канала i в выходной канал j, строка 4 — смещение.
/// </summary>
public static class ColorMath
{
    public static readonly double[] One = [1, 1, 1];
    const double Lr = 0.2126, Lg = 0.7152, Lb = 0.0722;

    public static float[] Identity()
    {
        var m = new float[25];
        for (var i = 0; i < 5; i++) m[i * 6] = 1;
        return m;
    }

    public static float[] Mul(float[] a, float[] b)
    {
        var r = new float[25];
        for (var i = 0; i < 5; i++)
            for (var j = 0; j < 5; j++)
            {
                float s = 0;
                for (var k = 0; k < 5; k++) s += a[i * 5 + k] * b[k * 5 + j];
                r[i * 5 + j] = s;
            }
        return r;
    }

    public static float[] Lerp(float[] a, float[] b, double t)
    {
        var r = new float[25];
        for (var i = 0; i < 25; i++) r[i] = (float)(a[i] + (b[i] - a[i]) * t);
        return r;
    }

    public static bool IsIdentity(float[] m, float eps = 1e-4f)
    {
        var id = Identity();
        for (var i = 0; i < 25; i++) if (Math.Abs(m[i] - id[i]) > eps) return false;
        return true;
    }

    public static bool Same(float[]? a, float[]? b, float eps = 1e-5f)
    {
        if (a is null || b is null) return false;
        for (var i = 0; i < 25; i++) if (Math.Abs(a[i] - b[i]) > eps) return false;
        return true;
    }

    /// <summary>Из матрицы 3×3 в привычной записи (out = C·in, построчно) с необязательным смещением.</summary>
    public static float[] FromColumn(double[] c, double ro = 0, double go = 0, double bo = 0)
    {
        var m = Identity();
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                m[i * 5 + j] = (float)c[j * 3 + i];
        m[20] = (float)ro; m[21] = (float)go; m[22] = (float)bo;
        return m;
    }

    public static float[] Scale(double[] mul)
    {
        var m = Identity();
        m[0] = (float)mul[0]; m[6] = (float)mul[1]; m[12] = (float)mul[2];
        return m;
    }

    public static float[] Contrast(double c)
    {
        var m = Scale([c, c, c]);
        var o = (float)(0.5 * (1 - c));
        m[20] = o; m[21] = o; m[22] = o;
        return m;
    }

    public static float[] Saturation(double s) => FromColumn(
    [
        Lr + (1 - Lr) * s, Lg * (1 - s), Lb * (1 - s),
        Lr * (1 - s), Lg + (1 - Lg) * s, Lb * (1 - s),
        Lr * (1 - s), Lg * (1 - s), Lb + (1 - Lb) * s,
    ]);

    public static float[] HueRotate(double deg)
    {
        var a = deg * Math.PI / 180;
        double c = Math.Cos(a), s = Math.Sin(a);
        return FromColumn(
        [
            0.213 + c * 0.787 - s * 0.213, 0.715 - c * 0.715 - s * 0.715, 0.072 - c * 0.072 + s * 0.928,
            0.213 - c * 0.213 + s * 0.143, 0.715 + c * 0.285 + s * 0.140, 0.072 - c * 0.072 - s * 0.283,
            0.213 - c * 0.213 - s * 0.787, 0.715 - c * 0.715 + s * 0.715, 0.072 + c * 0.928 + s * 0.072,
        ]);
    }

    public static float[] Invert()
    {
        var m = Scale([-1, -1, -1]);
        m[20] = 1; m[21] = 1; m[22] = 1;
        return m;
    }

    // Модель цветовосприятия Machado et al. (2009), полная тяжесть.
    static readonly double[] ProtanSim = [0.152286, 1.052583, -0.204868, 0.114503, 0.786281, 0.099216, -0.003882, -0.048116, 1.051998];
    static readonly double[] DeutanSim = [0.367322, 0.860646, -0.227968, 0.280085, 0.672501, 0.047413, -0.011820, 0.042940, 0.968881];
    static readonly double[] TritanSim = [1.255528, -0.076749, -0.178779, -0.078411, 0.930809, 0.147602, 0.004733, 0.691367, 0.303900];

    // Перенос «потерянной» информации в различимые каналы (дальтонизация).
    static readonly double[] ShiftRG = [0, 0, 0, 0.7, 1, 0, 0.7, 0, 1];
    static readonly double[] ShiftBY = [1, 0, 0.7, 0, 1, 0.7, 0, 0, 0];

    static double[] Mul3(double[] a, double[] b)
    {
        var r = new double[9];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        return r;
    }

    static double[] Daltonize(double[] sim, double[] shift)
    {
        double[] id = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        var err = new double[9];
        for (var i = 0; i < 9; i++) err[i] = id[i] - sim[i];
        var corr = Mul3(shift, err);
        for (var i = 0; i < 9; i++) corr[i] += id[i];
        return corr;
    }

    static double[] Mono(double r, double g, double b) =>
        [Lr * r, Lg * r, Lb * r, Lr * g, Lg * g, Lb * g, Lr * b, Lg * b, Lb * b];

    public static float[] Filter(FilterKind k) => k switch
    {
        FilterKind.ProtanCorrect => FromColumn(Daltonize(ProtanSim, ShiftRG)),
        FilterKind.DeutanCorrect => FromColumn(Daltonize(DeutanSim, ShiftRG)),
        FilterKind.TritanCorrect => FromColumn(Daltonize(TritanSim, ShiftBY)),
        FilterKind.ProtanSim => FromColumn(ProtanSim),
        FilterKind.DeutanSim => FromColumn(DeutanSim),
        FilterKind.TritanSim => FromColumn(TritanSim),
        FilterKind.Grayscale => FromColumn(Mono(1, 1, 1)),
        FilterKind.Sepia => FromColumn([0.393, 0.769, 0.189, 0.349, 0.686, 0.168, 0.272, 0.534, 0.131]),
        FilterKind.RedNight => FromColumn(Mono(1, 0, 0)),
        FilterKind.NightVision => FromColumn(Mono(0.18, 1.1, 0.25)),
        FilterKind.Amber => FromColumn(Mono(1.05, 0.72, 0.18)),
        FilterKind.Cyanotype => FromColumn(Mono(0.22, 0.62, 1.1)),
        FilterKind.Polaroid => FromColumn([1.438, -0.062, -0.062, -0.122, 1.378, -0.122, -0.016, -0.016, 1.483], -0.03, 0.05, -0.02),
        FilterKind.Dusk => FromColumn([0.9, 0.1, 0.05, 0.05, 0.75, 0.1, 0.1, 0.15, 0.85], 0.02, 0, 0.04),
        _ => Identity(),
    };

    /// <summary>Матрица «стиля»: насыщенность → оттенок → фильтр → инверсия.</summary>
    public static float[] StyleMatrix(ColorState s)
    {
        var m = Identity();
        if (s.Saturation != 100) m = Mul(m, Saturation(s.Saturation / 100.0));
        if (s.Hue != 0) m = Mul(m, HueRotate(s.Hue));
        if (s.Filter != FilterKind.None && s.FilterStrength > 0)
            m = Mul(m, Lerp(Identity(), Filter(s.Filter), s.FilterStrength / 100.0));
        if (s.Invert) m = Mul(m, Invert());
        return m;
    }

    /// <summary>Множители RGB для цветовой температуры (нормированы: 6500 K = белый).</summary>
    public static double[] TemperatureMul(int kelvin)
    {
        static double[] Raw(double k)
        {
            var t = k / 100.0;
            double r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
            double g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661 : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
            double b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
            return [Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255)];
        }
        if (kelvin == 6500) return [1, 1, 1];
        var x = Raw(kelvin);
        var n = Raw(6500);
        double[] m = [x[0] / n[0], x[1] / n[1], x[2] / n[2]];
        var max = Math.Max(m[0], Math.Max(m[1], m[2]));
        return [m[0] / max, m[1] / max, Math.Max(0.04, m[2] / max)];
    }

    public static double[] ChannelMul(ColorState s)
    {
        var t = TemperatureMul(s.Temperature);
        var b = s.Brightness / 100.0;
        return [t[0] * s.Red / 100.0 * b, t[1] * s.Green / 100.0 * b, t[2] * s.Blue / 100.0 * b];
    }

    /// <summary>Гамма-рампа 3×256 для SetDeviceGammaRamp.</summary>
    public static ushort[] Ramp(double gamma, double contrast, double[] mul)
    {
        var r = new ushort[768];
        for (var c = 0; c < 3; c++)
            for (var i = 0; i < 256; i++)
            {
                var v = i / 255.0;
                if (gamma != 1) v = Math.Pow(v, 1 / gamma);
                if (contrast != 1) v = (v - 0.5) * contrast + 0.5;
                v = Math.Clamp(v, 0, 1) * mul[c];
                r[c * 256 + i] = (ushort)Math.Round(Math.Clamp(v, 0, 1) * 65535);
            }
        return r;
    }

    public static ushort[] IdentityRamp() => Ramp(1, 1, One);
}
