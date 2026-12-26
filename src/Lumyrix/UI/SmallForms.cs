using static Lumyrix.UI.Theme;
using static Lumyrix.Loc;

namespace Lumyrix.UI;

/// <summary>Экранный индикатор (OSD) для горячих клавиш: не перехватывает фокус и щелчки.</summary>
public sealed class OsdForm : Form
{
    string _text = "";
    int _value = -1;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 30 };
    long _shownAt;

    public OsdForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Card;
        Size = new Size(D(300), D(70));
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        _timer.Tick += (_, _) =>
        {
            var age = Environment.TickCount64 - _shownAt;
            if (age < 1200) return;
            var o = 1 - (age - 1200) / 300.0;
            if (o <= 0) { _timer.Stop(); Hide(); }
            else Opacity = o * 0.96;
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80 | 0x08000000 | 0x20 | 0x8; // TOOLWINDOW | NOACTIVATE | TRANSPARENT | TOPMOST
            return cp;
        }
    }

    public void ShowMessage(string text, int value)
    {
        _text = text;
        _value = value;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Bottom - Height - D(70));
        Region?.Dispose();
        Region = Region.FromHrgn(Core.Native.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, D(18), D(18)));
        Opacity = 0.96;
        _shownAt = Environment.TickCount64;
        if (!Visible) Show();
        Invalidate();
        _timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Card);
        TextRenderer.DrawText(g, Glyph.Sun, Theme.Icon(16f), new Rectangle(D(16), 0, D(32), Height), Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        var ty = _value >= 0 ? D(12) : 0;
        var th = _value >= 0 ? D(26) : Height;
        TextRenderer.DrawText(g, _text, F(11f, true), new Rectangle(D(58), ty, Width - D(72), th), Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        if (_value >= 0)
        {
            var r = new RectangleF(D(58), D(46), Width - D(78), D(6));
            Gfx.FillRound(g, r, D(3), Track);
            Gfx.FillRound(g, new RectangleF(r.X, r.Y, Math.Max(D(6), r.Width * Math.Clamp(_value, 0, 100) / 100f), r.Height), D(3), Accent);
        }
        using var p = new Pen(Border);
        g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Предупреждение перед яркостью ниже 10% / полным затемнением.</summary>
public static class DimWarning
{
    public static bool Ask(IWin32Window owner, string hotkey, int returnBrightness, string timerText)
    {
        using var f = new Form
        {
            Text = T("Очень низкая яркость"), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.None,
            ClientSize = new Size(D(560), D(100)), BackColor = Bg, Font = F(9.75f), TopMost = true,
        };
        f.HandleCreated += (_, _) => { var v = Dark ? 1 : 0; Core.Native.DwmSetWindowAttribute(f.Handle, 20, ref v, 4); };
        var w = f.ClientSize.Width - D(56);
        var y = D(22);
        Label Add(string text, Font font, Color color, int gap)
        {
            var l = new Label { Text = text, Font = font, ForeColor = color, BackColor = Bg, AutoSize = false, Location = new Point(D(28), y), Width = w };
            l.Height = TextRenderer.MeasureText(text, font, new Size(w, 2000), TextFormatFlags.WordBreak).Height + D(4);
            f.Controls.Add(l);
            y += l.Height + gap;
            return l;
        }
        Add(T("Режим ночной работы ПК"), F(14f, true), Fg, D(8));
        Add(T("Ниже 10% экран становится очень тёмным, а при 0% — полностью чёрным: ничего не видно. Это нужно, чтобы ночью компьютер продолжал работать (загрузки, рендер, обновления, сервер), но свет от монитора никому не мешал. Все программы и процессы продолжают работать — выключается только изображение."), F(9.75f), Dim, D(14));

        var card = new CardPanel { Location = new Point(D(28), y), Width = w, BackColor = Card };
        var inner = new Label
        {
            Text = string.Format(T("Как вернуть свет: нажмите {0} — яркость станет {1}%."), hotkey, returnBrightness),
            Font = F(10.5f, true), ForeColor = Accent, BackColor = Card, AutoSize = false, Location = new Point(D(16), D(12)), Width = w - D(32),
        };
        inner.Height = TextRenderer.MeasureText(inner.Text, inner.Font, new Size(inner.Width, 2000), TextFormatFlags.WordBreak).Height + D(4);
        var hint = new Label
        {
            Text = T("Сочетание и яркость возврата настраиваются на странице «Экран» → «Полное затемнение» и в «Настройки → Горячие клавиши». Ctrl + Alt + R полностью сбрасывает экран.") + " " + timerText,
            Font = F(9f), ForeColor = Dim, BackColor = Card, AutoSize = false, Location = new Point(D(16), inner.Bottom + D(4)), Width = w - D(32),
        };
        hint.Height = TextRenderer.MeasureText(hint.Text, hint.Font, new Size(hint.Width, 2000), TextFormatFlags.WordBreak).Height + D(4);
        card.Controls.AddRange([inner, hint]);
        card.Height = hint.Bottom + D(12);
        f.Controls.Add(card);
        y = card.Bottom + D(20);

        var ok = new FlatButton { Kind = BtnKind.Primary, Glyph = Glyph.Moon, Text = T("Понятно, затемнить"), BackColor = Bg };
        ok.Bounds = new Rectangle(f.ClientSize.Width - D(28) - D(200) - D(10) - D(120), y, D(200), D(40));
        var cancel = new FlatButton { Kind = BtnKind.Secondary, Text = T("Отмена"), BackColor = Bg, Bounds = new Rectangle(f.ClientSize.Width - D(28) - D(120), y, D(120), D(40)) };
        ok.Click += (_, _) => { f.DialogResult = DialogResult.OK; f.Close(); };
        cancel.Click += (_, _) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
        f.Controls.AddRange([ok, cancel]);
        f.ClientSize = new Size(f.ClientSize.Width, y + D(40) + D(22));
        f.KeyPreview = true;
        f.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) f.Close(); };
        return f.ShowDialog(owner) == DialogResult.OK;
    }
}

