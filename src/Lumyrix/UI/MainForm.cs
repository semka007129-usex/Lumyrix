using System.Diagnostics;
using Microsoft.Win32;
using static Lumyrix.UI.Theme;
using static Lumyrix.Loc;

namespace Lumyrix.UI;

public sealed class MainForm : Form
{
    readonly AppSettings S;
    readonly DisplayEngine _engine = new();
    readonly HardwareBrightness _hw = new();
    readonly bool _startHidden;
    bool _exiting, _updating, _shownOnce;

    NotifyIcon _tray = null!;
    readonly Icon _icon;
    readonly Image? _logo;
    Panel _sidebar = null!, _header = null!, _host = null!;
    Label _title = null!, _sub = null!, _status = null!;
    ToggleSwitch _master = null!;
    Label _masterLabel = null!;
    readonly Dictionary<string, FlatButton> _nav = [];
    string _page = "display";
    readonly List<Action> _refresh = [];
    readonly List<(ModeTile Tile, string Id)> _tiles = [];
    Action? _hwRefresh, _routeRefresh, _schedRefresh;
    OsdForm? _osd;

    readonly System.Windows.Forms.Timer _anim = new() { Interval = 15 };
    readonly System.Windows.Forms.Timer _reapply = new() { Interval = 4000 };
    readonly System.Windows.Forms.Timer _sched = new() { Interval = 15000 };
    readonly System.Windows.Forms.Timer _save = new() { Interval = 700 };
    readonly System.Windows.Forms.Timer _preview = new() { Interval = 5000 };

    ColorState _shown = new();
    float[] _shownStyle = ColorMath.Identity();
    ColorState _from = new(), _to = new();
    float[] _fromStyle = ColorMath.Identity(), _toStyle = ColorMath.Identity();
    long _animT0;
    double _nightFactor;
    bool _previewNight;
    ColorState? _beforeNight;
    string? _beforeNightPreset;
    ColorState? _beforeAccess;
    string? _beforeAccessPreset;

    static readonly (string Id, string Glyph, string Ru)[] NavItems =
    [
        ("display", Glyph.Sun, "Экран"),
        ("modes", Glyph.Palette, "Режимы"),
        ("color", Glyph.Equalizer, "Тонкая настройка"),
        ("schedule", Glyph.Clock, "Расписание"),
        ("settings", Glyph.Settings, "Настройки"),
    ];

    public MainForm(AppSettings settings, bool startHidden)
    {
        S = settings;
        _startHidden = startHidden;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
        Theme.Apply(S.Theme, S.Accent);

        Text = "Lumyrix";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea;
        ClientSize = new Size(D(916), Math.Min(D(608), Math.Max(D(380), area.Height - (Height - ClientSize.Height) - D(16))));
        Font = F(9.25f);
        _icon = LoadIcon();
        Icon = _icon;
        _logo = LoadLogo();

        _engine.Method = S.Method;
        _engine.Target = Screen.AllScreens.Any(s => s.DeviceName == S.Monitor) ? S.Monitor : "";
        if (!S.RestoreOnStart) { S.Current = new ColorState(); S.ActivePreset = "normal"; S.Enabled = true; }
        S.Autostart = AppSettings.IsAutostart();
        // После перезапуска не стартуем в темноте; курсор, скрытый до сбоя, возвращаем
        if (S.Current.Brightness < 10) S.Current.Brightness = 10;
        if (S.CursorHidden) { Native.RestoreSystemCursors(); S.CursorHidden = false; S.Save(); }

        _anim.Tick += (_, _) => AnimTick();
        _reapply.Tick += (_, _) => { if (!_anim.Enabled) _engine.Reapply(); };
        _sched.Tick += (_, _) => ScheduleTick();
        _save.Tick += (_, _) => { _save.Stop(); S.Save(); };
        _preview.Tick += (_, _) => { _preview.Stop(); _previewNight = false; ApplyNow(true); };

        // Register shortcuts only after restoring the safe brightness and monitor.
        _ = Handle;
        BuildTray();
        BuildUi();

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.UserPreferenceChanged += OnUserPrefChanged;
        SystemEvents.PowerModeChanged += OnPowerChanged;

        Task.Run(() =>
        {
            _hw.Detect();
            try { BeginInvoke(() => _hwRefresh?.Invoke()); } catch { }
        });
    }

