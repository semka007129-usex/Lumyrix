using System.Drawing.Drawing2D;
using static Lumyrix.UI.Theme;

namespace Lumyrix.UI;

static class Gfx
{
    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
        var d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
    {
        using var p = Round(r, rad);
        using var b = new SolidBrush(c);
        g.FillPath(b, p);
    }

    public static void StrokeRound(Graphics g, RectangleF r, float rad, Color c, float w = 1)
    {
        using var p = Round(r, rad);
        using var pen = new Pen(c, w);
        g.DrawPath(pen, p);
    }
}

/// <summary>Передаёт прокрутку колесом мыши ближайшей прокручиваемой панели.</summary>
static class WheelForward
{
    const int WM_MOUSEWHEEL = 0x020A;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static bool TryForward(Control c, ref Message m)
    {
        if (m.Msg != WM_MOUSEWHEEL) return false;
        for (var p = c.Parent; p is not null; p = p.Parent)
        {
            if (p is ScrollableControl { AutoScroll: true } && p.IsHandleCreated)
            {
                SendMessage(p.Handle, m.Msg, m.WParam, m.LParam);
                break;
            }
        }
        m.Result = IntPtr.Zero;
        return true;
    }
}

/// <summary>Базовый элемент с собственной отрисовкой и подсветкой при наведении.</summary>
public abstract class PaintedControl : Control
{
    protected bool Hover, Down;

    protected PaintedControl()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hover = false; Down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }

    protected Graphics Prepare(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Parent?.BackColor ?? BackColor);
        return g;
    }
}

/// <summary>Панель с композитной отрисовкой: все дочерние элементы рисуются за один проход, без мерцания.</summary>
public sealed class BufferedPanel : Panel
{
    public BufferedPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
            return cp;
        }
    }
}

/// <summary>Накладка для плавной смены вкладок: перекрёстное затухание снимков со сдвигом.</summary>
public sealed class PageTransition : Control
{
    Bitmap _old;
    Bitmap? _new;
    double _t;
    long _t0;
    int _ms;
    Action? _done;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 10 };

    public PageTransition(Bitmap old)
    {
        _old = old;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        _timer.Tick += (_, _) =>
        {
            _t = Math.Clamp((Environment.TickCount64 - _t0) / (double)_ms, 0, 1);
            Invalidate();
            Update();
            if (_t >= 1) Finish();
        };
    }

    public void Start(Bitmap next, int ms, Action done)
    {
        _new = next;
        _ms = Math.Max(1, ms);
        _done = done;
        _t0 = Environment.TickCount64;
        _timer.Start();
    }

    /// <summary>Мгновенно завершить переход (например, при быстром переключении вкладок).</summary>
    public void Finish()
    {
        _timer.Stop();
        var d = _done;
        _done = null;
        d?.Invoke();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.CompositingQuality = CompositingQuality.HighSpeed;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        if (_new is null) { g.DrawImageUnscaled(_old, 0, 0); return; }
        // 1) старая вкладка гаснет в фон, 2) новая проявляется со сдвигом снизу — вкладки не смешиваются
        const double split = 0.3;
        using var bg = new SolidBrush(Bg);
        g.FillRectangle(bg, ClientRectangle);
        using var ia = new System.Drawing.Imaging.ImageAttributes();
        if (_t < split)
        {
            var a = 1 - _t / split;
            ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = (float)a });
            g.DrawImage(_old, new Rectangle(0, 0, _old.Width, _old.Height), 0, 0, _old.Width, _old.Height, GraphicsUnit.Pixel, ia);
        }
        else
        {
            var u = (_t - split) / (1 - split);
            var k = 1 - Math.Pow(1 - u, 3); // ease-out
            var dy = (int)Math.Round((1 - k) * D(16));
            ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = (float)k });
            g.DrawImage(_new, new Rectangle(0, dy, _new.Width, _new.Height), 0, 0, _new.Width, _new.Height, GraphicsUnit.Pixel, ia);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _old.Dispose();
            _new?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Карточка со скруглёнными углами.</summary>
