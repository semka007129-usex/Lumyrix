using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace Lumyrix.Setup;

/// <summary>
/// Установка и удаление. Установщик — это сам Lumyrix.exe (сборка со встроенным .NET), запущенный под именем,
/// содержащим «Setup», или с ключом --setup. Деинсталлятор — Lumyrix.exe --uninstall.
/// </summary>
public static class Installer
{
    public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Lumyrix";
    public const string Publisher = "mrsemkaz";
    public const string ExeName = "Lumyrix.exe";
    const string AboutUrl = "https://t.me/mrsemkaz";

    public static string Version => typeof(Installer).Assembly.GetName().Version?.ToString(3) ?? "";

    public static string DefaultDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lumyrix");

    static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Lumyrix.lnk");

    static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Lumyrix.lnk");

    public static bool IsSetupMode(string[] args) =>
        args.Contains("--setup", StringComparer.OrdinalIgnoreCase) ||
        Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").Contains("setup", StringComparison.OrdinalIgnoreCase);

    public static bool IsUninstallMode(string[] args) => args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase);

    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Перезапуск с правами администратора (нужны для Program Files и списка приложений).</summary>
    public static bool RelaunchElevated(string[] args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, string.Join(" ", args.Select(a => $"\"{a}\"")))
            { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch { return false; }
    }

    /// <summary>Установленная версия и папка (или null).</summary>
    public static (string Dir, string Version)? Installed()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = root.OpenSubKey(UninstallKey);
            if (k?.GetValue("InstallLocation") is string dir && File.Exists(Path.Combine(dir, ExeName)))
                return (dir, k.GetValue("DisplayVersion") as string ?? "");
        }
        catch { }
        return null;
    }

    static void StopRunning()
    {
        using var self = Process.GetCurrentProcess();
        if (EventWaitHandle.TryOpenExisting(Program.ExitEventName, out var signal))
        {
            using (signal) signal.Set();
        }
        foreach (var p in Process.GetProcessesByName("Lumyrix"))
        {
            using (p)
            {
                if (p.Id == self.Id || p.HasExited || p.SessionId != self.SessionId) continue;
                if (signal != null && p.WaitForExit(6000)) continue;
                if (!p.HasExited) throw new InvalidOperationException(Loc.T("Закройте Lumyrix через меню значка в трее и повторите попытку."));
            }
        }
    }

    public static async Task InstallAsync(string dir, bool desktop, bool startMenu, bool autostart, string language,
        IProgress<(double Percent, string Text)> progress)
    {
        if (File.Exists(Path.Combine(dir, "LICENSE.txt")) && !File.Exists(Path.Combine(dir, ExeName)))
            throw new IOException(Loc.T("В этой папке уже есть LICENSE.txt. Выберите отдельную папку для Lumyrix."));
        progress.Report((2, Loc.T("Подготовка…")));
        StopRunning();

        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, ExeName);
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("Process path unknown");

        progress.Report((5, Loc.T("Копирование файлов программы…")));
        await Task.Run(() =>
        {
            var temp = Path.Combine(dir, $"Lumyrix-{Guid.NewGuid():N}.tmp");
            try
            {
                CopyToTemp();
                File.Move(temp, target, overwrite: true);
            }
            finally { TryDelete(temp); }

            void CopyToTemp()
            {
                using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
                var buffer = new byte[1 << 20];
                long total = input.Length, done = 0;
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, n);
                    done += n;
                    progress.Report((5 + 75.0 * done / total, string.Format(Loc.T("Копирование файлов программы… {0} из {1} МБ"),
                        (done / 1048576.0).ToString("0.0"), (total / 1048576.0).ToString("0.0"))));
                }
            }
        });
        File.WriteAllText(Path.Combine(dir, "LICENSE.txt"), LicenseText.Full, new UTF8Encoding(true));

        progress.Report((85, Loc.T("Регистрация программы в Windows…")));
        using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var k = root.CreateSubKey(UninstallKey, writable: true))
        {
            k.SetValue("DisplayName", "Lumyrix");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", Publisher);
            k.SetValue("DisplayIcon", $"\"{target}\",0");
            k.SetValue("InstallLocation", dir);
            k.SetValue("UninstallString", $"\"{target}\" --uninstall");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)(new FileInfo(target).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("URLInfoAbout", AboutUrl);
            k.SetValue("HelpLink", AboutUrl);
            k.SetValue("Comments", Loc.T("Яркость и цветопередача экрана"));
        }

        progress.Report((92, Loc.T("Создание ярлыков…")));
        if (startMenu) TryShortcut(StartMenuShortcut, target); else TryDelete(StartMenuShortcut);
        if (desktop) TryShortcut(DesktopShortcut, target); else TryDelete(DesktopShortcut);

        // Язык и автозапуск, выбранные в установщике, переходят в программу
        var settings = AppSettings.Load();
        settings.Language = language;
        settings.Autostart = autostart;
        settings.Save();
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (autostart) run.SetValue("Lumyrix", $"\"{target}\" --tray");
            else run.DeleteValue("Lumyrix", false);
        }
        catch { }

        progress.Report((100, Loc.T("Готово")));
    }

    public static void Uninstall(bool removeData)
    {
        var dir = Installed()?.Dir ?? throw new InvalidOperationException(Loc.T("Программа не установлена."));
        StopRunning();
        TryDelete(StartMenuShortcut);
        TryDelete(DesktopShortcut);
        TryDelete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Lumyrix.lnk"));
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            run?.DeleteValue("Lumyrix", false);
        }
        catch { }
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            root.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch { }
        ScheduleDeletion(dir, removeData);
    }

    /// <summary>Удаляет папку программы, когда текущий процесс завершится.</summary>
    static void ScheduleDeletion(string dir, bool removeData)
    {
        // Защита от удаления чего-то лишнего: только папка, где лежит Lumyrix.exe
        if (!File.Exists(Path.Combine(dir, ExeName)) || Path.GetPathRoot(dir)?.TrimEnd('\\') == dir.TrimEnd('\\')) return;
        // Передаём пути через окружение, чтобы cmd не перекодировал кириллицу
        // и не раскрывал последовательности %NAME% в именах каталогов.
        var system = Environment.SystemDirectory;
        var info = new ProcessStartInfo(Path.Combine(system, "cmd.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = system,
        };
        info.Environment["LX_DIR"] = dir;
        var command = @"ping.exe -n 3 127.0.0.1 >nul";
        // del не всегда меняет ERRORLEVEL для занятого файла. Проверяем его наличие
        // повторно и ограничиваем область каждого if, чтобы не пропустить очистку.
        for (int i = 0; i < 10; i++)
            command += @" & (if exist ""%LX_DIR%\Lumyrix.exe"" del /f /q ""%LX_DIR%\Lumyrix.exe"" 2>nul) & (if exist ""%LX_DIR%\Lumyrix.exe"" ping.exe -n 2 127.0.0.1 >nul)";
        command += @" & del /f /q ""%LX_DIR%\LICENSE.txt"" & rd ""%LX_DIR%""";
        if (removeData)
        {
            info.Environment["LX_DATA"] = AppSettings.DataDir;
            command += @" & rd /s /q ""%LX_DATA%""";
        }
        info.Arguments = "/d /v:off /c " + command;
        Process.Start(info)?.Dispose();
    }

    static void TryShortcut(string lnk, string target)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell")!;
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic l = shell.CreateShortcut(lnk);
            l.TargetPath = target;
            l.WorkingDirectory = Path.GetDirectoryName(target);
            l.IconLocation = $"{target},0";
            l.Description = Loc.T("Lumyrix — яркость и цветопередача экрана");
            l.Save();
        }
        catch { }
    }

    static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); } catch { }
    }

    /// <summary>Запуск установленной программы без прав администратора (через проводник).</summary>
    public static void LaunchUnelevated(string exe)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exe}\"") { UseShellExecute = false }); }
        catch { try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); } catch { } }
    }
}
