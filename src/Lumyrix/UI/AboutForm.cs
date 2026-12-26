using System.Diagnostics;
using static Lumyrix.UI.Theme;
using static Lumyrix.Loc;

namespace Lumyrix.UI;

/// <summary>Окно «О программе»: сведения, контакты правообладателя и лицензионное соглашение.</summary>
public sealed class AboutForm : Form
{
    public const string OwnerName = "mrsemkaz";
    public const string Telegram = "@mrsemkaz";
    public const string Discord = "mrsemkaz";
    public const string Email = "semka007129@gmail.com";

    public AboutForm(Image? logo)
    {
        Text = T("О программе Lumyrix");
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(D(780), D(680));
        BackColor = Bg;
        Font = F(9.75f);
        HandleCreated += (_, _) => { var v = Dark ? 1 : 0; Core.Native.DwmSetWindowAttribute(Handle, 20, ref v, 4); };

        var W = ClientSize.Width;
        // --- Шапка ---
        if (logo is not null)
            Controls.Add(new PictureBox { Image = logo, SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(D(28), D(24), D(72), D(72)), BackColor = Bg });
        var version = typeof(AboutForm).Assembly.GetName().Version?.ToString(3) ?? Application.ProductVersion;
        Controls.Add(new Label { Text = "Lumyrix", Font = F(20f, true), ForeColor = Fg, BackColor = Bg, AutoSize = true, Location = new Point(D(114), D(22)) });
        Controls.Add(new Label { Text = T("Яркость и цветопередача экрана под вашим контролем"), Font = F(10f), ForeColor = Dim, BackColor = Bg, AutoSize = true, Location = new Point(D(117), D(62)) });
        Controls.Add(new Label { Text = $"{T("Версия")} {version}   ·   © 2026 {OwnerName}. {T("Все права защищены.")}", Font = F(9f, true), ForeColor = Accent, BackColor = Bg, AutoSize = true, Location = new Point(D(117), D(86)) });

        // --- Сведения ---
        var info = new CardPanel { Bounds = new Rectangle(D(28), D(122), W - D(56), D(196)), BackColor = Card };
        (string K, string V, string? Link)[] rows =
        [
            (T("Автор и правообладатель"), OwnerName, null),
            ("Telegram", Telegram, "https://t.me/mrsemkaz"),
            ("Discord", Discord, null),
            ("E-mail", Email, "mailto:" + Email),
            (T("Лицензия"), T("Бесплатная, только для личного некоммерческого использования"), null),
            (T("Разработка"), T("Создано с использованием нейросетей"), null),
            (T("Система"), "Windows 10 / 11 (x64) · .NET 10", null),
        ];
        var y = D(14);
        foreach (var (k, v, link) in rows)
        {
            info.Controls.Add(new Label { Text = k, ForeColor = Muted, BackColor = Card, AutoSize = false, Bounds = new Rectangle(D(20), y, D(210), D(24)) });
            if (link is null)
                info.Controls.Add(new Label { Text = v, ForeColor = Fg, BackColor = Card, AutoSize = false, Bounds = new Rectangle(D(234), y, info.Width - D(254), D(24)), AutoEllipsis = true });
            else
            {
                var ll = new LinkLabel
                {
                    Text = v, BackColor = Card, AutoSize = true, Location = new Point(D(234), y),
                    LinkColor = Accent, ActiveLinkColor = Mix(Accent, Color.White, 0.3), VisitedLinkColor = Accent, LinkBehavior = LinkBehavior.HoverUnderline,
                };
                ll.LinkClicked += (_, _) => { try { Process.Start(new ProcessStartInfo(link) { UseShellExecute = true }); } catch { } };
                info.Controls.Add(ll);
            }
            y += D(25);
        }
        Controls.Add(info);

        // --- Кратко: можно / нельзя ---
        var half = (W - D(56) - D(12)) / 2;
        Controls.Add(Summary(new Rectangle(D(28), D(330), half, D(118)), T("Можно"), Success,
        [
            T("Пользоваться бесплатно на своём ПК"),
            T("Создавать свои режимы и настройки"),
            T("Удалить программу в любой момент"),
        ]));
        Controls.Add(Summary(new Rectangle(D(28) + half + D(12), D(330), half, D(118)), T("Нельзя без разрешения автора"), Danger,
        [
            T("Коммерческое использование и продажа"),
            T("Распространение и публикация копий"),
            T("Изменение, декомпиляция, выдача за свою"),
        ]));

        // --- Лицензионное соглашение ---
        Controls.Add(new Label { Text = T("Лицензионное соглашение"), Font = F(11f, true), ForeColor = Fg, BackColor = Bg, AutoSize = true, Location = new Point(D(28), D(460)) });
        var lic = new CardPanel { Bounds = new Rectangle(D(28), D(490), W - D(56), D(118)), BackColor = Card };
        var tb = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
            BackColor = Card, ForeColor = Dim, Font = F(9f), Text = LicenseText.Get(En),
            Bounds = new Rectangle(D(14), D(10), lic.Width - D(22), lic.Height - D(20)), TabStop = false,
        };
        tb.HandleCreated += (_, _) => Core.Native.SetWindowTheme(tb.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
        lic.Controls.Add(tb);
        Controls.Add(lic);

        // --- Кнопки ---
        var copy = new FlatButton { Kind = BtnKind.Secondary, Glyph = Glyph.Copy, Text = T("Скопировать контакты"), BackColor = Bg, Bounds = new Rectangle(D(28), D(624), D(210), D(40)) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText($"Lumyrix — {OwnerName}\nTelegram: {Telegram}\nDiscord: {Discord}\nE-mail: {Email}"); copy.Text = T("Скопировано"); } catch { }
        };
        var open = new FlatButton { Kind = BtnKind.Secondary, Glyph = Glyph.Doc, Text = T("Открыть файл лицензии"), BackColor = Bg, Bounds = new Rectangle(D(246), D(624), D(220), D(40)) };
        open.Click += (_, _) =>
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "LICENSE.txt");
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(AppSettings.DataDir);
                    path = Path.Combine(AppSettings.DataDir, "LICENSE.txt");
                    File.WriteAllText(path, LicenseText.Full);
                }
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        };
        var close = new FlatButton { Kind = BtnKind.Primary, Text = T("Закрыть"), BackColor = Bg, Bounds = new Rectangle(W - D(28) - D(130), D(624), D(130), D(40)) };
        close.Click += (_, _) => Close();
        Controls.AddRange([copy, open, close]);
        CancelButton = null;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
    }

    static CardPanel Summary(Rectangle bounds, string title, Color color, string[] lines)
    {
        var c = new CardPanel { Bounds = bounds, BackColor = Card };
        c.Controls.Add(new Label { Text = title, Font = F(10f, true), ForeColor = color, BackColor = Card, AutoSize = false, Bounds = new Rectangle(D(18), D(12), bounds.Width - D(30), D(24)) });
        var y = D(40);
        foreach (var l in lines)
        {
            c.Controls.Add(new Label { Text = "•  " + l, Font = F(9f), ForeColor = Dim, BackColor = Card, AutoSize = false, Bounds = new Rectangle(D(18), y, bounds.Width - D(30), D(22)), AutoEllipsis = true });
            y += D(23);
        }
        return c;
    }
}

/// <summary>Текст лицензионного соглашения (встроен в программу из LICENSE.txt).</summary>
public static class LicenseText
{
    static string? _full;

    public static string Full => _full ??= Load();

    static string Load()
    {
        try
        {
            using var st = typeof(LicenseText).Assembly.GetManifestResourceStream("Lumyrix.LICENSE.txt");
            if (st is not null) return new StreamReader(st).ReadToEnd();
        }
        catch { }
        return "© 2026 mrsemkaz. All rights reserved.";
    }

    /// <summary>Русская или английская часть соглашения.</summary>
    public static string Get(bool english)
    {
        var parts = Full.Split("==========================================================================================", 2);
        var text = parts.Length == 2 ? (english ? parts[1] : parts[0]) : Full;
        return text.Trim().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }
}

