namespace Lumyrix.Core;

/// <summary>
/// Применяет состояние к экрану. Яркость, температура, контраст и гамма — через гамма-рампу видеокарты;
/// насыщенность, оттенок, фильтры и инверсия — через полноэкранную цветовую матрицу Windows (Magnification API).
/// Если Windows отклоняет гамма-рампу (ограничение диапазона), яркость и температура переносятся в матрицу.
/// </summary>
public sealed class DisplayEngine : IDisposable
{
    public ApplyMethod Method = ApplyMethod.Auto;

    /// <summary>Как применено последнее состояние: gamma, hybrid, matrix, failed.</summary>
    public string Route { get; private set; } = "gamma";
    public bool MagAvailable { get; private set; } = true;

    string _target = "";
    bool _magInit;
    float[]? _lastMag;
    ushort[]? _lastRamp;
    bool _lastRampOk = true;

    /// <summary>Имя устройства (\\.\DISPLAY1) или пусто — все мониторы.</summary>
    public string Target
    {
        get => _target;
        set
        {
            if (_target == value) return;
            if (_lastRamp != null)
                WriteRamp(ColorMath.IdentityRamp(), string.IsNullOrEmpty(_target) ? AllDisplays() : [_target]);
            _target = value ?? "";
            _lastRamp = null;
        }
    }

    /// <summary>
    /// Windows по умолчанию принимает только «мягкие» гамма-рампы. Если диапазон ограничен, яркость,
    /// температура, каналы и контраст всегда идут через цветовую матрицу, а рампа отвечает только за гамму.
    /// Способ не переключается на лету — иначе на границе (≈50% яркости, ≈3200 K) экран на кадр
    /// возвращался к исходному виду и вспыхивал белым.
    /// </summary>
    public bool GammaLimited { get; private set; } = !AppSettings.GammaRangeUnlocked();

    /// <summary>Заново определить ограничение (после снятия ограничения или смены способа).</summary>
    public void ResetProbe() => GammaLimited = !AppSettings.GammaRangeUnlocked();

    public void Apply(ColorState s, float[] style, bool force = false)
    {
        // Windows может сбросить матрицу после сна или переподключения монитора.
        if (force) _lastMag = null;
        var mul = ColorMath.ChannelMul(s);
        double g = s.Gamma / 100.0, c = s.Contrast / 100.0;

        // Полное затемнение: чёрная матрица поверх всего, гамму не трогаем
        // (на выходе из темноты сначала вернётся рампа, потом снимется матрица — без белой вспышки).
        if (s.Brightness == 0)
        {
            Route = SetMatrix(ColorMath.Scale([0, 0, 0])) ? "matrix" : "failed";
            return;
        }

        if (Method == ApplyMethod.Gamma)
        {
            var ok = SetRamp(ColorMath.Ramp(g, c, mul), force);
            Route = SetMatrix(style) && ok ? "gamma" : "failed";
            return;
        }

        if (Method == ApplyMethod.Auto && !GammaLimited)
        {
            if (SetRamp(ColorMath.Ramp(g, c, mul), force))
            {
                Route = SetMatrix(style) ? "gamma" : "failed";
                return;
            }
            // Рампа отклонена: дальше работаем только через матрицу (без возврата, пока не снимут ограничение)
            GammaLimited = true;
        }

        // Матричный путь. Сначала матрица, потом рампа: в момент перехода экран может быть
        // на мгновение «дважды затемнён», но никогда не возвращается к полной яркости.
        var matrix = ColorMath.Mul(ColorMath.Mul(style, ColorMath.Contrast(c)), ColorMath.Scale(mul));
        var matrixOk = SetMatrix(matrix);
        if (!SetRamp(ColorMath.Ramp(g, 1, ColorMath.One), force)) SetRamp(ColorMath.IdentityRamp(), force);
        Route = !matrixOk ? "failed" : Method == ApplyMethod.Matrix ? "matrix" : "hybrid";
    }

    /// <summary>Повторно записать гамму (Windows иногда сбрасывает её). Ничего не делает, если гамма не изменена.</summary>
    public void Reapply()
    {
        if (_lastRamp is null || !_lastRampOk || _lastRamp.AsSpan().SequenceEqual(ColorMath.IdentityRamp())) return;
        var targets = string.IsNullOrEmpty(_target) ? AllDisplays() : [_target];
        WriteRamp(_lastRamp, targets);
    }

    bool SetMatrix(float[] m)
    {
        var identity = ColorMath.IsIdentity(m);
        if (identity && !_magInit) return true;
        if (!_magInit)
        {
            try { _magInit = Native.MagInitialize(); } catch { _magInit = false; }
            if (!_magInit) { MagAvailable = false; return false; }
        }
        if (ColorMath.Same(_lastMag, m)) return true;
        bool ok;
        try { ok = Native.MagSetFullscreenColorEffect(m); } catch { ok = false; }
        MagAvailable = ok;
        if (ok) { _lastMag = (float[])m.Clone(); _hwMagWhite = Math.Clamp(m[0] + m[5] + m[10] + m[20], 0, 1); TraceState("matrix"); }
        return ok;
    }

    bool SetRamp(ushort[] ramp, bool force)
    {
        if (!force && _lastRampOk && _lastRamp is not null && _lastRamp.AsSpan().SequenceEqual(ramp)) return true;
        var targets = string.IsNullOrEmpty(_target) ? AllDisplays() : [_target];
        _lastRampOk = WriteRamp(ramp, targets);
        _lastRamp = ramp;
        if (_lastRampOk) { _hwRampWhite = ramp[255] / 65535.0; TraceState("ramp"); }
        return _lastRampOk;
    }

    // ---- Служебный журнал для проверки вспышек (включается переменной LUMYRIX_TRACE=путь) ----
    static readonly string? TracePath = Environment.GetEnvironmentVariable("LUMYRIX_TRACE");
    double _hwRampWhite = 1, _hwMagWhite = 1;

    void TraceState(string what)
    {
        if (TracePath is null) return;
        try { File.AppendAllText(TracePath, $"{Environment.TickCount64};{what};{_hwRampWhite * _hwMagWhite:0.000}\n"); } catch { }
    }

    static string[] AllDisplays() => Screen.AllScreens.Select(s => s.DeviceName).ToArray();

    static bool WriteRamp(ushort[] ramp, IEnumerable<string> devices)
    {
        var ok = true;
        var any = false;
        foreach (var d in devices)
        {
            var hdc = Native.CreateDC(d, null, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero) { ok = false; continue; }
            try { ok &= Native.SetDeviceGammaRamp(hdc, ramp); any = true; }
            finally { Native.DeleteDC(hdc); }
        }
        return ok && any;
    }

    /// <summary>Вернуть экран к исходному виду.</summary>
    public void Reset()
    {
        WriteRamp(ColorMath.IdentityRamp(), string.IsNullOrEmpty(_target) ? AllDisplays() : [_target]);
        _lastRamp = null;
        if (_magInit) SetMatrix(ColorMath.Identity());
    }

    /// <summary>Аварийный сброс гаммы (при сбое программы).</summary>
    public static void EmergencyReset()
    {
        try { Native.MagSetFullscreenColorEffect(ColorMath.Identity()); } catch { }
        try { WriteRamp(ColorMath.IdentityRamp(), AllDisplays()); } catch { }
    }

    public void Dispose()
    {
        if (_magInit)
        {
            try { Native.MagSetFullscreenColorEffect(ColorMath.Identity()); Native.MagUninitialize(); } catch { }
            _magInit = false;
        }
    }
}
