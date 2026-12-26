using System.Drawing.Drawing2D;
using static Lumyrix.UI.Theme;
using static Lumyrix.Loc;

namespace Lumyrix.Setup;

/// <summary>Мастер установки и удаления Lumyrix.</summary>
public sealed class SetupForm : Form
{
    public enum SetupMode { Install, Uninstall }

    readonly SetupMode _mode;
    readonly Image? _logo;
    int _page;
    bool _accepted, _desktop = true, _startMenu = true, _autostart, _launch = true, _removeData, _ok = true, _busy;
    string _dir;
    string? _error;

    readonly Panel _content;
    readonly Label _title, _step;
    readonly FlatButton _back, _next, _cancel;
    ProgressBarLite? _bar;
    Label? _progressText;

    public SetupForm(SetupMode mode)
    {
        _mode = mode;
        _dir = Installer.Installed()?.Dir ?? Installer.DefaultDir;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
        Theme.Apply("dark", "violet");

        Text = mode == SetupMode.Install ? "Lumyrix Setup" : "Lumyrix";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(D(736), D(526));
        BackColor = Bg;
        Font = F(9.75f);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        try
        {
            using var st = typeof(SetupForm).Assembly.GetManifestResourceStream("Lumyrix.app.png");
            if (st is not null) _logo = new Bitmap(st);
        }
        catch { }
        HandleCreated += (_, _) => { var v = 1; Core.Native.DwmSetWindowAttribute(Handle, 20, ref v, 4); };

        // Шапка
        var header = new Panel { Bounds = new Rectangle(0, 0, ClientSize.Width, D(80)), BackColor = Side };
        header.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Border });
        if (_logo is not null)
            header.Controls.Add(new PictureBox { Image = _logo, SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(D(28), D(18), D(42), D(42)), BackColor = Side });
        _title = new Label { Font = F(14f, true), ForeColor = Fg, BackColor = Side, AutoSize = true, Location = new Point(D(82), D(12)) };
        _step = new Label { Font = F(9.5f), ForeColor = Dim, BackColor = Side, AutoSize = true, Location = new Point(D(84), D(45)) };
        header.Controls.AddRange([_title, _step]);

        _content = new Panel { Bounds = new Rectangle(D(28), D(96), ClientSize.Width - D(56), D(350)), BackColor = Bg };

        // Кнопки
        var by = ClientSize.Height - D(56);
        _cancel = new FlatButton { Kind = BtnKind.Secondary, BackColor = Bg, Bounds = new Rectangle(ClientSize.Width - D(36) - D(120), by, D(120), D(34)) };
        _next = new FlatButton { Kind = BtnKind.Primary, BackColor = Bg, Bounds = new Rectangle(_cancel.Left - D(10) - D(140), by, D(140), D(34)) };
        _back = new FlatButton { Kind = BtnKind.Secondary, BackColor = Bg, Bounds = new Rectangle(_next.Left - D(10) - D(120), by, D(120), D(34)) };
        _cancel.Click += (_, _) => Close();
        _back.Click += (_, _) => { _page--; Render(); };
        _next.Click += async (_, _) => await NextAsync();

        var line = new Panel { Bounds = new Rectangle(0, by - D(18), ClientSize.Width, 1), BackColor = Border };
        Controls.AddRange([header, _content, line, _back, _next, _cancel]);
        Render();
    }

    int PageCount => _mode == SetupMode.Install ? 5 : 3;
    bool IsProgressPage => _mode == SetupMode.Install ? _page == 3 : _page == 1;
    bool IsLicensePage => _mode == SetupMode.Install && _page == 1;
    bool IsLastPage => _page == PageCount - 1;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy) { e.Cancel = true; return; }
        base.OnFormClosing(e);
    }

    void Render()
    {
        _title.Text = _mode == SetupMode.Install ? string.Format(T("Установка Lumyrix {0}"), Installer.Version) : T("Удаление Lumyrix");
        _step.Text = string.Format(T("Шаг {0} из {1}"), _page + 1, PageCount);
        _back.Text = T("Назад");
        _cancel.Text = T("Отмена");
        _back.Visible = _page > 0 && !IsProgressPage && !IsLastPage;
        _cancel.Visible = !IsProgressPage && !IsLastPage;
        _next.Visible = !IsProgressPage;
        _next.Enabled = !IsLicensePage || _accepted;
        _next.Text = _mode == SetupMode.Install
            ? _page switch { 2 => T("Установить"), 4 => T("Готово"), _ => T("Далее") }
            : _page switch { 0 => T("Удалить"), 2 => T("Готово"), _ => T("Далее") };
        if (IsLastPage) _next.Left = ClientSize.Width - D(36) - _next.Width;
        else _next.Left = _cancel.Left - D(10) - _next.Width;

        _content.SuspendLayout();
        var old = _content.Controls.Cast<Control>().ToArray();
        _content.Controls.Clear();
        foreach (var c in old) c.Dispose();
        if (_mode == SetupMode.Install)
        {
            switch (_page)
            {
                case 0: WelcomePage(); break;
                case 1: LicensePage(); break;
                case 2: OptionsPage(); break;
                case 3: ProgressPage(); break;
                default: FinishPage(); break;
            }
        }
        else
        {
            switch (_page)
            {
                case 0: UninstallPage(); break;
                case 1: ProgressPage(); break;
                default: FinishPage(); break;
            }
        }
        _content.ResumeLayout();
    }

    // ---------- Элементы ----------

    Label Para(string text, int y, float size = 10f, bool semibold = false, bool dim = false, Color? color = null)
    {
        var l = new Label
        {
            Text = text, Font = F(size, semibold), ForeColor = color ?? (dim ? Dim : Fg), BackColor = Bg, AutoSize = false,
            Location = new Point(0, y), Width = _content.Width,
        };
        l.Height = TextRenderer.MeasureText(text, l.Font, new Size(l.Width, 2000), TextFormatFlags.WordBreak).Height + D(4);
        _content.Controls.Add(l);
        return l;
    }

    int Switch(string text, int y, bool value, Action<bool> set)
    {
        var t = new ToggleSwitch { BackColor = Bg, Location = new Point(0, y) };
        t.SetSilently(value);
        t.CheckedChanged += (_, _) => set(t.Checked);
        var l = new Label { Text = text, Font = F(10f), ForeColor = Fg, BackColor = Bg, AutoSize = true, Location = new Point(t.Width + D(12), y + D(2)), Cursor = Cursors.Hand };
        l.Click += (_, _) => t.Checked = !t.Checked;
        _content.Controls.AddRange([t, l]);
        return y + D(36);
    }

    // ---------- Страницы установки ----------

    void WelcomePage()
    {
        var y = Para(T("Добро пожаловать в мастер установки Lumyrix"), 0, 15f, true).Bottom + D(10);
        y = Para(T("Lumyrix регулирует яркость и цветопередачу экрана: ночной, тёплый и холодный режимы, режимы для дальтоников, более 30 готовых профилей, тонкая настройка цвета, расписание и горячие клавиши."), y, 10.5f, dim: true).Bottom + D(26);
        y = Para(T("Язык / Language"), y, 9.5f, dim: true).Bottom + D(6);
        var cb = new FlatCombo { Width = D(240), Location = new Point(0, y) };
        cb.Items.AddRange(["Русский", "English"]);
        cb.SelectedIndex = En ? 1 : 0;
        cb.SelectedIndexChanged += (_, _) => { Loc.Lang = cb.SelectedIndex == 1 ? "en" : "ru"; BeginInvoke(Render); };
        _content.Controls.Add(cb);
        y += D(50);
        var inst = Installer.Installed();
        if (inst is { } i)
            y = Para(string.Format(T("Уже установлена версия {0}. Установка обновит программу, ваши настройки и режимы сохранятся."), i.Version), y, 9.5f, color: Accent).Bottom + D(8);
        Para(T("Для установки потребуются права администратора. Устанавливать .NET не нужно — всё необходимое уже внутри."), y, 9.5f, dim: true);
    }

    void LicensePage()
    {
        var y = Para(T("Лицензионное соглашение"), 0, 14f, true).Bottom + D(4);
        y = Para(T("Прочитайте соглашение. Чтобы продолжить, примите его условия."), y, 9.5f, dim: true).Bottom + D(10);
        var card = new CardPanel { Bounds = new Rectangle(0, y, _content.Width, D(232)), BackColor = Card };
        var tb = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            BackColor = Card, ForeColor = Dim, Font = F(9f), Text = LicenseText.Get(En), TabStop = false,
            Bounds = new Rectangle(D(14), D(10), card.Width - D(22), card.Height - D(20)),
        };
        tb.HandleCreated += (_, _) => Core.Native.SetWindowTheme(tb.Handle, "DarkMode_Explorer", null);
        card.Controls.Add(tb);
        _content.Controls.Add(card);
        Switch(T("Я принимаю условия лицензионного соглашения"), card.Bottom + D(14), _accepted, v => { _accepted = v; _next.Enabled = v; });
    }

    void OptionsPage()
    {
        var y = Para(T("Папка установки"), 0, 12f, true).Bottom + D(8);
        var tb = new TextBox
        {
            Text = _dir, Font = F(10.5f), BackColor = Card, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(0, y + D(4)), Width = _content.Width - D(130),
        };
        var space = new Label { Font = F(9f), ForeColor = Dim, BackColor = Bg, AutoSize = true };
        void UpdateSpace()
        {
            try
            {
                var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(tb.Text))!).AvailableFreeSpace;
                space.Text = string.Format(T("Требуется около 50 МБ · свободно {0} ГБ"), (free / 1073741824.0).ToString("0.0"));
            }
            catch { space.Text = T("Укажите корректный путь к папке"); }
        }
        tb.TextChanged += (_, _) => { _dir = tb.Text.Trim(); UpdateSpace(); };
        var browse = new FlatButton { Kind = BtnKind.Secondary, Glyph = Glyph.Folder, Text = T("Обзор…"), BackColor = Bg, Bounds = new Rectangle(_content.Width - D(118), y, D(118), D(36)) };
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = T("Выберите папку для установки"), UseDescriptionForTitle = true, InitialDirectory = Directory.Exists(_dir) ? _dir : "" };
            if (dlg.ShowDialog(this) == DialogResult.OK)
                tb.Text = Path.GetFileName(dlg.SelectedPath).Equals("Lumyrix", StringComparison.OrdinalIgnoreCase) ? dlg.SelectedPath : Path.Combine(dlg.SelectedPath, "Lumyrix");
        };
        _content.Controls.AddRange([tb, browse]);
        space.Location = new Point(0, y + D(44));
        _content.Controls.Add(space);
        UpdateSpace();

        y += D(84);
        y = Para(T("Дополнительно"), y, 12f, true).Bottom + D(10);
        y = Switch(T("Создать ярлык на рабочем столе"), y, _desktop, v => _desktop = v);
        y = Switch(T("Добавить в меню «Пуск»"), y, _startMenu, v => _startMenu = v);
        y = Switch(T("Запускать Lumyrix вместе с Windows"), y, _autostart, v => _autostart = v);
        if (_error is not null) Para(_error, y + D(6), 9.5f, color: Danger);
    }

    void ProgressPage()
    {
        var y = Para(_mode == SetupMode.Install ? T("Установка…") : T("Удаление…"), 0, 15f, true).Bottom + D(26);
        _bar = new ProgressBarLite { Bounds = new Rectangle(0, y, _content.Width, D(10)), BackColor = Bg };
        _content.Controls.Add(_bar);
        _progressText = Para(T("Подготовка…"), y + D(22), 9.5f, dim: true);
    }

    void FinishPage()
    {
        var y = 0;
        var head = _mode == SetupMode.Install
            ? _ok ? T("Lumyrix установлена") : T("Установка не завершена")
            : _ok ? T("Lumyrix удалена") : T("Удаление не завершено");
        y = Para(head, y, 17f, true, color: _ok ? Fg : Danger).Bottom + D(10);
        if (!_ok)
        {
            Para(_error ?? "", y, 10f, dim: true);
            return;
        }
        if (_mode == SetupMode.Install)
        {
            y = Para(string.Format(T("Программа установлена в папку {0}. Её можно найти в меню «Пуск» и удалить через «Приложения» Windows."), _dir), y, 10.5f, dim: true).Bottom + D(14);
            y = Para(T("Подсказка: если экран стал слишком тёмным или странным, нажмите Ctrl+Alt+R — всё вернётся к обычному виду."), y, 9.5f, color: Accent).Bottom + D(20);
            Switch(T("Запустить Lumyrix"), y, _launch, v => _launch = v);
        }
        else Para(T("Оставшиеся файлы программы будут удалены через несколько секунд после закрытия этого окна."), y, 10.5f, dim: true);
    }

    // ---------- Удаление ----------

    void UninstallPage()
    {
        var y = Para(T("Удалить Lumyrix с этого компьютера?"), 0, 15f, true).Bottom + D(10);
        y = Para(T("Будут удалены программа, ярлыки, автозапуск и запись в списке приложений Windows. Цвета экрана вернутся к обычным."), y, 10.5f, dim: true).Bottom + D(24);
        Switch(T("Удалить также настройки и сохранённые режимы"), y, _removeData, v => _removeData = v);
    }

    // ---------- Действия ----------

    async Task NextAsync()
    {
        if (IsLastPage)
        {
            if (_mode == SetupMode.Install && _ok && _launch) Installer.LaunchUnelevated(Path.Combine(_dir, Installer.ExeName));
            Close();
            return;
        }

        if (_mode == SetupMode.Install && _page == 2)
        {
            if (!ValidateDir()) { Render(); return; }
            _page = 3;
            Render();
            await RunAsync(p => Installer.InstallAsync(_dir, _desktop, _startMenu, _autostart, Loc.Lang, p));
            return;
        }
        if (_mode == SetupMode.Uninstall && _page == 0)
        {
            _page = 1;
            Render();
            await RunAsync(async p =>
            {
                p.Report((30, T("Остановка программы и сброс цветов экрана…")));
                await Task.Run(() => Installer.Uninstall(_removeData));
                p.Report((100, T("Готово")));
            });
            return;
        }
        _page++;
        Render();
    }

    async Task RunAsync(Func<IProgress<(double, string)>, Task> work)
    {
        _busy = true;
        var progress = new Progress<(double Percent, string Text)>(v =>
        {
            if (_bar is not null) _bar.Value = v.Percent;
            if (_progressText is not null) _progressText.Text = v.Text;
        });
        try
        {
            await work(progress);
            await Task.Delay(400);
            _ok = true;
        }
        catch (UnauthorizedAccessException) { _ok = false; _error = T("Нет доступа к папке. Запустите установщик от имени администратора или выберите другую папку."); }
        catch (IOException ex) { _ok = false; _error = T("Не удалось записать файлы: ") + ex.Message; }
        catch (Exception ex) { _ok = false; _error = ex.Message; }
        _busy = false;
        _page = PageCount - 1;
        Render();
    }

    bool ValidateDir()
    {
        _error = null;
        try
        {
            var full = Path.GetFullPath(_dir);
            if (string.Equals(Path.GetPathRoot(full)?.TrimEnd('\\'), full.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                _error = T("Нельзя устанавливать программу в корень диска — выберите папку.");
                return false;
            }
            _dir = full;
            return true;
        }
        catch { _error = T("Укажите корректный путь к папке"); return false; }
    }

    /// <summary>Тонкая полоса прогресса в цветах программы.</summary>
    sealed class ProgressBarLite : Control
    {
        double _value;
        public double Value { get => _value; set { _value = Math.Clamp(value, 0, 100); Invalidate(); } }

        public ProgressBarLite()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            Gfx.FillRound(g, r, Height / 2f, Track);
            var w = (float)(r.Width * _value / 100);
            if (w < Height) return;
            using var lb = new LinearGradientBrush(new RectangleF(0, 0, Width, Height), ColorTranslator.FromHtml("#FFB347"), Accent, 0f);
            using var p = Gfx.Round(new RectangleF(0, 0, w, r.Height), Height / 2f);
            g.FillPath(lb, p);
        }
    }
}