public sealed class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Bg);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Gfx.FillRound(g, r, D(11), Card);
        Gfx.StrokeRound(g, r, D(11), Border);
    }
}

public enum BtnKind { Primary, Secondary, Ghost, Danger, Nav }

public sealed class FlatButton : PaintedControl
{
    public BtnKind Kind = BtnKind.Secondary;
    public string Glyph = "";
    bool _selected;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    public Color? Swatch;

    public FlatButton() { Font = F(9.25f); }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Color bg, fg = Fg, border = Color.Empty;
        switch (Kind)
        {
            case BtnKind.Primary:
                bg = Down ? Mix(Accent, Color.Black, 0.15) : Hover ? Mix(Accent, Color.White, 0.12) : Accent;
                fg = AccentFg;
                break;
            case BtnKind.Danger:
                bg = Down ? Mix(Danger, Color.Black, 0.15) : Hover ? Mix(Danger, Color.White, 0.1) : Mix(Danger, Card, 0.82);
                fg = Hover ? Color.White : Danger;
                break;
            case BtnKind.Ghost:
                bg = Hover ? CardHover : Parent?.BackColor ?? Card;
                fg = Hover ? Fg : Dim;
                break;
            case BtnKind.Nav:
                bg = _selected ? Mix(Fg, Side, Dark ? 0.90 : 0.92) : Hover ? Mix(Fg, Side, 0.93) : Side;
                fg = _selected ? (Dark ? Fg : Mix(Accent, Color.Black, 0.35)) : Dim;
                break;
            default:
                bg = _selected ? Mix(Accent, Card, 0.75) : Down ? Mix(Fg, Card, 0.85) : Hover ? CardHover : Mix(Fg, Card, Dark ? 0.95 : 0.96);
                border = _selected ? Accent : Border;
                break;
        }
        if (!Enabled)
        {
            bg = Mix(bg, Parent?.BackColor ?? Bg, 0.6);
            fg = Mix(fg, bg, 0.45);
        }
        Gfx.FillRound(g, r, D(8), bg);
        if (!border.IsEmpty) Gfx.StrokeRound(g, r, D(8), border);

