using System.Diagnostics;

namespace Lumyrix.Core;

/// <summary>
/// Аппаратная яркость подсветки: внешние мониторы через DDC/CI, встроенный экран ноутбука через WMI.
/// Все вызовы медленные (десятки миллисекунд), поэтому выполняются в фоне.
/// </summary>
public sealed class HardwareBrightness : IDisposable
{
    readonly object _lock = new();
    readonly List<(Native.PHYSICAL_MONITOR[] arr, uint count)> _handles = [];
    readonly List<(IntPtr h, uint min, uint max)> _ddc = [];
    bool _wmi;
    int _pending = -1;
    readonly object _devices = new();
    Task? _worker;
    volatile bool _disposed;
    bool _blackout, _dirty;
    readonly Dictionary<IntPtr, uint> _saved = [];
    int _savedWmi = -1;
    readonly Func<int> _readWmi;
    readonly Action<int> _writeWmi;

    public HardwareBrightness() : this(WmiGet, WmiSet) { }
    internal HardwareBrightness(Func<int> readWmi, Action<int> writeWmi)
    {
        _readWmi = readWmi;
        _writeWmi = writeWmi;
    }

    public bool Detected { get; private set; }
    public bool Supported => _ddc.Count > 0 || _wmi;
    public int Current { get; private set; } = -1;
    public int DdcCount => _ddc.Count;
    public bool Laptop => _wmi;

    public void Detect()
    {
        lock (_devices)
        {
            if (_disposed || _saved.Count > 0 || _savedWmi >= 0) return;
            Release();
            var monitors = new List<IntPtr>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) => { monitors.Add(h); return true; }, IntPtr.Zero);
            foreach (var hm in monitors)
            {
                try
                {
                    if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out var n) || n == 0) continue;
                    var arr = new Native.PHYSICAL_MONITOR[n];
                    if (!Native.GetPhysicalMonitorsFromHMONITOR(hm, n, arr)) continue;
                    _handles.Add((arr, n));
                    foreach (var pm in arr)
                    {
                        if (Native.GetMonitorBrightness(pm.hPhysicalMonitor, out var min, out var cur, out var max) && max > min)
                        {
                            _ddc.Add((pm.hPhysicalMonitor, min, max));
                            if (Current < 0) Current = (int)Math.Round((cur - min) * 100.0 / (max - min));
                        }
                    }
                }
                catch { }
            }

            var w = _readWmi();
            _wmi = w >= 0;
            if (_wmi && Current < 0) Current = w;
            Detected = true;
        }
    }

    /// <summary>Поставить значение в очередь; применяется последнее запрошенное.</summary>
    public void Set(int value)
    {
        lock (_lock)
        {
            if (_disposed || _blackout) return;
            _pending = Math.Clamp(value, 0, 100);
            Current = _pending;
            Schedule();
        }
    }

    public void BeginBlackout() => SetBlackout(true);
    public void EndBlackout() => SetBlackout(false);

    void SetBlackout(bool value)
    {
        lock (_lock)
        {
            if (_disposed || value == _blackout) return;
            _blackout = value;
            Schedule();
        }
    }

    void Schedule()
    {
        _dirty = true;
        _worker ??= Task.Run(Drain);
    }

    void Drain()
    {
        while (true)
        {
            int v;
            bool black;
            lock (_lock)
            {
                if (!_dirty) { _worker = null; return; }
                _dirty = false;
                black = _blackout;
                v = _pending;
                _pending = -1;
            }
            // Дескрипторы действительны до завершения всех медленных вызовов.
            lock (_devices)
            {
                if (!black) Restore();
                if (v >= 0)
                {
                    foreach (var (h, min, max) in _ddc)
                        try { Native.SetMonitorBrightness(h, min + (uint)Math.Round((max - min) * (v / 100.0))); } catch { }
                    if (_wmi) _writeWmi(v);
                }
                if (black) Dim();
            }
        }
    }

    void Dim()
    {
        foreach (var (h, min, _) in _ddc)
        {
            try
            {
                if (_saved.ContainsKey(h) || !Native.GetMonitorBrightness(h, out _, out var current, out _)) continue;
                _saved[h] = current;
                Native.SetMonitorBrightness(h, min);
            }
            catch { }
        }
        if (_wmi && _savedWmi < 0 && (_savedWmi = _readWmi()) >= 0) _writeWmi(0);
    }

    void Restore()
    {
        foreach (var (h, value) in _saved)
            try { Native.SetMonitorBrightness(h, value); } catch { }
        _saved.Clear();
        if (_savedWmi >= 0) _writeWmi(_savedWmi);
        _savedWmi = -1;
    }

    static int WmiGet()
    {
        try
        {
            var t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (t is null) return -1;
            dynamic loc = Activator.CreateInstance(t)!;
            dynamic svc = loc.ConnectServer(".", "root\\wmi");
            dynamic set = svc.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            if ((int)set.Count == 0) return -1;
            dynamic o = set.ItemIndex(0);
            return Convert.ToInt32(o.CurrentBrightness);
        }
        catch { return -1; }
    }

    static void WmiSet(int v)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!;
            dynamic loc = Activator.CreateInstance(t)!;
            dynamic svc = loc.ConnectServer(".", "root\\wmi");
            dynamic set = svc.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
            for (var i = 0; i < (int)set.Count; i++)
            {
                dynamic o = set.ItemIndex(i);
                o.WmiSetBrightness((uint)1, (byte)v);
            }
        }
        catch
        {
            // Запасной путь — PowerShell
            try
            {
                var psi = new ProcessStartInfo("powershell.exe",
                    $"-NoProfile -WindowStyle Hidden -Command \"Get-CimInstance -Namespace root/wmi -ClassName WmiMonitorBrightnessMethods | Invoke-CimMethod -MethodName WmiSetBrightness -Arguments @{{Timeout=1;Brightness={v}}}\"")
                { CreateNoWindow = true, UseShellExecute = false };
                Process.Start(psi)?.WaitForExit(5000);
            }
            catch { }
        }
    }

    void Release()
    {
        foreach (var (arr, n) in _handles)
            try { Native.DestroyPhysicalMonitors(n, arr); } catch { }
        _handles.Clear();
        _ddc.Clear();
        _wmi = false;
        Current = -1;
    }

    public void Dispose()
    {
        Task? worker;
        lock (_lock)
        {
            _disposed = true;
            worker = _worker;
        }
        worker?.GetAwaiter().GetResult();
        lock (_devices)
        {
            Restore();
            Release();
        }
    }
}