    // ================= Жизненный цикл =================

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBar();
        RegisterHotkeys();
        _nightFactor = S.NightFactor(DateTime.Now);
        ApplyNow(false);
        _reapply.Start();
        _sched.Start();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!_shownOnce && _startHidden)
        {
            _shownOnce = true;
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(false);
            return;
        }
        _shownOnce = true;
        base.SetVisibleCore(value);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && S.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            if (!S.TrayHintShown)
            {
                S.TrayHintShown = true;
                S.Save();
                _tray.ShowBalloonTip(3000, "Lumyrix", T("Программа продолжает работать в трее. Щёлкните по значку, чтобы открыть."), ToolTipIcon.Info);
            }
            return;
        }
        Shutdown();
        base.OnFormClosing(e);
    }

    void Shutdown()
    {
        if (_tray is null) return;
        _exiting = true;
        _anim.Stop(); _reapply.Stop(); _sched.Stop(); _save.Stop(); _preview.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPrefChanged;
        SystemEvents.PowerModeChanged -= OnPowerChanged;
        UnregisterHotkeys();
        S.Save();
        if (S.ResetOnExit) _engine.Reset();
        RestoreAfterBlackout();
        _engine.Dispose();
        _hw.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _tray = null!;
        _osd?.Dispose();
    }

    public void ExitApp()
    {
        _exiting = true;
        Close();
        Application.Exit();
    }

    public void ShowFromTray()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    void OnDisplayChanged(object? s, EventArgs e)
    {
        BeginInvoke(() =>
        {
            if (!string.IsNullOrEmpty(_engine.Target) && !Screen.AllScreens.Any(x => x.DeviceName == _engine.Target))
                _engine.Target = "";
            _engine.Apply(_shown, _shownStyle, true);
            Task.Run(() => { _hw.Detect(); try { BeginInvoke(() => _hwRefresh?.Invoke()); } catch { } });
        });
    }

    void OnUserPrefChanged(object? s, UserPreferenceChangedEventArgs e)
    {
        if (S.Theme == "system" && e.Category == UserPreferenceCategory.General && Theme.SystemIsDark() != Theme.Dark)
            BeginInvoke(RebuildAll);
    }

    void OnPowerChanged(object? s, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) BeginInvoke(() => _engine.Apply(_shown, _shownStyle, true));
    }

    static Icon LoadIcon()
    {
        try { return Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application; }
        catch { return SystemIcons.Application; }
    }

    static Image? LoadLogo()
    {
        try
        {
            using var st = typeof(MainForm).Assembly.GetManifestResourceStream("Lumyrix.app.png");
            return st is null ? null : new Bitmap(st);
        }
        catch { return null; }
    }

    void ApplyTitleBar()
    {
        if (!IsHandleCreated) return;
        var v = Dark ? 1 : 0;
        Native.DwmSetWindowAttribute(Handle, 20, ref v, 4);
        Native.DwmSetWindowAttribute(Handle, 19, ref v, 4);
    }

    // ================= Применение =================

    ColorState Effective()
    {
        if (!S.Enabled) return new ColorState();
        var s = S.Current.Clone();
        var f = _previewNight ? 1 : _nightFactor;
        if (f > 0)
        {
            s.Temperature = (int)Math.Round(s.Temperature + (Math.Min(s.Temperature, S.NightTemp) - s.Temperature) * f);
            s.Brightness = (int)Math.Round(s.Brightness + (Math.Min(s.Brightness, S.NightBrightness) - s.Brightness) * f);
        }
        return s;
    }

    void ApplyNow(bool animate)
    {
        if (S.Enabled && S.Current.Brightness < 10 && !_lightOk)
        {
            S.Current.Brightness = 10;
            S.ActivePreset = null;
        }
        var target = Effective();
        var style = ColorMath.StyleMatrix(target);
        UpdateBlackout(target);
        UpdateDimTimer(target);
        if (animate && S.Smooth && S.TransitionMs > 0 && IsHandleCreated)
        {
            _from = _shown.Clone();
            _fromStyle = _shownStyle;
            _to = target;
            _toStyle = style;
            _animT0 = Environment.TickCount64;
            _anim.Start();
        }
        else
        {
            _anim.Stop();
            Push(target, style);
        }
    }

    void Push(ColorState s, float[] style)
    {
        _shown = s;
        _shownStyle = style;
        _engine.Apply(s, style);
        _routeRefresh?.Invoke();
    }

    void AnimTick()
    {
        var t = Math.Clamp((Environment.TickCount64 - _animT0) / (double)S.TransitionMs, 0, 1);
        var e = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
        Push(ColorState.Lerp(_from, _to, e), ColorMath.Lerp(_fromStyle, _toStyle, e));
        if (t >= 1) _anim.Stop();
    }

    void ScheduleTick()
    {
        // Таймер возврата яркости после затемнения
        if (_dimDeadline is { } dl && DateTime.Now >= dl)
        {
            _dimDeadline = null;
            if (S.Current.Brightness < 10)
            {
                S.Current.Brightness = Math.Clamp(S.DimReturnBrightness, 10, 100);
                S.Enabled = true;
                S.ActivePreset = null;
                ApplyNow(true);
                RefreshControls();
                SaveLater();
                BuildTrayMenu();
                Osd(string.Format(T("Время вышло — яркость {0}%"), S.Current.Brightness), S.Current.Brightness);
            }
        }
        _dimRefresh?.Invoke();

        var f = S.NightFactor(DateTime.Now);
        if (Math.Abs(f - _nightFactor) > 0.001)
        {
            _nightFactor = f;
            ApplyNow(false);
        }
        _schedRefresh?.Invoke();
        UpdateStatus();
    }

    /// <summary>Пользователь изменил параметр ползунком.</summary>
    void UserChanged()
    {
        S.ActivePreset = null;
        if (!S.Enabled) { S.Enabled = true; _master?.SetSilently(true); }
        ApplyNow(false);
        SaveLater();
        UpdateStatus();
        foreach (var (tile, _) in _tiles) tile.Selected = false;
    }

    void SaveLater() { _save.Stop(); _save.Start(); }

    void RefreshControls()
    {
        _updating = true;
        try { foreach (var r in _refresh) r(); }
        finally { _updating = false; }
        foreach (var (tile, id) in _tiles) tile.Selected = id == S.ActivePreset;
        _master?.SetSilently(S.Enabled);
        UpdateStatus();
    }

    static bool IsAccessFilter(FilterKind f) => f is >= FilterKind.ProtanCorrect and <= FilterKind.TritanSim;

    bool AccessActive => Presets.Get(S.ActivePreset)?.Group == PresetGroup.Access || IsAccessFilter(S.Current.Filter);

    /// <summary>Выключить фильтр для дальтоников и вернуть экран к виду до его включения.</summary>
    void DisableAccess()
    {
        if (_beforeAccess is not null)
        {
            S.Current = _beforeAccess;
            S.ActivePreset = _beforeAccessPreset;
        }
        else
        {
            var keep = S.Current;
            S.Current = new ColorState { Brightness = keep.Brightness, Temperature = keep.Temperature };
            S.ActivePreset = S.Current.IsNeutral ? "normal" : null;
        }
        _beforeAccess = null;
        S.Enabled = true;
        ApplyNow(true);
        RefreshControls();
        SaveLater();
        BuildTrayMenu();
    }

    void ApplyPreset(Preset p)
    {
        if (p.Id == "night" && S.ActivePreset != "night") { _beforeNight = S.Current.Clone(); _beforeNightPreset = S.ActivePreset; }
        if (p.Group == PresetGroup.Access)
        {
            // Повторный щелчок по активному режиму для дальтоников выключает его
            if (S.ActivePreset == p.Id) { DisableAccess(); return; }
            if (!AccessActive) { _beforeAccess = S.Current.Clone(); _beforeAccessPreset = S.ActivePreset; }
        }
        else _beforeAccess = null;
        var st = p.State.Clone();
        if (!p.SetsBrightness) st.Brightness = S.Current.Brightness;
        if (S.Simulate && p.SimFilter != FilterKind.None) { st.Filter = p.SimFilter; st.Contrast = 100; }
        // Для дальтоников сохраняем выбранную пользователем силу фильтра
        if (p.Group == PresetGroup.Access && Presets.Get(S.ActivePreset)?.Group == PresetGroup.Access && S.Current.FilterStrength > 0)
            st.FilterStrength = S.Current.FilterStrength;
        S.Current = st;
        S.ActivePreset = p.Id;
        S.Enabled = true;
        ApplyNow(true);
        RefreshControls();
        SaveLater();
    }

    void ApplyCustom(int i)
    {
        if (i < 0 || i >= S.Custom.Count) return;
        if (S.Custom[i].State.Brightness < 10 && !ConfirmDim()) return;
        S.Current = S.Custom[i].State.Clone();
        S.ActivePreset = "custom:" + i;
        S.Enabled = true;
        ApplyNow(true);
        RefreshControls();
        SaveLater();
    }

    void ResetAll()
    {
        S.Current = new ColorState();
        S.ActivePreset = "normal";
        S.Enabled = true;
        _previewNight = false;
        _beforeAccess = null;
        _beforeNight = null;
        ApplyNow(true);
        RefreshControls();
        SaveLater();
    }

    void SetEnabled(bool on)
    {
        S.Enabled = on;
        ApplyNow(true);
        RefreshControls();
        SaveLater();
        BuildTrayMenu();
    }

    void ToggleNight()
    {
        if (S.ActivePreset == "night")
        {
            if (_beforeNight is not null)
            {
                S.Current = _beforeNight;
                S.ActivePreset = _beforeNightPreset;
                _beforeNight = null;
            }
            else { S.Current = new ColorState(); S.ActivePreset = "normal"; }
            ApplyNow(true);
            RefreshControls();
            SaveLater();
        }
        else ApplyPreset(Presets.Get("night")!);
    }

    string ActiveName()
    {
        if (!S.Enabled) return T("Пауза");
        if (S.ActivePreset is { } id)
        {
            if (id.StartsWith("custom:") && int.TryParse(id[7..], out var i) && i >= 0 && i < S.Custom.Count) return S.Custom[i].Name;
            if (Presets.Get(id) is { } p) return p.Name;
        }
        return T("Свои настройки");
    }

    void UpdateStatus()
    {
        if (_status is null) return;
        _masterLabel.Text = S.Enabled ? T("Включено") : T("Пауза");
        var line = "● " + ActiveName();
        if (_nightFactor > 0 && S.Enabled) line += "\n" + string.Format(T("Ночь по расписанию: {0}%"), (int)Math.Round(_nightFactor * 100));
        else
        {
            var eff = Effective();
            line += "\n" + string.Format(T("Яркость {0}% · {1} K"), eff.Brightness, eff.Temperature);
        }
        _status.Text = line;
        _status.ForeColor = S.Enabled ? Dim : Muted;
        if (_tray is not null) _tray.Text = ("Lumyrix — " + ActiveName()).Length > 63 ? "Lumyrix" : "Lumyrix — " + ActiveName();
    }

    // ================= Горячие клавиши =================

    const int HkUp = 1, HkDown = 2, HkWarm = 3, HkCool = 4, HkNight = 5, HkReset = 6, HkPause = 7, HkShow = 8, HkLight = 9;
    bool _lightOk;

    void RegisterHotkeys()
    {
        UnregisterHotkeys();
        if (!IsHandleCreated) return;
        // «Вернуть свет» работает всегда, даже если остальные горячие клавиши выключены
        _lightOk = Native.RegisterHotKey(Handle, HkLight, S.LightMods | Native.MOD_NOREPEAT, (uint)S.LightKey);
        if (!_lightOk) _dimConfirmed = false;
        if (!S.Hotkeys) return;
        const uint ca = Native.MOD_CONTROL | Native.MOD_ALT;
        Native.RegisterHotKey(Handle, HkUp, ca, (uint)Keys.Up);
        Native.RegisterHotKey(Handle, HkDown, ca, (uint)Keys.Down);
        Native.RegisterHotKey(Handle, HkWarm, ca, (uint)Keys.Left);
        Native.RegisterHotKey(Handle, HkCool, ca, (uint)Keys.Right);
        Native.RegisterHotKey(Handle, HkNight, ca | Native.MOD_NOREPEAT, (uint)Keys.N);
        Native.RegisterHotKey(Handle, HkReset, ca | Native.MOD_NOREPEAT, (uint)Keys.R);
        Native.RegisterHotKey(Handle, HkPause, ca | Native.MOD_NOREPEAT, (uint)Keys.P);
        Native.RegisterHotKey(Handle, HkShow, ca | Native.MOD_NOREPEAT, (uint)Keys.L);
    }

    void UnregisterHotkeys()
    {
        if (!IsHandleCreated) return;
        for (var i = 1; i <= 9; i++) Native.UnregisterHotKey(Handle, i);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY) OnHotkey((int)m.WParam);
        base.WndProc(ref m);
    }

    void OnHotkey(int id)
    {
        switch (id)
        {
            case HkUp:
            case HkDown:
                S.Current.Brightness = Math.Clamp(S.Current.Brightness + (id == HkUp ? S.BrightnessStep : -S.BrightnessStep),
                    Math.Min(10, S.Current.Brightness), 100);
                UserChanged(); RefreshControls();
                Osd(string.Format(T("Яркость {0}%"), S.Current.Brightness), S.Current.Brightness);
                break;
            case HkWarm:
            case HkCool:
                S.Current.Temperature = Math.Clamp(S.Current.Temperature + (id == HkCool ? 250 : -250), 1900, 10000);
                UserChanged(); RefreshControls();
                Osd(string.Format(T("Температура {0} K"), S.Current.Temperature), (S.Current.Temperature - 1900) * 100 / 8100);
                break;
            case HkNight:
                ToggleNight();
                Osd(S.ActivePreset == "night" ? T("Ночной режим включён") : T("Ночной режим выключен"), -1);
                break;
            case HkReset:
                ResetAll();
                Osd(T("Экран сброшен"), -1);
                break;
            case HkPause:
                SetEnabled(!S.Enabled);
                Osd(S.Enabled ? T("Lumyrix включён") : T("Lumyrix на паузе"), -1);
                break;
            case HkShow:
                ShowFromTray();
                break;
            case HkLight:
                LightHotkey();
                break;
        }
    }

    // ================= Полное затемнение =================

    bool _dimConfirmed, _askingDim, _blackActive, _dimActive;
    DateTime? _dimDeadline;
    Action? _dimRefresh;

    /// <summary>При уходе ниже 10% запускаем таймер возврата яркости (если он задан).</summary>
    void UpdateDimTimer(ColorState target)
    {
        var dim = S.Enabled && S.Current.Brightness < 10;
        if (dim == _dimActive) return;
        _dimActive = dim;
        _dimDeadline = dim && S.DimReturnMinutes > 0 ? DateTime.Now.AddMinutes(S.DimReturnMinutes) : null;
        _dimRefresh?.Invoke();
    }

    /// <summary>Перезапустить таймер после смены его длительности.</summary>
    void RestartDimTimer()
    {
        _dimDeadline = _dimActive && S.DimReturnMinutes > 0 ? DateTime.Now.AddMinutes(S.DimReturnMinutes) : null;
        _dimRefresh?.Invoke();
    }

    /// <summary>Горячая клавиша: в темноте возвращает свет (10%), иначе затемняет полностью.</summary>
    void LightHotkey()
    {
        if (S.Current.Brightness < 10)
        {
            S.Current.Brightness = Math.Clamp(S.LightReturnBrightness, 10, 100);
            S.Enabled = true;
            S.ActivePreset = null;
            ApplyNow(true);
            RefreshControls();
            SaveLater();
            BuildTrayMenu();
            Osd(string.Format(T("Свет возвращён: {0}%"), S.Current.Brightness), S.Current.Brightness);
        }
        else Blackout(false);
    }

    void Blackout(bool confirm)
    {
        if (confirm && !ConfirmDim()) return;
        if (!_lightOk)
        {
            MessageBox.Show(this, string.Format(T("Сочетание {0} занято другой программой, поэтому вернуть свет им не получится. Выберите другое сочетание в «Настройки → Горячие клавиши»."), S.LightHotkeyText),
                "Lumyrix", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        S.Current.Brightness = 0;
        S.Enabled = true;
        S.ActivePreset = null;
        ApplyNow(true);
        RefreshControls();
        SaveLater();
        BuildTrayMenu();
    }

    /// <summary>Предупреждение перед яркостью ниже 10% (один раз за сеанс).</summary>
    bool ConfirmDim()
    {
        if (_dimConfirmed && _lightOk) return true;
        if (!_lightOk)
        {
            MessageBox.Show(this, string.Format(T("Сочетание {0} занято другой программой, поэтому вернуть свет им не получится. Выберите другое сочетание в «Настройки → Горячие клавиши»."), S.LightHotkeyText),
                "Lumyrix", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (!Visible) ShowFromTray();
        var timer = S.DimReturnMinutes > 0
            ? string.Format(T("Также включён автоматический возврат: через {0} яркость станет {1}%."),
                S.DimReturnMinutes >= 60 ? string.Format(T("{0} ч {1} мин"), S.DimReturnMinutes / 60, S.DimReturnMinutes % 60) : string.Format(T("{0} мин"), S.DimReturnMinutes),
                S.DimReturnBrightness)
            : T("Автоматический возврат через время можно включить на странице «Экран» в блоке «Полное затемнение».");
        _dimConfirmed = DimWarning.Ask(this, S.LightHotkeyText, S.LightReturnBrightness, timer);
        return _dimConfirmed;
    }

    /// <summary>Ползунок ушёл ниже 10% без подтверждения: держим 10% и спрашиваем.</summary>
    void AskDim(int wanted)
    {
        if (_askingDim) return;
        _askingDim = true;
        BeginInvoke(() =>
        {
            try
            {
                if (ConfirmDim())
                {
                    S.Current.Brightness = wanted;
                    UserChanged();
                }
                RefreshControls();
            }
            finally { _askingDim = false; }
        });
    }

    void ChangeLightHotkey()
    {
        var r = HotkeyDialog.Ask(this, S.LightMods, S.LightKey);
        if (r is not { } hk) return;
        if (hk.Mods == (Native.MOD_CONTROL | Native.MOD_ALT)
            && (Keys)hk.Key is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.N or Keys.R or Keys.P or Keys.L)
        {
            MessageBox.Show(this, En ? "This shortcut is reserved for another Lumyrix command."
                : "Это сочетание уже назначено другой команде Lumyrix.", "Lumyrix", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var (oldMods, oldKey) = (S.LightMods, S.LightKey);
        S.LightMods = hk.Mods;
        S.LightKey = hk.Key;
        RegisterHotkeys();
        if (!_lightOk)
        {
            MessageBox.Show(this, string.Format(T("Сочетание {0} уже занято другой программой. Выберите другое."), S.LightHotkeyText), "Lumyrix", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            S.LightMods = oldMods;
            S.LightKey = oldKey;
            RegisterHotkeys();
        }
        S.Save();
        ShowPage(_page);
    }

    /// <summary>Курсор и подсветка монитора: прячем при чёрном экране и возвращаем после.</summary>
    void UpdateBlackout(ColorState target)
    {
        var black = target.Brightness == 0;
        if (black == _blackActive) return;
        _blackActive = black;
        if (black)
        {
            if (S.DimHideCursor)
            {
                S.CursorHidden = true;
                S.Save();
                Native.HideSystemCursors();
            }
            if (S.DimBacklight && _hw.Supported) _hw.BeginBlackout();
        }
        else RestoreAfterBlackout();
    }

    void RestoreAfterBlackout()
    {
        if (S.CursorHidden)
        {
            Native.RestoreSystemCursors();
            S.CursorHidden = false;
            S.Save();
        }
        _hw.EndBlackout();
    }

    void Osd(string text, int value)
    {
        if (!S.Osd) return;
        _osd ??= new OsdForm();
        _osd.ShowMessage(text, value);
    }

    // ================= Трей =================

    void BuildTray()
    {
        _tray = new NotifyIcon { Icon = _icon, Text = "Lumyrix", Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        BuildTrayMenu();
    }

    void BuildTrayMenu()
    {
        if (_tray is null) return;
        var old = _tray.ContextMenuStrip;
        var m = new ContextMenuStrip { Renderer = new MenuRenderer(), ShowImageMargin = false, Font = F(9.25f) };
        var open = new ToolStripMenuItem(T("Открыть Lumyrix")) { Font = F(9.75f, true) };
        open.Click += (_, _) => ShowFromTray();
        m.Items.Add(open);
        m.Items.Add(new ToolStripSeparator());

        var modes = new ToolStripMenuItem(T("Режимы"));
        foreach (var p in Presets.All.Where(p => p.Group is PresetGroup.Basic or PresetGroup.Comfort))
        {
            var it = new ToolStripMenuItem(p.Name) { Checked = S.ActivePreset == p.Id };
            it.Click += (_, _) => { ApplyPreset(p); BuildTrayMenu(); };
            modes.DropDownItems.Add(it);
        }
        for (var i = 0; i < S.Custom.Count; i++)
        {
            if (i == 0) modes.DropDownItems.Add(new ToolStripSeparator());
            var idx = i;
            var it = new ToolStripMenuItem(S.Custom[i].Name);
            it.Click += (_, _) => { ApplyCustom(idx); BuildTrayMenu(); };
            modes.DropDownItems.Add(it);
        }
        m.Items.Add(modes);

        var br = new ToolStripMenuItem(T("Яркость"));
        foreach (var v in new[] { 100, 85, 70, 55, 40, 25 })
        {
            var it = new ToolStripMenuItem(v + "%");
            it.Click += (_, _) => { S.Current.Brightness = v; UserChanged(); RefreshControls(); };
            br.DropDownItems.Add(it);
        }
        m.Items.Add(br);

        var night = new ToolStripMenuItem(T("Ночной режим")) { Checked = S.ActivePreset == "night" };
        night.Click += (_, _) => { ToggleNight(); BuildTrayMenu(); };
        m.Items.Add(night);
        var dark = new ToolStripMenuItem(S.Current.Brightness < 10 ? string.Format(T("Вернуть свет ({0}%)"), S.LightReturnBrightness) : T("Полное затемнение"));
        dark.Click += (_, _) => { if (S.Current.Brightness < 10) LightHotkey(); else { ShowFromTray(); Blackout(true); } };
        m.Items.Add(dark);
        var pause = new ToolStripMenuItem(T("Пауза")) { Checked = !S.Enabled };
        pause.Click += (_, _) => SetEnabled(!S.Enabled);
        m.Items.Add(pause);
        var reset = new ToolStripMenuItem(T("Сбросить экран"));
        reset.Click += (_, _) => { ResetAll(); BuildTrayMenu(); };
        m.Items.Add(reset);
        m.Items.Add(new ToolStripSeparator());
        var about = new ToolStripMenuItem(T("О программе"));
        about.Click += (_, _) => { ShowFromTray(); ShowAbout(); };
        m.Items.Add(about);
        var exit = new ToolStripMenuItem(T("Выход"));
        exit.Click += (_, _) => ExitApp();
        m.Items.Add(exit);
        m.Opening += (_, _) => { night.Checked = S.ActivePreset == "night"; pause.Checked = !S.Enabled; };
        m.Opening += (_, _) => dark.Text = S.Current.Brightness < 10
            ? string.Format(T("Вернуть свет ({0}%)"), S.LightReturnBrightness) : T("Полное затемнение");
        _tray.ContextMenuStrip = m;
        old?.Dispose();
    }

    sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        public MenuRenderer() : base(new Colors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = Fg; base.OnRenderItemText(e); }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Dim; base.OnRenderArrow(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            TextRenderer.DrawText(e.Graphics, "", Theme.Icon(9f), r, Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Card;
            public override Color MenuBorder => Border;
            public override Color MenuItemBorder => Mix(Accent, Card, 0.5);
            public override Color MenuItemSelected => Mix(Accent, Card, 0.75);
            public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
            public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
            public override Color MenuItemPressedGradientBegin => MenuItemSelected;
            public override Color MenuItemPressedGradientEnd => MenuItemSelected;
            public override Color ImageMarginGradientBegin => Card;
            public override Color ImageMarginGradientMiddle => Card;
            public override Color ImageMarginGradientEnd => Card;
            public override Color SeparatorDark => Border;
            public override Color SeparatorLight => Card;
            public override Color CheckBackground => Card;
            public override Color CheckSelectedBackground => MenuItemSelected;
            public override Color CheckPressedBackground => MenuItemSelected;
        }
    }

    // ================= Построение интерфейса =================

    void RebuildAll()
    {
        Theme.Apply(S.Theme, S.Accent);
        BuildUi();
        BuildTrayMenu();
        ApplyTitleBar();
        _osd?.Dispose();
        _osd = null;
    }

    void BuildUi()
    {
        SuspendLayout();
        var old = Controls.Cast<Control>().ToArray();
        Controls.Clear();
        foreach (var c in old) c.Dispose();
        BackColor = Bg;
        _nav.Clear();

        int sw = D(192), hh = D(72);
        _sidebar = new Panel { Location = Point.Empty, Size = new Size(sw, ClientSize.Height), BackColor = Side };
        _sidebar.Paint += (_, e) => { using var p = new Pen(Border); e.Graphics.DrawLine(p, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height); };
        _header = new Panel { Location = new Point(sw, 0), Size = new Size(ClientSize.Width - sw, hh), BackColor = Bg };
        _host = new Panel { Location = new Point(sw, hh), Size = new Size(ClientSize.Width - sw, ClientSize.Height - hh), BackColor = Bg };

        // --- Боковая панель ---
        if (_logo is not null)
            _sidebar.Controls.Add(new PictureBox { Image = _logo, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(D(18), D(20)), Size = new Size(D(32), D(32)), BackColor = Side });
        _sidebar.Controls.Add(new Label { Text = "Lumyrix", Font = F(13.5f, true), ForeColor = Fg, BackColor = Side, AutoSize = true, Location = new Point(D(56), D(23)) });

        var y = D(76);
        foreach (var (id, glyph, ru) in NavItems)
        {
            var b = new FlatButton { Kind = BtnKind.Nav, Glyph = glyph, Text = T(ru), Location = new Point(D(12), y), Size = new Size(sw - D(24), D(34)), Selected = id == _page };
            b.Click += (_, _) => ShowPage(id);
            _nav[id] = b;
            _sidebar.Controls.Add(b);
            y += D(38);
        }

        var about = new FlatButton { Kind = BtnKind.Nav, Glyph = Glyph.Info, Text = T("О программе"), Location = new Point(D(12), _sidebar.Height - D(56)), Size = new Size(sw - D(24), D(34)) };
        about.Click += (_, _) => ShowAbout();
        _sidebar.Controls.Add(about);
        _status = new Label { Font = F(8.75f), ForeColor = Dim, BackColor = Side, AutoSize = false, Location = new Point(D(24), _sidebar.Height - D(108)), Size = new Size(sw - D(36), D(44)) };
        _sidebar.Controls.Add(_status);

        // --- Шапка ---
        _title = new Label { Font = F(15f, true), ForeColor = Fg, BackColor = Bg, AutoSize = true, Location = new Point(D(20), D(11)) };
        _sub = new Label { Font = F(9.5f), ForeColor = Dim, BackColor = Bg, AutoSize = true, Location = new Point(D(21), D(41)) };
        var reset = new FlatButton { Kind = BtnKind.Secondary, Glyph = Glyph.Reset, Text = T("Сброс"), Size = new Size(D(94), D(32)) };
        reset.Location = new Point(_header.Width - D(22) - reset.Width, D(19));
        reset.Click += (_, _) => ResetAll();
        _master = new ToggleSwitch { Checked = S.Enabled };
        _master.Location = new Point(reset.Left - D(16) - _master.Width, D(25));
        _master.CheckedChanged += (_, _) => { if (!_updating) SetEnabled(_master.Checked); };
        _masterLabel = new Label
        {
            AutoEllipsis = true, TextAlign = ContentAlignment.MiddleRight,
            Font = F(9.25f), ForeColor = Dim, BackColor = Bg,
            Bounds = new Rectangle(_master.Left - D(100), D(23), D(92), D(24))
        };
        _header.Controls.AddRange([_title, _sub, reset, _master, _masterLabel]);

        Controls.AddRange([_sidebar, _header, _host]);
        ShowPage(_page);
        ResumeLayout();
    }

    PageTransition? _transition;

    /// <summary>Снимок области шапки и содержимого (без учёта цветовых фильтров экрана).</summary>
    Bitmap CaptureContent()
    {
        var area = new Rectangle(_header.Left, 0, ClientSize.Width - _header.Left, ClientSize.Height);
        var bmp = new Bitmap(area.Width, area.Height);
        using (var g = Graphics.FromImage(bmp)) g.Clear(Bg);
        _header.DrawToBitmap(bmp, new Rectangle(_header.Left - area.Left, _header.Top, _header.Width, _header.Height));
        _host.DrawToBitmap(bmp, new Rectangle(_host.Left - area.Left, _host.Top, _host.Width, _host.Height));
        return bmp;
    }

    void ShowPage(string id)
    {
        // Переход: старая вкладка «замораживается» снимком, новая собирается под ним целиком,
        // затем снимки плавно сменяют друг друга — без рывков и остатков прошлой вкладки.
        _transition?.Finish();
        PageTransition? tr = null;
        if (_host.Controls.Count > 0 && _page != id && IsHandleCreated && Visible)
        {
            tr = new PageTransition(CaptureContent())
            {
                Bounds = new Rectangle(_header.Left, 0, ClientSize.Width - _header.Left, ClientSize.Height),
            };
            Controls.Add(tr);
            tr.BringToFront();
            tr.Update();
            _transition = tr;
        }

        _page = id;
        foreach (var (k, b) in _nav) b.Selected = k == id;
        _refresh.Clear();
        _tiles.Clear();
        _hwRefresh = _routeRefresh = _schedRefresh = _dimRefresh = null;

        _host.SuspendLayout();
        var old = _host.Controls.Cast<Control>().ToArray();
        _host.Controls.Clear();
        foreach (var c in old) c.Dispose();

        var page = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Bg };
        page.HandleCreated += (_, _) => Native.SetWindowTheme(page.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
        var w = _host.ClientSize.Width - D(20) * 2 - SystemInformation.VerticalScrollBarWidth;
        var y = D(4);
        switch (id)
        {
            case "display": SetTitle(T("Экран"), T("Яркость, цветовая температура и подсветка монитора")); BuildDisplay(page, w, ref y); break;
            case "modes": SetTitle(T("Режимы"), T("Готовые профили экрана — один щелчок, и всё настроено")); BuildModes(page, w, ref y); break;
            case "color": SetTitle(T("Тонкая настройка"), T("Контраст, гамма, насыщенность, каналы RGB и фильтры")); BuildColor(page, w, ref y); break;
            case "schedule": SetTitle(T("Расписание"), T("Автоматический ночной режим по времени суток")); BuildSchedule(page, w, ref y); break;
            case "settings": SetTitle(T("Настройки"), T("Язык, оформление, запуск и горячие клавиши")); BuildSettings(page, w, ref y); break;
        }
        page.Controls.Add(new Label { Location = new Point(0, y), Size = new Size(1, D(12)), BackColor = Bg });
        _host.Controls.Add(page);
        _host.ResumeLayout();
        RefreshControls();

        if (tr is not null)
        {
            tr.Start(CaptureContent(), S.Smooth ? 175 : 80, () =>
            {
                Controls.Remove(tr);
                tr.Dispose();
                if (_transition == tr) _transition = null;
            });
        }
    }

    void SetTitle(string t, string s) { _title.Text = t; _sub.Text = s; }

    static string TimeLeft(DateTime until)
    {
        var span = until - DateTime.Now;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        var h = (int)span.TotalHours;
        var m = span.Minutes + (span.Seconds > 0 ? 1 : 0);
        if (m == 60) { h++; m = 0; }
        return h > 0 ? string.Format(T("{0} ч {1} мин"), h, m) : string.Format(T("{0} мин"), Math.Max(1, m));
    }

    // ---------- Хелперы разметки ----------

    CardPanel BeginCard(Panel page, int y, int w, string title, string? sub, out int iy)
    {
        var c = new CardPanel { Location = new Point(D(20), y), Size = new Size(w, D(100)), BackColor = Card };
        c.Controls.Add(new Label { Text = title, Font = F(10.5f, true), ForeColor = Fg, BackColor = Card, AutoSize = true, Location = new Point(D(20), D(12)) });
        iy = D(38);
        if (sub is not null)
        {
            var l = new Label { Text = sub, Font = F(9f), ForeColor = Dim, BackColor = Card, AutoSize = false, Location = new Point(D(21), D(40)), Size = new Size(w - D(42), D(36)) };
            var h = TextRenderer.MeasureText(sub, l.Font, new Size(l.Width, 1000), TextFormatFlags.WordBreak).Height;
            l.Height = h + D(2);
            c.Controls.Add(l);
            iy = D(40) + h + D(9);
        }
        page.Controls.Add(c);
        return c;
    }

    void EndCard(CardPanel c, int iy, ref int y)
    {
        c.Height = iy + D(10);
        y += c.Height + D(12);
    }

    Label ValueLabel(Control parent, int x, int y, int w) => new()
    {
        Font = F(9.75f, true), ForeColor = Fg, BackColor = parent.BackColor, AutoSize = false,
        Location = new Point(x, y), Size = new Size(w, D(32)), TextAlign = ContentAlignment.MiddleRight,
    };

    FlatSlider SliderRow(Control card, ref int iy, string label, int min, int max, int def, Func<int> get, Action<int> set,
        Func<int, string> fmt, Color[]? grad = null, int step = 1, bool live = true)
    {
        int lw = D(176), vw = D(78), bw = D(32);
        card.Controls.Add(new Label { Text = label, Font = F(9.25f), ForeColor = Fg, BackColor = card.BackColor, AutoSize = false, Location = new Point(D(20), iy), Size = new Size(lw, D(32)), TextAlign = ContentAlignment.MiddleLeft });
        var sl = new FlatSlider { Minimum = min, Maximum = max, DefaultValue = def, Step = step, Gradient = grad, BackColor = card.BackColor, Location = new Point(D(20) + lw, iy), Size = new Size(card.Width - D(20) - lw - vw - bw - D(30), D(32)) };
        sl.SetSilently(get());
        var val = ValueLabel(card, sl.Right + D(4), iy, vw);
        val.Text = fmt(get());
        var rb = new FlatButton { Kind = BtnKind.Ghost, Glyph = Glyph.Reset, Location = new Point(val.Right + D(6), iy), Size = new Size(bw, D(32)), BackColor = card.BackColor };
        rb.Click += (_, _) => sl.Value = def;
        sl.ValueChanged += (_, _) =>
        {
            val.Text = fmt(sl.Value);
            if (_updating) return;
            set(sl.Value);
            if (live) UserChanged();
        };
        void RefreshSlider() { sl.SetSilently(get()); val.Text = fmt(get()); }
        _refresh.Add(RefreshSlider);
        sl.Disposed += (_, _) => _refresh.Remove(RefreshSlider);
        card.Controls.AddRange([sl, val, rb]);
        iy += D(36);
        return sl;
    }

    void ButtonsRow(Control card, ref int iy, params (string Text, string Glyph, Action Click)[] buttons)
    {
        var x = D(20);
        foreach (var (text, glyph, click) in buttons)
        {
            var b = new FlatButton { Kind = BtnKind.Secondary, Text = text, Glyph = glyph, BackColor = card.BackColor };
            var tw = TextRenderer.MeasureText(text, b.Font).Width + (glyph.Length > 0 ? D(44) : D(24));
            if (x + tw > card.Width - D(20)) { x = D(20); iy += D(38); }
            b.Bounds = new Rectangle(x, iy, tw, D(31));
            b.Click += (_, _) => click();
            card.Controls.Add(b);
            x += tw + D(8);
        }
        iy += D(38);
    }

    ToggleSwitch ToggleRow(Control card, ref int iy, string title, string? desc, Func<bool> get, Action<bool> set)
    {
        var tw = card.Width - D(100);
        card.Controls.Add(new Label { Text = title, Font = F(9.25f), ForeColor = Fg, BackColor = card.BackColor, AutoSize = false, Location = new Point(D(20), iy), Size = new Size(tw, D(22)) });
        var h = D(24);
        if (desc is not null)
        {
            var dl = new Label { Text = desc, Font = F(8.75f), ForeColor = Dim, BackColor = card.BackColor, AutoSize = false, Location = new Point(D(20), iy + D(22)), Size = new Size(tw, D(20)) };
            dl.Height = TextRenderer.MeasureText(desc, dl.Font, new Size(tw, 1000), TextFormatFlags.WordBreak).Height + D(2);
            card.Controls.Add(dl);
            h = D(22) + dl.Height;
        }
        var t = new ToggleSwitch { BackColor = card.BackColor };
        t.Location = new Point(card.Width - D(20) - t.Width, iy + Math.Max(0, (h - t.Height) / 2));
        t.SetSilently(get());
        t.CheckedChanged += (_, _) => { if (!_updating) set(t.Checked); };
        _refresh.Add(() => t.SetSilently(get()));
        card.Controls.Add(t);
        iy += h + D(10);
        return t;
    }

    FlatCombo ComboRow(Control card, ref int iy, string title, string[] items, int index, Action<int> changed, int width = 260)
    {
        card.Controls.Add(new Label { Text = title, Font = F(9.25f), ForeColor = Fg, BackColor = card.BackColor, AutoSize = false, Location = new Point(D(20), iy), Size = new Size(card.Width - D(width) - D(60), D(30)), TextAlign = ContentAlignment.MiddleLeft });
        var cb = new FlatCombo { Width = D(width) };
        cb.Items.AddRange(items);
        cb.SelectedIndex = Math.Clamp(index, 0, items.Length - 1);
        cb.Location = new Point(card.Width - D(20) - cb.Width, iy + (D(30) - cb.Height) / 2);
        cb.SelectedIndexChanged += (_, _) => { if (!_updating) changed(cb.SelectedIndex); };
        card.Controls.Add(cb);
        iy += D(36);
        return cb;
    }

    Label Note(Control card, ref int iy, string text, Color? color = null)
    {
        var l = new Label { Text = text, Font = F(8.75f), ForeColor = color ?? Dim, BackColor = card.BackColor, AutoSize = false, Location = new Point(D(20), iy), Size = new Size(card.Width - D(40), D(20)) };
        l.Height = TextRenderer.MeasureText(text, l.Font, new Size(l.Width, 1000), TextFormatFlags.WordBreak).Height + D(4);
        card.Controls.Add(l);
        iy += l.Height + D(6);
        return l;
    }

    static readonly Color[] TempGradient =
    [
        ColorTranslator.FromHtml("#FF8A1F"), ColorTranslator.FromHtml("#FFC27A"), ColorTranslator.FromHtml("#FFF1DE"),
        ColorTranslator.FromHtml("#E4EEFF"), ColorTranslator.FromHtml("#8DB8FF"),
    ];

    static Color[] BrightGradient => [Color.FromArgb(40, 40, 46), Color.FromArgb(250, 250, 255)];

    // ---------- Страница «Экран» ----------

    void BuildDisplay(Panel page, int w, ref int y)
    {
        var c = BeginCard(page, y, w, T("Яркость"), null, out var iy);
        SliderRow(c, ref iy, T("Яркость экрана"), 0, 100, 100, () => S.Current.Brightness, v =>
        {
            if (v < 10 && !_dimConfirmed) { S.Current.Brightness = 10; AskDim(v); }
            else S.Current.Brightness = v;
        }, v => v == 0 ? T("0% · темно") : v + "%", [Color.Black, Color.FromArgb(40, 40, 46), Color.FromArgb(250, 250, 255)]);
        void Br(int v) { S.Current.Brightness = Math.Clamp(v, Math.Min(10, S.Current.Brightness), 100); UserChanged(); RefreshControls(); }
        ButtonsRow(c, ref iy,
            (T("Тусклее"), Glyph.Minus, () => Br(S.Current.Brightness - S.BrightnessStep)),
            (T("Светлее"), Glyph.Plus, () => Br(S.Current.Brightness + S.BrightnessStep)),
            ("30%", "", () => Br(30)), ("50%", "", () => Br(50)), ("75%", "", () => Br(75)), ("100%", "", () => Br(100)));
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Цветовая температура"), null, out iy);
        SliderRow(c, ref iy, T("Температура"), 1900, 10000, 6500, () => S.Current.Temperature, v => S.Current.Temperature = v, v => v + " K", TempGradient, 50);
        void Tk(int k) { S.Current.Temperature = k; UserChanged(); RefreshControls(); }
        ButtonsRow(c, ref iy,
            (T("Ночной режим"), Glyph.Moon, () => ApplyPreset(Presets.Get("night")!)),
            (T("Тёплый"), "", () => Tk(4700)),
            (T("Нейтральный"), "", () => Tk(6500)),
            (T("Холодный"), "", () => Tk(8200)));
        EndCard(c, iy, ref y);

        // Полное затемнение
        c = BeginCard(page, y, w, T("Полное затемнение"),
            En ? "The screen goes black while your PC keeps working." : "Экран станет чёрным. Загрузки, рендер и другие задачи продолжат работать.", out iy);
        string ReturnHelp(int brightness) => En
            ? $"{S.LightHotkeyText} restores brightness to {brightness}%. Press again to go dark."
            : $"{S.LightHotkeyText} вернёт яркость до {brightness}%. Нажмите ещё раз, чтобы затемнить экран.";
        var lightNote = Note(c, ref iy, _lightOk
            ? ReturnHelp(S.LightReturnBrightness)
            : string.Format(T("Сочетание {0} занято другой программой — выберите другое, иначе затемнение недоступно."), S.LightHotkeyText),
            _lightOk ? Accent : Danger);
        iy += D(4);
        ButtonsRow(c, ref iy,
            (T("Затемнить полностью"), Glyph.Moon, () => Blackout(true)),
            (T("Изменить сочетание"), Glyph.Keyboard, ChangeLightHotkey));
        SliderRow(c, ref iy, T("Яркость по клавише"), 10, 100, 10, () => S.LightReturnBrightness, v =>
        {
            S.LightReturnBrightness = v;
            if (_lightOk) lightNote.Text = ReturnHelp(v);
            SaveLater();
        }, v => v + "%", BrightGradient, 5, false);
        int[] returns = [0, 30, 60, 120, 240, 360, 480, 600];
        string[] returnNames = [T("Не возвращать"), T("30 минут"), T("1 час"), T("2 часа"), T("4 часа"), T("6 часов"), T("8 часов"), T("10 часов")];
        ComboRow(c, ref iy, T("Вернуть яркость автоматически через"), returnNames, Math.Max(0, Array.IndexOf(returns, S.DimReturnMinutes)), i =>
        {
            S.DimReturnMinutes = returns[i];
            RestartDimTimer();
            SaveLater();
        }, 200);
        SliderRow(c, ref iy, T("Яркость после возврата"), 10, 100, 50, () => S.DimReturnBrightness, v => { S.DimReturnBrightness = v; SaveLater(); }, v => v + "%", BrightGradient, 5, false);
        string DimText() => _dimDeadline is { } dl
                ? string.Format(T("Таймер идёт: яркость {0}% вернётся в {1:HH:mm} (через {2})."), S.DimReturnBrightness, dl, TimeLeft(dl))
                : _dimActive ? T("Экран затемнён. Автоматический возврат выключен.")
                : S.DimReturnMinutes > 0 ? T("Таймер запустится, когда яркость опустится ниже 10%.")
                : T("Свет вернётся только горячей клавишей или кнопкой «Сброс».");
        var dimNote = Note(c, ref iy, DimText());
        iy += Math.Max(0, D(40) - dimNote.Height);
        dimNote.Height = Math.Max(dimNote.Height, D(40));
        _dimRefresh = () =>
        {
            dimNote.Text = DimText();
            dimNote.ForeColor = _dimDeadline is null ? Dim : Accent;
        };
        _dimRefresh();
        ToggleRow(c, ref iy, T("Скрывать курсор мыши"), T("Цветовой фильтр не затемняет курсор, поэтому на время чёрного экрана он прячется"),
            () => S.DimHideCursor, v => { S.DimHideCursor = v; S.Save(); });
        ToggleRow(c, ref iy, T("Гасить подсветку монитора"), T("Если монитор поддерживает DDC/CI (или это экран ноутбука) — подсветка опускается до минимума, и даже чёрный экран не светится"),
            () => S.DimBacklight, v => { S.DimBacklight = v; S.Save(); });
        EndCard(c, iy, ref y);

        // Аппаратная подсветка
        c = BeginCard(page, y, w, T("Подсветка монитора"), T("Настоящая аппаратная яркость: DDC/CI для внешних мониторов и встроенный экран ноутбука. Сочетается с программной яркостью."), out iy);
        var hwTop = iy;
        var hwCard = c;
        void BuildHw()
        {
            foreach (var ctl in hwCard.Controls.Cast<Control>().Where(x => (int?)x.Tag == 1).ToArray()) { hwCard.Controls.Remove(ctl); ctl.Dispose(); }
            var yy = hwTop;
            var before = hwCard.Controls.Count;
            if (!_hw.Detected) Note(hwCard, ref yy, T("Поиск поддерживаемых мониторов…"));
            else if (!_hw.Supported) Note(hwCard, ref yy, T("Монитор не поддерживает управление подсветкой. Включите DDC/CI в меню монитора и нажмите «Обновить»."), Muted);
            else
            {
                var src = _hw.Laptop ? T("встроенный экран") : string.Format(T("мониторов с DDC/CI: {0}"), _hw.DdcCount);
                var cur = Math.Max(0, _hw.Current);
                var sl = SliderRow(hwCard, ref yy, T("Подсветка"), 0, 100, 100, () => Math.Max(0, _hw.Current), v => _hw.Set(v), v => v + "%", null, 1, false);
                sl.SetSilently(cur);
                Note(hwCard, ref yy, T("Найдено: ") + src);
            }
            ButtonsRow(hwCard, ref yy, (T("Обновить"), Glyph.Reset, () =>
            {
                Task.Run(() => { _hw.Detect(); try { BeginInvoke(() => _hwRefresh?.Invoke()); } catch { } });
            }));
            for (var i = before; i < hwCard.Controls.Count; i++) hwCard.Controls[i].Tag = 1;
            hwCard.Height = yy + D(10);
            Relayout(page);
        }
        _hwRefresh = BuildHw;
        BuildHw();
        y = c.Bottom + D(12);

        // Монитор и способ
        c = BeginCard(page, y, w, T("Монитор"), null, out iy);
        var screens = Screen.AllScreens;
        var items = new List<string> { T("Все мониторы") };
        items.AddRange(screens.Select((s, i) => $"{T("Монитор")} {i + 1} — {s.Bounds.Width}×{s.Bounds.Height}{(s.Primary ? " · " + T("основной") : "")}"));
        var idx = Array.FindIndex(screens, s => s.DeviceName == _engine.Target) + 1;
        ComboRow(c, ref iy, T("Применять гамму к"), items.ToArray(), idx, i =>
        {
            S.Monitor = i == 0 ? "" : screens[i - 1].DeviceName;
            _engine.Target = S.Monitor;
            _engine.Apply(_shown, _shownStyle, true);
            SaveLater();
        }, 300);
        var route = Note(c, ref iy, "");
        iy += D(56) - route.Height;
        route.Height = D(56);
        _routeRefresh = () =>
        {
            route.Text = _engine.Route switch
            {
                "gamma" => T("Способ: гамма-коррекция видеокарты — работает и в играх."),
                "hybrid" => T("Способ: цветовой фильтр Windows — Windows ограничивает гамму видеокарты. Чтобы настройки действовали и в полноэкранных играх, снимите ограничение в «Настройках → Обслуживание»."),
                "matrix" => T("Способ: цветовой фильтр Windows (Magnification). Фильтры действуют на все мониторы."),
                _ => T("Не удалось применить часть настроек: видеодрайвер или система отклонили изменение."),
            };
            route.ForeColor = _engine.Route == "failed" ? Danger : Dim;
        };
        _routeRefresh();
        EndCard(c, iy, ref y);
    }

    void Relayout(Panel page)
    {
        var cards = page.Controls.OfType<CardPanel>().OrderBy(c => c.Top).ToList();
        if (cards.Count == 0) return;
        var y = cards[0].Top;
        foreach (var c in cards) { c.Top = y; y = c.Bottom + D(12); }
        var spacer = page.Controls.OfType<Label>().FirstOrDefault(l => l.Width == 1);
        if (spacer is not null) spacer.Top = y;
    }

    // ---------- Страница «Режимы» ----------

    void BuildModes(Panel page, int w, ref int y)
    {
        (PresetGroup G, string Title, string Sub)[] groups =
        [
            (PresetGroup.Basic, T("Основные"), T("Ночной, тёплый, холодный и другие базовые режимы")),
            (PresetGroup.Comfort, T("Комфорт для глаз"), T("Для чтения, работы и вечера — меньше синего света")),
            (PresetGroup.Creative, T("Творческие"), T("Атмосферные фильтры: кино, неон, нуар, плёнка и не только")),
            (PresetGroup.Access, T("Для дальтоников"), T("Коррекция цветов для разных типов цветовой слепоты: цвета, которые сливались, становятся различимыми")),
        ];
        foreach (var (g, title, sub) in groups)
        {
            var c = BeginCard(page, y, w, title, g == PresetGroup.Access
                ? sub + ". " + T("Повторный щелчок по выбранному режиму выключает его.")
                : sub, out var iy);
            Tiles(c, ref iy, Presets.All.Where(p => p.Group == g).Select(p => (p.Id, p.Name, p.Desc, p.C1, p.C2, (Action)(() => ApplyPreset(p)), (Action?)null)).ToList());
            if (g == PresetGroup.Access)
            {
                iy += D(6);
                var off = new FlatButton { Kind = BtnKind.Primary, Glyph = Glyph.Eye, Text = T("Обычные цвета — выключить фильтр"), BackColor = c.BackColor };
                off.Bounds = new Rectangle(D(20), iy, TextRenderer.MeasureText(off.Text, off.Font).Width + D(56), D(38));
                off.Click += (_, _) => DisableAccess();
                c.Controls.Add(off);
                iy += D(52);
                SliderRow(c, ref iy, T("Сила фильтра"), 0, 100, 100, () => S.Current.FilterStrength, v => S.Current.FilterStrength = v, v => v + "%");
                ToggleRow(c, ref iy, T("Режим симуляции"), T("Для дизайнеров: вместо коррекции показывает, как видит экран человек с нарушением цветовосприятия. Выключение возвращает обычные цвета."),
                    () => S.Simulate, v =>
                    {
                        S.Simulate = v;
                        SaveLater();
                        if (!AccessActive) return;
                        if (!v) { DisableAccess(); return; }
                        if (Presets.Get(S.ActivePreset) is { Group: PresetGroup.Access } p)
                        {
                            S.ActivePreset = null; // чтобы ApplyPreset не принял это за повторный щелчок
                            ApplyPreset(p);
                        }
                    });
            }
            EndCard(c, iy, ref y);
        }

        var cc = BeginCard(page, y, w, T("Мои режимы"), T("Настройте экран как нравится и сохраните — режим появится здесь и в меню трея. Правый щелчок по плитке — переименовать или удалить."), out var ciy);
        ButtonsRow(cc, ref ciy, (T("Сохранить текущие настройки как режим"), Glyph.Save, SaveCustom));
        var list = S.Custom.Select<CustomMode, (string Id, string Name, string Desc, Color C1, Color C2, Action Click, Action? Menu)>((m, i) =>
        {
            var st = m.State;
            var tint = ColorMath.TemperatureMul(st.Temperature);
            var c1 = Color.FromArgb((int)(255 * tint[0]), (int)(255 * tint[1]), (int)(255 * tint[2]));
            var c2 = Mix(c1, Color.Black, 1 - st.Brightness / 100.0 * 0.8);
            var desc = $"{st.Brightness}% · {st.Temperature} K" + (st.Filter != FilterKind.None ? " · " + FilterName(st.Filter) : "");
            return ("custom:" + i, m.Name, desc, c1, c2, () => ApplyCustom(i), () => CustomMenu(i));
        }).ToList();
        if (list.Count == 0) Note(cc, ref ciy, T("Пока нет сохранённых режимов."), Muted);
        else Tiles(cc, ref ciy, list);
        EndCard(cc, ciy, ref y);
    }

    void Tiles(Control card, ref int iy, List<(string Id, string Name, string Desc, Color C1, Color C2, Action Click, Action? Menu)> items)
    {
        const int cols = 2;
        int gap = D(10), x0 = D(20), tw = (card.Width - x0 * 2 - gap * (cols - 1)) / cols, th = D(54);
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var t = new ModeTile
            {
                Title = it.Name, Sub = it.Desc, C1 = it.C1, C2 = it.C2, BackColor = card.BackColor,
                Bounds = new Rectangle(x0 + (i % cols) * (tw + gap), iy + (i / cols) * (th + gap), tw, th),
                Selected = S.ActivePreset == it.Id,
            };
            t.MouseUp += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) it.Click();
                else if (e.Button == MouseButtons.Right) it.Menu?.Invoke();
            };
            card.Controls.Add(t);
            _tiles.Add((t, it.Id));
        }
        iy += ((items.Count + cols - 1) / cols) * (th + gap) + D(4);
    }

    void SaveCustom()
    {
        var name = InputDialog.Ask(this, T("Новый режим"), T("Название режима:"), string.Format(T("Мой режим {0}"), S.Custom.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;
        S.Custom.Add(new CustomMode { Name = name.Trim(), State = S.Current.Clone() });
        S.ActivePreset = "custom:" + (S.Custom.Count - 1);
        S.Save();
        BuildTrayMenu();
        ShowPage("modes");
    }

    void CustomMenu(int i)
    {
        var m = new ContextMenuStrip { Renderer = new MenuRenderer(), ShowImageMargin = false, Font = F(9.25f) };
        m.Items.Add(T("Применить"), null, (_, _) => ApplyCustom(i));
        m.Items.Add(T("Перезаписать текущими настройками"), null, (_, _) => { S.Custom[i].State = S.Current.Clone(); S.Save(); ShowPage("modes"); });
        m.Items.Add(T("Переименовать"), null, (_, _) =>
        {
            var n = InputDialog.Ask(this, T("Переименовать"), T("Название режима:"), S.Custom[i].Name);
            if (string.IsNullOrWhiteSpace(n)) return;
            S.Custom[i].Name = n.Trim();
            S.Save(); BuildTrayMenu(); ShowPage("modes");
        });
        m.Items.Add(T("Удалить"), null, (_, _) =>
        {
            S.Custom.RemoveAt(i);
            if (S.ActivePreset?.StartsWith("custom:") == true) S.ActivePreset = null;
            S.Save(); BuildTrayMenu(); ShowPage("modes");
        });
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(Cursor.Position);
    }

    // ---------- Страница «Тонкая настройка» ----------

    static readonly FilterKind[] FilterOrder = Enum.GetValues<FilterKind>();

    static string FilterName(FilterKind k) => k switch
    {
        FilterKind.None => T("Без фильтра"),
        FilterKind.ProtanCorrect => T("Коррекция: протанопия"),
        FilterKind.DeutanCorrect => T("Коррекция: дейтеранопия"),
        FilterKind.TritanCorrect => T("Коррекция: тританопия"),
        FilterKind.ProtanSim => T("Симуляция: протанопия"),
        FilterKind.DeutanSim => T("Симуляция: дейтеранопия"),
        FilterKind.TritanSim => T("Симуляция: тританопия"),
        FilterKind.Grayscale => T("Оттенки серого"),
        FilterKind.Sepia => T("Сепия"),
        FilterKind.RedNight => T("Красная ночь"),
        FilterKind.NightVision => T("Ночное видение"),
        FilterKind.Amber => T("Янтарь"),
        FilterKind.Cyanotype => T("Цианотипия"),
        FilterKind.Polaroid => T("Полароид"),
        FilterKind.Dusk => T("Сумерки"),
        _ => k.ToString(),
    };

    void BuildColor(Panel page, int w, ref int y)
    {
        var c = BeginCard(page, y, w, T("Тон и контраст"), null, out var iy);
        SliderRow(c, ref iy, T("Контраст"), 50, 150, 100, () => S.Current.Contrast, v => S.Current.Contrast = v, v => v + "%");
        SliderRow(c, ref iy, T("Гамма"), 50, 250, 100, () => S.Current.Gamma, v => S.Current.Gamma = v, v => (v / 100.0).ToString("0.00"), null, 5);
        SliderRow(c, ref iy, T("Насыщенность"), 0, 200, 100, () => S.Current.Saturation, v => S.Current.Saturation = v, v => v + "%");
        SliderRow(c, ref iy, T("Оттенок"), -180, 180, 0, () => S.Current.Hue, v => S.Current.Hue = v, v => (v > 0 ? "+" : "") + v + "°",
            [Color.Red, Color.Yellow, Color.Lime, Color.Cyan, Color.Blue, Color.Magenta, Color.Red]);
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Каналы RGB"), T("Ручной баланс белого: уменьшите канал, чтобы убрать лишний оттенок."), out iy);
        SliderRow(c, ref iy, T("Красный"), 0, 100, 100, () => S.Current.Red, v => S.Current.Red = v, v => v + "%", [Color.FromArgb(40, 0, 0), Color.FromArgb(255, 70, 70)]);
        SliderRow(c, ref iy, T("Зелёный"), 0, 100, 100, () => S.Current.Green, v => S.Current.Green = v, v => v + "%", [Color.FromArgb(0, 40, 0), Color.FromArgb(70, 220, 90)]);
        SliderRow(c, ref iy, T("Синий"), 0, 100, 100, () => S.Current.Blue, v => S.Current.Blue = v, v => v + "%", [Color.FromArgb(0, 0, 50), Color.FromArgb(80, 130, 255)]);
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Фильтры"), null, out iy);
        var fcb = ComboRow(c, ref iy, T("Цветовой фильтр"), FilterOrder.Select(FilterName).ToArray(), Array.IndexOf(FilterOrder, S.Current.Filter), i =>
        {
            S.Current.Filter = FilterOrder[i];
            if (S.Current.FilterStrength == 0) S.Current.FilterStrength = 100;
            UserChanged(); RefreshControls();
        }, 300);
        _refresh.Add(() => fcb.SelectedIndex = Array.IndexOf(FilterOrder, S.Current.Filter));
        SliderRow(c, ref iy, T("Сила фильтра"), 0, 100, 100, () => S.Current.FilterStrength, v => S.Current.FilterStrength = v, v => v + "%");
        ToggleRow(c, ref iy, T("Инверсия цветов"), T("Негатив экрана: белый фон становится чёрным"), () => S.Current.Invert, v => { S.Current.Invert = v; UserChanged(); });
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Тестовая таблица"), T("Ступени серого должны различаться от первой до последней, а градиенты — быть плавными."), out iy);
        c.Controls.Add(new TestPattern { Bounds = new Rectangle(D(20), iy, c.Width - D(40), D(150)) });
        iy += D(160);
        ButtonsRow(c, ref iy, (T("Сбросить тонкие настройки"), Glyph.Reset, () =>
        {
            var s = S.Current;
            s.Contrast = 100; s.Gamma = 100; s.Saturation = 100; s.Hue = 0; s.Red = s.Green = s.Blue = 100;
            s.Filter = FilterKind.None; s.FilterStrength = 100; s.Invert = false;
            UserChanged(); RefreshControls();
        }));
        EndCard(c, iy, ref y);
    }

    // ---------- Страница «Расписание» ----------

    static readonly string[] Times = Enumerable.Range(0, 48).Select(i => $"{i / 2:00}:{(i % 2) * 30:00}").ToArray();

    void BuildSchedule(Panel page, int w, ref int y)
    {
        var c = BeginCard(page, y, w, T("Автоматический ночной режим"), T("Вечером экран плавно становится теплее и мягче, утром — возвращается к обычному виду. Ваши настройки при этом сохраняются."), out var iy);
        ToggleRow(c, ref iy, T("Включить расписание"), null, () => S.ScheduleOn, v => { S.ScheduleOn = v; ScheduleTick(); SaveLater(); });
        int Ti(string t) => Math.Max(0, Array.IndexOf(Times, t) is var k && k >= 0 ? k : AppSettings.ParseTime(t) / 30);
        ComboRow(c, ref iy, T("Начало ночи"), Times, Ti(S.NightStart), i => { S.NightStart = Times[i]; ScheduleTick(); SaveLater(); }, 140);
        ComboRow(c, ref iy, T("Конец ночи"), Times, Ti(S.NightEnd), i => { S.NightEnd = Times[i]; ScheduleTick(); SaveLater(); }, 140);
        int[] fades = [0, 15, 30, 60, 120];
        string[] fadeNames = [T("Мгновенно"), T("15 минут"), T("30 минут"), T("1 час"), T("2 часа")];
        ComboRow(c, ref iy, T("Плавный переход"), fadeNames, Math.Max(0, Array.IndexOf(fades, S.FadeMinutes)), i => { S.FadeMinutes = fades[i]; ScheduleTick(); SaveLater(); }, 140);
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Ночные параметры"), T("Ночью температура и яркость не поднимутся выше этих значений."), out iy);
        SliderRow(c, ref iy, T("Температура ночью"), 1900, 6500, 3400, () => S.NightTemp, v => { S.NightTemp = v; if (_nightFactor > 0 || _previewNight) ApplyNow(false); SaveLater(); }, v => v + " K", TempGradient[..3], 50, false);
        SliderRow(c, ref iy, T("Яркость ночью"), 10, 100, 80, () => S.NightBrightness, v => { S.NightBrightness = v; if (_nightFactor > 0 || _previewNight) ApplyNow(false); SaveLater(); }, v => v + "%", BrightGradient, 1, false);
        var st = Note(c, ref iy, T("Расписание выключено."));
        _schedRefresh = () =>
        {
            st.Text = !S.ScheduleOn ? T("Расписание выключено.")
                : _nightFactor <= 0 ? string.Format(T("Сейчас день. Ночной режим начнётся в {0}."), S.NightStart)
                : _nightFactor >= 1 ? string.Format(T("Сейчас ночь. Обычный режим вернётся в {0}."), S.NightEnd)
                : string.Format(T("Идёт плавный переход: {0}%."), (int)Math.Round(_nightFactor * 100));
        };
        _schedRefresh();
        ButtonsRow(c, ref iy, (T("Предпросмотр ночи (5 сек)"), Glyph.Play, () =>
        {
            _previewNight = true;
            ApplyNow(true);
            _preview.Stop(); _preview.Start();
        }));
        EndCard(c, iy, ref y);
    }

    // ---------- Страница «Настройки» ----------

    void BuildSettings(Panel page, int w, ref int y)
    {
        var c = BeginCard(page, y, w, T("Интерфейс"), null, out var iy);
        ComboRow(c, ref iy, T("Язык / Language"), ["Русский", "English"], S.Language == "en" ? 1 : 0, i =>
        {
            S.Language = i == 1 ? "en" : "ru";
            Loc.Lang = S.Language;
            S.Save();
            BeginInvoke(RebuildAll);
        }, 200);
        string[] themes = ["dark", "light", "system"];
        ComboRow(c, ref iy, T("Тема оформления"), [T("Тёмная"), T("Светлая"), T("Как в Windows")], Math.Max(0, Array.IndexOf(themes, S.Theme)), i =>
        {
            S.Theme = themes[i];
            S.Save();
            BeginInvoke(RebuildAll);
        }, 200);
        c.Controls.Add(new Label { Text = T("Акцентный цвет"), Font = F(9.25f), ForeColor = Fg, BackColor = c.BackColor, AutoSize = false, Location = new Point(D(20), iy), Size = new Size(D(300), D(34)), TextAlign = ContentAlignment.MiddleLeft });
        var ax = c.Width - D(20) - Accents.Length * D(42);
        foreach (var a in Accents)
        {
            var b = new FlatButton { Kind = BtnKind.Ghost, Swatch = a.Color, Selected = a.Id == S.Accent, BackColor = c.BackColor, Bounds = new Rectangle(ax, iy, D(36), D(36)) };
            var tip = new ToolTip();
            b.Disposed += (_, _) => tip.Dispose();
            tip.SetToolTip(b, En ? a.En : a.Ru);
            b.Click += (_, _) => { S.Accent = a.Id; S.Save(); BeginInvoke(RebuildAll); };
            c.Controls.Add(b);
            ax += D(42);
        }
        iy += D(44);
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Запуск и завершение"), null, out iy);
        ToggleRow(c, ref iy, T("Запускать вместе с Windows"), T("Lumyrix стартует в трее и сразу применяет ваш режим"), () => S.Autostart, v => { S.Autostart = v; AppSettings.SetAutostart(v); S.Save(); });
        ToggleRow(c, ref iy, T("Запускать свёрнутым в трей"), null, () => S.StartMinimized, v => { S.StartMinimized = v; S.Save(); });
        ToggleRow(c, ref iy, T("Сворачивать в трей при закрытии окна"), T("Иначе крестик полностью закрывает программу"), () => S.CloseToTray, v => { S.CloseToTray = v; S.Save(); });
        ToggleRow(c, ref iy, T("Восстанавливать настройки при запуске"), null, () => S.RestoreOnStart, v => { S.RestoreOnStart = v; S.Save(); });
        ToggleRow(c, ref iy, T("Сбрасывать цвета экрана при выходе"), T("Рекомендуется: после закрытия программы экран станет обычным"), () => S.ResetOnExit, v => { S.ResetOnExit = v; S.Save(); });
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Поведение"), null, out iy);
        ToggleRow(c, ref iy, T("Плавные переходы"), T("Режимы включаются с мягкой анимацией"), () => S.Smooth, v => { S.Smooth = v; S.Save(); });
        int[] speeds = [200, 450, 900];
        ComboRow(c, ref iy, T("Скорость перехода"), [T("Быстро"), T("Обычно"), T("Медленно")], Math.Max(0, Array.IndexOf(speeds, S.TransitionMs)), i => { S.TransitionMs = speeds[i]; S.Save(); }, 200);
        int[] steps = [1, 2, 5, 10];
        ComboRow(c, ref iy, T("Шаг яркости (кнопки и клавиши)"), ["1%", "2%", "5%", "10%"], Math.Max(0, Array.IndexOf(steps, S.BrightnessStep)), i => { S.BrightnessStep = steps[i]; S.Save(); }, 200);
        ComboRow(c, ref iy, T("Способ применения"), [T("Автоматически"), T("Только гамма видеокарты"), T("Цветовой фильтр Windows")], (int)S.Method, i =>
        {
            S.Method = (ApplyMethod)i;
            _engine.Method = S.Method;
            _engine.ResetProbe();
            ApplyNow(false);
            S.Save();
        }, 260);
        ToggleRow(c, ref iy, T("Экранный индикатор"), T("Показывать всплывающую подсказку при смене яркости горячими клавишами"), () => S.Osd, v => { S.Osd = v; S.Save(); });
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Горячие клавиши"), null, out iy);
        ToggleRow(c, ref iy, T("Включить горячие клавиши"), T("Работают в любой программе, даже когда окно Lumyrix скрыто"), () => S.Hotkeys, v => { S.Hotkeys = v; RegisterHotkeys(); S.Save(); });
        (string Keys, string What)[] hk =
        [
            ("Ctrl + Alt + ↑ / ↓", T("Светлее / тусклее")),
            ("Ctrl + Alt + ← / →", T("Теплее / холоднее")),
            ("Ctrl + Alt + N", T("Ночной режим вкл/выкл")),
            ("Ctrl + Alt + P", T("Пауза")),
            ("Ctrl + Alt + R", T("Сбросить экран (если что-то пошло не так)")),
            ("Ctrl + Alt + L", T("Открыть окно Lumyrix")),
            (S.LightHotkeyText, string.Format(T("Вернуть свет ({0}%) / полное затемнение — работает всегда"), S.LightReturnBrightness)),
        ];
        foreach (var (k, what) in hk)
        {
            c.Controls.Add(new Label { Text = k, Font = F(9.5f, true), ForeColor = Accent, BackColor = c.BackColor, AutoSize = false, Location = new Point(D(20), iy), Size = new Size(D(190), D(24)) });
            c.Controls.Add(new Label { Text = what, Font = F(9.5f), ForeColor = Dim, BackColor = c.BackColor, AutoSize = false, Location = new Point(D(216), iy), Size = new Size(c.Width - D(236), D(24)) });
            iy += D(26);
        }
        iy += D(10);
        ButtonsRow(c, ref iy, (string.Format(T("Изменить «Вернуть свет» ({0})"), S.LightHotkeyText), Glyph.Keyboard, ChangeLightHotkey));
        EndCard(c, iy, ref y);

        c = BeginCard(page, y, w, T("Обслуживание"), null, out iy);
        var unlocked = AppSettings.GammaRangeUnlocked();
        Note(c, ref iy, unlocked
            ? T("Расширенный диапазон гаммы включён: доступно сильное затемнение и тёплые тона через видеокарту.")
            : T("Windows ограничивает диапазон гамма-коррекции. Снятие ограничения позволит сильнее затемнять экран через видеокарту (нужны права администратора, иногда — перезагрузка)."),
            unlocked ? Success : Dim);
        var btns = new List<(string, string, Action)>();
        if (!unlocked) btns.Add((T("Снять ограничение гаммы"), Glyph.Shield, UnlockGamma));
        btns.Add((T("Папка настроек"), Glyph.Folder, () => { Directory.CreateDirectory(AppSettings.DataDir); Process.Start("explorer.exe", AppSettings.DataDir); }));
        btns.Add((T("Сбросить все настройки"), Glyph.Delete, ResetSettings));
        ButtonsRow(c, ref iy, btns.ToArray());
        EndCard(c, iy, ref y);
    }

    void UnlockGamma()
    {
        try
        {
            var p = Process.Start(new ProcessStartInfo("reg.exe",
                @"add ""HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ICM"" /v GdiIcmGammaRange /t REG_DWORD /d 256 /f")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            p?.WaitForExit(15000);
            _engine.ResetProbe();
            _engine.Apply(_shown, _shownStyle, true);
            MessageBox.Show(this, AppSettings.GammaRangeUnlocked()
                    ? T("Готово. Если затемнение всё ещё ограничено, перезагрузите компьютер.")
                    : T("Не удалось изменить параметр."), "Lumyrix", MessageBoxButtons.OK, MessageBoxIcon.Information);
            ShowPage("settings");
        }
        catch { /* пользователь отказался от UAC */ }
    }

    void ResetSettings()
    {
        if (MessageBox.Show(this, T("Сбросить все настройки Lumyrix, включая свои режимы и расписание?"), "Lumyrix",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        RestoreAfterBlackout();
        _beforeNight = _beforeAccess = null;
        _preview.Stop();
        _previewNight = _dimConfirmed = false;
        var fresh = new AppSettings { Language = S.Language };
        foreach (var f in typeof(AppSettings).GetFields())
            if (!f.IsStatic && !f.IsInitOnly) f.SetValue(S, f.GetValue(fresh));
        AppSettings.SetAutostart(false);
        S.Save();
        Loc.Lang = S.Language;
        _engine.Method = S.Method;
        _engine.Target = "";
        RegisterHotkeys();
        _nightFactor = 0;
        ApplyNow(true);
        RebuildAll();
    }

    void ShowAbout()
    {
        using var f = new AboutForm(_logo);
        f.ShowDialog(this);
    }
}