        if (Kind == BtnKind.Nav)
        {
            var ic = new Rectangle(D(8), 0, D(22), Height);
            TextRenderer.DrawText(g, Glyph, Icon(10.5f), ic, _selected ? Accent : fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, _selected ? F(9.5f, true) : F(9.5f), new Rectangle(D(36), 0, Width - D(40), Height), fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            return;
        }

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis;
        if (Swatch is Color sw)
        {
            var d = Math.Min(Width, Height) - D(12);
            using var b = new SolidBrush(sw);
            g.FillEllipse(b, (Width - d) / 2f, (Height - d) / 2f, d, d);
            if (_selected)
            {
                using var p = new Pen(Fg, D(2));
                g.DrawEllipse(p, (Width - d) / 2f - D(3), (Height - d) / 2f - D(3), d + D(6), d + D(6));
            }
            return;
        }
        if (Glyph.Length > 0 && Text.Length > 0)
        {
            var tw = TextRenderer.MeasureText(Text, Font).Width;
            var total = D(16) + D(8) + tw;
            var x = (Width - total) / 2;
            TextRenderer.DrawText(g, Glyph, Icon(9.5f), new Rectangle(x, 0, D(18), Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + D(24), 0, tw + D(4), Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
        else if (Glyph.Length > 0)
            TextRenderer.DrawText(g, Glyph, Icon(9.5f), ClientRectangle, fg, flags);
        else
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg, flags);
    }
}

/// <summary>Ползунок с градиентной дорожкой.</summary>
public sealed class FlatSlider : PaintedControl
{
    public int Minimum, Maximum = 100, Step = 1, DefaultValue;
    public Color[]? Gradient;
    int _value;
    bool _drag;
    public event EventHandler? ValueChanged;

    public FlatSlider() { TabStop = true; SetStyle(ControlStyles.Selectable, true); }

    public int Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetSilently(int v) { _value = Math.Clamp(v, Minimum, Maximum); Invalidate(); }

    int Pad => D(11);
    float Frac => Maximum == Minimum ? 0 : (float)(_value - Minimum) / (Maximum - Minimum);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        float th = D(5), x0 = Pad, w = Width - 2 * Pad, cy = Height / 2f;
        var track = new RectangleF(x0, cy - th / 2, w, th);
        if (Gradient is { Length: >= 2 })
        {
            using var lb = new LinearGradientBrush(new RectangleF(x0 - 1, 0, w + 2, Height), Gradient[0], Gradient[^1], 0f);
            var blend = new ColorBlend(Gradient.Length) { Colors = Gradient, Positions = Enumerable.Range(0, Gradient.Length).Select(i => i / (float)(Gradient.Length - 1)).ToArray() };
            lb.InterpolationColors = blend;
            using var p = Gfx.Round(track, th / 2);
            g.FillPath(lb, p);
        }
        else
        {
            Gfx.FillRound(g, track, th / 2, Track);
            if (Frac > 0) Gfx.FillRound(g, new RectangleF(x0, track.Y, Math.Max(th, w * Frac), th), th / 2, Accent);
        }
        var tx = x0 + w * Frac;
        float tr = _drag || Hover || Focused ? D(8) : D(7);
        using (var sh = new SolidBrush(Color.FromArgb(Dark ? 90 : 40, 0, 0, 0)))
            g.FillEllipse(sh, tx - tr, cy - tr + D(1), tr * 2, tr * 2);
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, tx - tr, cy - tr, tr * 2, tr * 2);
        using (var p = new Pen(Gradient is null ? Accent : Mix(Fg, Color.Gray, 0.5), D(2.5))) g.DrawEllipse(p, tx - tr + D(1), cy - tr + D(1), tr * 2 - D(2), tr * 2 - D(2));
    }

    int FromX(int x)
    {
        var w = Width - 2 * Pad;
        var f = Math.Clamp((x - Pad) / (double)w, 0, 1);
        var v = Minimum + f * (Maximum - Minimum);
        return (int)(Math.Round(v / Step) * Step);
    }

    public event EventHandler? DragEnded;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        _drag = true;
        Value = FromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) Value = FromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag) { _drag = false; Invalidate(); DragEnded?.Invoke(this, EventArgs.Empty); }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); Value = DefaultValue; }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_drag && !Capture) { _drag = false; Invalidate(); DragEnded?.Invoke(this, EventArgs.Empty); }
    }

    // Колесо мыши не меняет значение — оно прокручивает страницу
    protected override void WndProc(ref Message m)
    {
        if (WheelForward.TryForward(this, ref m)) return;
        base.WndProc(ref m);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down: Value -= Step; break;
            case Keys.Right or Keys.Up: Value += Step; break;
            case Keys.Home: Value = Minimum; break;
            case Keys.End: Value = Maximum; break;
        }
    }
}

public sealed class ToggleSwitch : PaintedControl
{
    bool _checked;
    public event EventHandler? CheckedChanged;
    public bool Checked
    {
        get => _checked;
        set { if (_checked == value) return; _checked = value; Invalidate(); CheckedChanged?.Invoke(this, EventArgs.Empty); }
    }
    public void SetSilently(bool v) { _checked = v; Invalidate(); }

    public ToggleSwitch() { Size = new Size(D(36), D(20)); }

    protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        if (_checked) Gfx.FillRound(g, r, r.Height / 2, Hover ? Mix(Accent, Color.White, 0.1) : Accent);
        else
        {
            Gfx.FillRound(g, r, r.Height / 2, Hover ? Mix(Track, Fg, 0.08) : Track);
            Gfx.StrokeRound(g, r, r.Height / 2, Border);
        }
        var k = Height - D(6);
        var x = _checked ? Width - k - D(3) : D(3);
        using var b = new SolidBrush(_checked ? Color.White : Dim);
        g.FillEllipse(b, x, D(3), k, k);
    }
}

