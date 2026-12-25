using LyricOverlay.Diagnostics;
using System.Diagnostics;
using System.Runtime.InteropServices;

static class Program {
    const string InstanceName = @"Local\TodAps.Lyrics.Desktop", ShowName = InstanceName + ".Show";

    [STAThread] static void Main(string[] args) {
        ApplicationConfiguration.Initialize();
        bool verify = args.Contains("--test");
        using var instance = new Mutex(false, InstanceName, out var first);
        if (!verify && !first) { ShowRunningCopy(); return; }

        var folder = verify
            ? Path.Combine(Environment.CurrentDirectory, "test-profile")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TodapsMusicLyrics");
        Log.Open(Path.Combine(folder, "logs"));
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("unhandled in window", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception ex) Log.Error("fatal", ex); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("unobserved task", e.Exception); e.SetObserved(); };

        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, verify ? null : ShowName);
        using var player = new Player(verify, folder);
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => player.ShowFromOutside(), null, -1, false);
        Application.Run(player);
        wait.Unregister(null);
    }

    static void ShowRunningCopy() {
        using var self = Process.GetCurrentProcess();
        foreach (var app in Process.GetProcessesByName(self.ProcessName)) {
            using (app) {
                if (app.Id == self.Id || app.SessionId != self.SessionId) continue;
                AllowSetForegroundWindow(app.Id);
                // The running copy may be hidden in the tray, where it has no main window.
                if (EventWaitHandle.TryOpenExisting(ShowName, out var show)) { using (show) show.Set(); return; }
                if (app.MainWindowHandle != IntPtr.Zero) SetForegroundWindow(app.MainWindowHandle);
                return;
            }
        }
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
}
