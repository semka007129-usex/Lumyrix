using Lumyrix.Core;

int passed = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    passed++;
}

var path = Path.GetTempFileName();
try
{
    File.WriteAllText(path, """
        {"NightStart":null,"NightEnd":"25:90","Current":{"Brightness":-1,"Temperature":40000},
         "Custom":[null,{"Name":"A","State":null}],"LightKey":256,"DimReturnMinutes":-1,
         "LightReturnBrightness":0,"Method":666,"Language":"en"}
        """);
    var config = AppSettings.LoadFrom(path);
    Check(config.Language == "en" && config.Custom.Single().State.IsNeutral, "recover valid custom mode");
    Check(config.NightStart == "21:00" && config.NightEnd == "07:00", "schedule recovery");
    Check(config.Current.Brightness == 0 && config.Current.Temperature == 10000, "state bounds");
    Check(config.LightHotkeyText == "Ctrl + Alt + B" && config.LightReturnBrightness == 10, "recovery shortcut");
    Check(config.DimReturnMinutes == 0 && config.Method == ApplyMethod.Auto, "invalid options");
    File.WriteAllText(path, "{");
    Check(AppSettings.LoadFrom(path).Current.IsNeutral, "invalid JSON");
}
finally { File.Delete(path); }

var schedule = new AppSettings();
double Night(int h, int m) => schedule.NightFactor(new DateTime(2026, 12, 14, h, m, 0));
Check(Night(0, 0) == 0, "inactive schedule");
schedule.ScheduleOn = true;
Check(Night(0, 0) == 1 && Night(12, 0) == 0, "overnight");
Check(Night(21, 15) == .5 && Night(6, 45) == .5, "fade");
schedule.FadeMinutes = 0;
Check(Night(21, 0) == 1 && Night(7, 0) == 0, "boundaries");
Check(AppSettings.ParseTime("9:30") == 570 && AppSettings.ParseTime("23:59") == 1439, "parse time");

Check(ColorMath.IsIdentity(ColorMath.StyleMatrix(new())), "neutral style");
Check(ColorMath.IsIdentity(ColorMath.Mul(ColorMath.Invert(), ColorMath.Invert())), "double inversion");
var ramp = ColorMath.IdentityRamp();
Check(Enumerable.Range(0, 768).All(i => ramp[i] == i % 256 * 257), "identity ramp");
Check(Presets.All.DistinctBy(p => p.Id).Count() == Presets.All.Length, "unique presets");
foreach (var preset in Presets.All)
{
    var s = preset.State;
    Check(ColorMath.StyleMatrix(s).All(float.IsFinite), preset.Id);
    var values = ColorMath.Ramp(s.Gamma / 100d, s.Contrast / 100d, ColorMath.ChannelMul(s));
    Check(values.Chunk(256).All(c => c.SequenceEqual(c.Order())), preset.Id + " gamma");
}
foreach (var filter in Enum.GetValues<FilterKind>())
    Check(ColorMath.IsIdentity(ColorMath.StyleMatrix(new() { Filter = filter, FilterStrength = 0 })), filter.ToString());

using (var display = new DisplayEngine { Target = "fake", Method = ApplyMethod.Matrix })
{
    var state = new ColorState { Brightness = 0 };
    var style = ColorMath.Invert();
    display.Apply(state, style);
    Check(ColorMath.Same(Native.Matrix, ColorMath.Scale([0, 0, 0])), "black, even inverted");
    display.Apply(state, style);
    Check(Native.MatrixWrites == 1, "cache");
    display.Apply(state, style, true);
    Check(Native.MatrixWrites == 2, "resume");
    Native.AllowMatrix = false;
    state.Brightness = 10;
    state.Contrast = 50;
    display.Apply(state, ColorMath.Identity());
    Check(!display.MagAvailable && display.Route == "failed", "matrix failure");
    Native.AllowMatrix = true;
    display.Apply(state, ColorMath.Identity());
    Check(display.MagAvailable && Math.Abs(Native.Matrix[20] - .025) < .00001, "contrast before dimming");
}
Check(ColorMath.IsIdentity(Native.Matrix), "exit reset");

int laptop = 77;
using var signal = new ManualResetEventSlim();
using (var hw = new HardwareBrightness(() => laptop, v => { laptop = v; signal.Set(); }))
{
    hw.Detect();
    hw.BeginBlackout();
    Check(signal.Wait(2000) && laptop == 0 && Native.Brightness.SequenceEqual(new uint[] { 0, 10 }), "hardware blackout");
    hw.Detect();
    hw.EndBlackout();
}
Check(laptop == 77 && Native.Brightness.SequenceEqual(new uint[] { 35, 182 }), "distinct brightness on exit");
using (var hw = new HardwareBrightness(() => -1, _ => throw new InvalidOperationException()))
{
    hw.Detect();
    for (var i = 0; i <= 50; i++) hw.Set(i);
}
Check(Native.Brightness.SequenceEqual(new uint[] { 50, 110 }), "last queued write");
Check(Native.Released && Native.WritesAfterRelease == 0, "handle lifetime");
Console.WriteLine($"{passed} checks passed, {Presets.All.Length} presets");
