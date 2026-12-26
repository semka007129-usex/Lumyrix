namespace Lumyrix;

internal static class Program
{
    const string MutexName = "Lumyrix.SingleInstance.v1";
    internal const string ExitEventName = "Lumyrix.ExitForUpdate.v1";
    const string ShowEventName = "Lumyrix.ShowWindow.v1";

    [STAThread]
    static void Main(string[] args)
    {
        // Мастер установки (файл Lumyrix-Setup-*.exe) и мастер удаления (Lumyrix.exe --uninstall)
        var uninstall = Setup.Installer.IsUninstallMode(args);
        if (uninstall || Setup.Installer.IsSetupMode(args))
        {
            if (!Setup.Installer.IsAdmin() && Environment.GetEnvironmentVariable("LUMYRIX_SETUP_NOELEVATE") != "1")
            {
                Setup.Installer.RelaunchElevated(args);
                return;
            }
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var existing = AppSettings.Load();
            Loc.Lang = existing.Language;
            Application.Run(new Setup.SetupForm(uninstall ? Setup.SetupForm.SetupMode.Uninstall : Setup.SetupForm.SetupMode.Install));
            return;
        }

        using var mutex = new Mutex(true, MutexName, out var created);
        if (!created)
        {
            // Программа уже запущена — просим её показать окно
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { }
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, _) => { DisplayEngine.EmergencyReset(); Native.RestoreSystemCursors(); };
        Application.ThreadException += (_, e) =>
        {
            DisplayEngine.EmergencyReset();
            Native.RestoreSystemCursors();
            MessageBox.Show(e.Exception.Message, "Lumyrix", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var settings = AppSettings.Load();
        Loc.Lang = settings.Language;

        using var form = new MainForm(settings, settings.StartMinimized || args.Contains("--tray", StringComparer.OrdinalIgnoreCase));

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        using var stop = new ManualResetEvent(false);
        var listener = new Thread(() =>
        {
            WaitHandle[] handles = [stop, showEvent, exitEvent];
            while (true)
            {
                switch (WaitHandle.WaitAny(handles))
                {
                    case 0: return;
                    case 1:
                        try { form.BeginInvoke(form.ShowFromTray); } catch { return; }
                        break;
                    case 2:
                        try { form.BeginInvoke(form.ExitApp); } catch { }
                        return;
                }
            }
        }) { IsBackground = true };
        listener.Start();

        try { Application.Run(form); }
        finally
        {
            stop.Set();
            listener.Join();
        }
    }
}