/// <summary>Выбор сочетания клавиш: нажмите нужные клавиши.</summary>
public static class HotkeyDialog
{
    public static (uint Mods, int Key)? Ask(IWin32Window owner, uint mods, int key)
    {
        using var f = new Form
        {
            Text = T("Сочетание клавиш"), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.None,
            ClientSize = new Size(D(460), D(220)), BackColor = Bg, Font = F(9.75f), KeyPreview = true,
        };
        f.HandleCreated += (_, _) => { var v = Dark ? 1 : 0; Core.Native.DwmSetWindowAttribute(f.Handle, 20, ref v, 4); };
        f.Controls.Add(new Label { Text = T("Нажмите новое сочетание клавиш"), Font = F(12f, true), ForeColor = Fg, BackColor = Bg, AutoSize = true, Location = new Point(D(24), D(20)) });
        f.Controls.Add(new Label { Text = T("Нужна хотя бы одна из клавиш Ctrl, Alt, Shift или Win и обычная клавиша. Esc — отмена."), Font = F(9f), ForeColor = Dim, BackColor = Bg, AutoSize = false, Location = new Point(D(24), D(50)), Size = new Size(D(412), D(36)) });
        var box = new CardPanel { Bounds = new Rectangle(D(24), D(94), D(412), D(54)), BackColor = Card };
        var show = new Label { Text = AppSettings.HotkeyText(mods, key), Font = F(14f, true), ForeColor = Accent, BackColor = Card, AutoSize = false, Bounds = new Rectangle(D(10), D(8), D(392), D(38)), TextAlign = ContentAlignment.MiddleCenter };
        box.Controls.Add(show);
        f.Controls.Add(box);
        uint newMods = mods;
        var newKey = key;
        var ok = new FlatButton { Kind = BtnKind.Primary, Text = T("Сохранить"), BackColor = Bg, Bounds = new Rectangle(D(206), D(164), D(110), D(38)), TabStop = false };
        var cancel = new FlatButton { Kind = BtnKind.Secondary, Text = T("Отмена"), BackColor = Bg, Bounds = new Rectangle(D(326), D(164), D(110), D(38)), TabStop = false };
        ok.Click += (_, _) => { f.DialogResult = DialogResult.OK; f.Close(); };
        cancel.Click += (_, _) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
        f.Controls.AddRange([ok, cancel]);
        f.KeyDown += (_, e) =>
        {
            e.Handled = e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape && e.Modifiers == Keys.None) { f.DialogResult = DialogResult.Cancel; f.Close(); return; }
            ok.Enabled = false;
            uint m = 0;
            if (e.Control) m |= 0x2;
            if (e.Alt) m |= 0x1;
            if (e.Shift) m |= 0x4;
            var win = Native_IsWinDown();
            if (win) m |= 0x8;
            var k = e.KeyCode;
            if (k is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin or Keys.None)
            {
                var held = AppSettings.HotkeyText(m, (int)Keys.A);
                show.Text = m == 0 ? "…" : held[..^1] + "…";
                return;
            }
            if (m == 0) { show.Text = T("Добавьте Ctrl, Alt, Shift или Win"); return; }
            ok.Enabled = true;
            newMods = m;
            newKey = (int)k;
            show.Text = AppSettings.HotkeyText(m, (int)k);
        };
        f.Shown += (_, _) => f.Focus();
        return f.ShowDialog(owner) == DialogResult.OK && newKey > 0 ? (newMods, newKey) : null;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetKeyState(int vk);
    static bool Native_IsWinDown() => GetKeyState(0x5B) < 0 || GetKeyState(0x5C) < 0;
}

/// <summary>Простой диалог ввода текста в стиле программы.</summary>
public static class InputDialog
{
    public static string? Ask(IWin32Window owner, string title, string prompt, string value)
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.None,
            ClientSize = new Size(D(420), D(160)), BackColor = Bg, Font = F(9.75f),
        };
        f.HandleCreated += (_, _) => { var v = Dark ? 1 : 0; Core.Native.DwmSetWindowAttribute(f.Handle, 20, ref v, 4); };
        var l = new Label { Text = prompt, ForeColor = Fg, BackColor = Bg, AutoSize = true, Location = new Point(D(20), D(18)) };
        var tb = new TextBox
        {
            Text = value, Location = new Point(D(20), D(46)), Width = D(380), Font = F(10.5f), MaxLength = 40,
            BackColor = Card, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle,
        };
        var ok = new FlatButton { Kind = BtnKind.Primary, Text = T("Сохранить"), Bounds = new Rectangle(D(190), D(102), D(100), D(38)), BackColor = Bg };
        var cancel = new FlatButton { Kind = BtnKind.Secondary, Text = T("Отмена"), Bounds = new Rectangle(D(300), D(102), D(100), D(38)), BackColor = Bg };
        ok.Click += (_, _) => { f.DialogResult = DialogResult.OK; f.Close(); };
        cancel.Click += (_, _) => { f.DialogResult = DialogResult.Cancel; f.Close(); };
        tb.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.OK; f.Close(); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; f.DialogResult = DialogResult.Cancel; f.Close(); }
        };
        f.Controls.AddRange([l, tb, ok, cancel]);
        f.Shown += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return f.ShowDialog(owner) == DialogResult.OK ? tb.Text : null;
    }
}