/// <summary>Плитка режима: цветной кружок, название и описание.</summary>
public sealed class ModeTile : PaintedControl
{
    public string Title = "", Sub = "";
    public Color C1, C2;
    bool _selected;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        Gfx.FillRound(g, r, D(10), _selected ? Mix(Accent, Card, Dark ? 0.82 : 0.88) : Hover ? CardHover : Mix(Fg, Card, Dark ? 0.965 : 0.975));
        Gfx.StrokeRound(g, r, D(10), _selected ? Accent : Hover ? Mix(Accent, Border, 0.6) : Border, _selected ? D(1.6) : 1);

        var d = D(26);
        var cr = new RectangleF(D(10), (Height - d) / 2f, d, d);
        using (var lb = new LinearGradientBrush(cr, C1, C2, 45f)) g.FillEllipse(lb, cr);
        using (var p = new Pen(Color.FromArgb(60, Fg), 1)) g.DrawEllipse(p, cr);

        var tx = D(10) + d + D(9);
        TextRenderer.DrawText(g, Title, F(9.25f, true), new Rectangle(tx, D(9), Width - tx - D(6), D(20)), Fg,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Sub, F(8.25f), new Rectangle(tx, D(29), Width - tx - D(6), D(18)), Dim,
            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
}

/// <summary>Выпадающий список в стиле темы.</summary>
public sealed class FlatCombo : ComboBox
{
    public FlatCombo()
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        ItemHeight = D(24);
        Font = F(9.75f);
        BackColor = Mix(Fg, Card, Dark ? 0.95 : 0.97);
        ForeColor = Fg;
        Cursor = Cursors.Hand;
    }

    // Закрытый список не переключается колесом — колесо прокручивает страницу
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x020A && IsHandleCreated && !DroppedDown && WheelForward.TryForward(this, ref m)) return;
        base.WndProc(ref m);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var b = new SolidBrush(sel ? Mix(Accent, Card, 0.6) : BackColor)) e.Graphics.FillRectangle(b, e.Bounds);
        var r = e.Bounds;
        r.X += D(6);
        TextRenderer.DrawText(e.Graphics, Items[e.Index]?.ToString(), Font, r, sel ? Color.White : Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Тестовая таблица: шкала серого, RGB-градиенты и цвета для проверки настроек.</summary>
public sealed class TestPattern : PaintedControl
{
    public TestPattern() { Cursor = Cursors.Default; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = Prepare(e);
        g.SmoothingMode = SmoothingMode.None;
        var w = Width;
        var rowH = Height / 5;
        // 1. Ступени серого
        for (var i = 0; i < 16; i++)
        {
            var v = i * 17;
            using var b = new SolidBrush(Color.FromArgb(v, v, v));
            g.FillRectangle(b, i * w / 16, 0, w / 16 + 1, rowH);
        }
        // 2-4. Градиенты каналов
        Color[] ends = [Color.Red, Color.Lime, Color.Blue];
        for (var c = 0; c < 3; c++)
        {
            using var lb = new LinearGradientBrush(new Rectangle(0, 0, w, rowH), Color.Black, ends[c], 0f);
            g.FillRectangle(lb, 0, rowH * (c + 1), w, rowH);
        }
        // 5. Цвета: кожа, небо, листва, жёлтый, фиолетовый, оранжевый, бирюза, белый
        string[] sw = ["#E0AC8A", "#87BDEB", "#4E8B3A", "#FFD400", "#8E44AD", "#FF7F27", "#1ABC9C", "#FFFFFF"];
        for (var i = 0; i < sw.Length; i++)
        {
            using var b = new SolidBrush(ColorTranslator.FromHtml(sw[i]));
            g.FillRectangle(b, i * w / sw.Length, rowH * 4, w / sw.Length + 1, Height - rowH * 4);
        }
    }
}
