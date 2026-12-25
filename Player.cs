using LyricOverlay.Diagnostics;
using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Windows.Media.Control;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

/// <summary>Hosts the interface and connects it with the Windows media session.</summary>
sealed partial class Player : Form {
    static readonly Color Night = Color.FromArgb(10, 7, 24);
    readonly System.Windows.Forms.Timer clock = new() { Interval = 560 };
    readonly PlaybackMeter meter = new();
    readonly string folder;
    readonly bool test;
    WebView2 web = new();
    Manager? manager;
    Session? active;
    string mode = "spotify", key = "";
    bool busy, ready, meterPlaying, spotifyMeter;
    int generation;
    readonly Queue<long> crashes = new();

    public Player(bool verify, string profile) {
        test = verify; folder = profile;
        store = new SongStore(Path.Combine(folder, "songs"));
        Text = "TodAps Lyrics"; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); BackColor = Night;
        LoadPrefs(); LoadState(); PlaceWindow();
        clock.Tick += async (_, _) => { UpdatePower(); UpdateMeter(); await Poll(); };
        Resize += (_, _) => UpdateMeter();
        VisibleChanged += (_, _) => UpdateMeter();
        FormClosing += (_, e) => {
            if (!exiting && !test && Pref(P.Tray) == 1 && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideToTray(); return; }
            SavePrefs(); SaveState();
        };
        FormClosed += (_, _) => { ready = false; Advance(); clock.Dispose(); meter.Dispose(); tray?.Dispose(); };
        Shown += async (_, _) => {
            await Boot();
            _ = Task.Run(store.Trim);
            if (!test) await CheckUpdate(false);
        };
    }

    static string Resource(string name) {
        using var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("TodapsMusic." + name)!);
        return r.ReadToEnd();
    }

    string Page() => Resource("TodapsMusic.html")
        .Replace("%%PREFS%%", JsonSerializer.Serialize(prefs))
        .Replace("%%SYSLANG%%", SystemEnglish ? "en" : "es")
        .Replace("%%VERSION%%", AppInfo.Version)
        .Replace("%%MIT%%", System.Net.WebUtility.HtmlEncode(Resource("LICENSE-LyricsOverlay.txt") + "\n\nNAudio · WASAPI\n" + Resource("LICENSE-NAudio.txt")));

    /// <summary>Creates the web view. Also used to start over when its process dies.</summary>
    async Task Boot() {
        ready = false;
        try {
            Directory.CreateDirectory(folder);
            var view = web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Night };
            Controls.Add(view);
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(folder, "WebView"));
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false; core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false; core.Settings.IsZoomControlEnabled = false; core.Settings.IsSwipeNavigationEnabled = false;
            core.NavigationStarting += (_, e) => { if (ready) e.Cancel = true; };
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.ProcessFailed += (_, e) => BeginInvoke(() => Recover(view, e.ProcessFailedKind));
            core.WebMessageReceived += async (_, e) => {
                try { await Command(e.TryGetWebMessageAsString()); }
                catch (Exception ex) { Log.Error("command failed", ex); Send(new { error = "action" }); }
            };
            core.NavigationCompleted += async (_, _) => {
                if (view != web) return;
                ready = true; key = ""; Advance(); powerSent = false;
                Send(new { compact, full });
                UpdatePower(); ShowUpdate(); meter.Start(this, SendPeak);
                if (test && !verified) { verified = true; await Verify(); return; }
                clock.Start(); await Poll();
            };
            view.NavigateToString(Page());
        } catch (WebView2RuntimeNotFoundException) {
            MessageBox.Show(Say("Falta Microsoft Edge WebView2. Vuelve a ejecutar el instalador de TodAps Lyrics con conexión a internet para instalarlo.",
                "Microsoft Edge WebView2 is missing. Run the TodAps Lyrics installer again with an internet connection to install it."),
                "TodAps Lyrics", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Quit();
        } catch (Exception e) {
            Log.Error("start failed", e);
            if (!IsDisposed) { MessageBox.Show(Say("No se pudo abrir TodAps Lyrics. ", "TodAps Lyrics could not start. ") + e.Message, "TodAps Lyrics"); Quit(); }
        }
    }

    async void Recover(WebView2 failed, CoreWebView2ProcessFailedKind kind) {
        Log.Info("web process failed: " + kind);
        // Helper processes restart by themselves.
        if (IsDisposed || failed != web || kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
        ready = false;
        long now = Environment.TickCount64;
        crashes.Enqueue(now);
        while (now - crashes.Peek() > 120_000) crashes.Dequeue();
        if (crashes.Count > 3) {
            MessageBox.Show(Say("La vista de letras se cerró varias veces. Actualiza el controlador de la tarjeta gráfica y vuelve a abrir TodAps Lyrics.",
                "The lyrics view closed several times. Update your graphics driver and open TodAps Lyrics again."), "TodAps Lyrics");
            Quit(); return;
        }
        Controls.Remove(failed); failed.Dispose();
        await Task.Delay(400);
        if (!IsDisposed) await Boot();
    }

    void Send(object data) {
        if (IsDisposed || !ready) return;
        try { web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data)); }
        catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { Log.Error("message not delivered", e); }
    }

    bool Metering => ready && meterPlaying && !compact && Visible && WindowState != FormWindowState.Minimized && mode != "local";
    void UpdateMeter() { meter.SpotifyOnly = spotifyMeter; meter.Active = Metering; }
    void SendPeak(float peak) { if (Metering) Send(new { peak = Math.Round(peak, 4) }); }

    /// <summary>Invalidates every pending request that belongs to the previous song.</summary>
    void Advance() { generation++; translating.Cancel(); translating = new(); }

    static bool Spotify(string id) => id.Contains("spotify", StringComparison.OrdinalIgnoreCase);
    static bool Playing(Session s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
    static bool Own(string id) => id.Contains("TodapsMusic", StringComparison.OrdinalIgnoreCase) || id.Contains("TodapsLyrics", StringComparison.OrdinalIgnoreCase);

    async Task Poll() {
        if (!ready || busy || mode == "local") return;
        busy = true;
        try {
            int v = generation;
            manager ??= await Manager.RequestAsync();
            var current = manager.GetCurrentSession();
            var list = manager.GetSessions().Where(x => !Own(x.SourceAppUserModelId));
            var s = mode == "auto"
                ? list.OrderByDescending(Playing).ThenByDescending(x => Spotify(x.SourceAppUserModelId)).ThenByDescending(x => x.SourceAppUserModelId == current?.SourceAppUserModelId).FirstOrDefault()
                : list.FirstOrDefault(x => Spotify(x.SourceAppUserModelId));
            var m = s == null ? null : await s.TryGetMediaPropertiesAsync();
            if (v != generation || IsDisposed) return;
            if (s == null || m == null || string.IsNullOrWhiteSpace(m.Title)) {
                if (key != "") { key = ""; Advance(); }
                meterPlaying = false; active = null; song = null;
                Send(new { waiting = true }); return;
            }
            active = s;
            var info = s.GetPlaybackInfo(); var tl = s.GetTimelineProperties();
            var dur = tl.EndTime > tl.StartTime ? tl.EndTime : tl.MaxSeekTime;
            var pos = tl.Position; bool playing = Playing(s);
            meterPlaying = playing; spotifyMeter = Spotify(s.SourceAppUserModelId);
            var drift = DateTimeOffset.Now - tl.LastUpdatedTime;
            if (playing && drift.TotalSeconds >= 0 && drift.TotalSeconds < Math.Max(30, dur.TotalSeconds + 5)) pos += drift * (info?.PlaybackRate ?? 1);
            var snap = new PlaybackSnapshot(m.Title.Trim(), m.Artist.Trim(), m.AlbumTitle.Trim(), pos, dur, playing, s.SourceAppUserModelId);
            bool dj = DjVoice.Is(snap.SourceApp, snap.Title, snap.Artist, dur.TotalSeconds);
            // The timeline can lag behind the titles, so a late change of verdict counts as a new track.
            var next = string.Join("\u241f", snap.SourceApp, snap.Artist, snap.Title, snap.Album, dur.TotalSeconds > 1, dj);
            bool changed = next != key;
            if (changed) { key = next; Advance(); }
            Send(new {
                track = true, changed, dj, title = snap.Title, artist = snap.Artist, playing,
                position = Math.Max(0, pos.TotalSeconds), duration = Math.Max(0, dur.TotalSeconds),
                source = Spotify(snap.SourceApp) ? "Spotify" : Path.GetFileNameWithoutExtension(snap.SourceApp), rate = info?.PlaybackRate ?? 1
            });
            if (changed) {
                ResetArt();
                if (!dj) _ = Lookup(snap, generation);
                else {
                    // Nothing of the previous song stays editable, and the DJ is never stored.
                    song = null; songKey = null; entry = new(); shown = null;
                    Log.Info($"dj segment: {snap.Title} · {snap.Artist}");
                }
            }
            RequestArt(m.Thumbnail, snap);
        } catch (Exception e) {
            Log.Error("media session", e);
            manager = null; active = null; key = ""; Advance();
            Send(new { waiting = true, error = "session" });
        } finally { busy = false; UpdateMeter(); }
    }

    async Task Command(string cmd) {
        var cut = cmd.IndexOf(':');
        var (name, value) = cut < 0 ? (cmd, "") : (cmd[..cut], cmd[(cut + 1)..]);
        switch (name) {
            case "prefs": ApplyPrefs(JsonSerializer.Deserialize<int[]>(value) ?? []); return;
            case "extra" or "basic": extra = name == "extra"; if (song != null && entry.State == LyricsState.NotFound) await SearchAgain(); return;
            case "spotify" or "auto" or "local":
                mode = name; Advance(); key = ""; active = null; song = null; shown = null; UpdateMeter(); await Poll(); return;
            case "launch": OpenSpotify(); return;
            case "mini": ToggleMini(); return;
            case "full": ToggleFull(); return;
            case "move": if (compact) DragWindow(2); return;
            case "resize": if (compact && int.TryParse(value, out var edge) && edge is >= 10 and <= 17) DragWindow(edge); return;
            case "missingArt": hasArt = false; return;
            case "refresh": await SearchAgain(); return;
            case "versions": await ListVersions(value); return;
            case "pick": await Pick(value); return;
            case "songDelay": if (int.TryParse(value, out var ticks)) SetSongDelay(ticks); return;
            case "lrc": OpenLrc(value); return;
            case "clearSongs": Send(new { cleared = store.ClearDownloads() }); return;
            case "update": await CheckUpdate(true); return;
            case "openUpdate": Open(AppInfo.Releases + "/latest"); return;
            case "logs": Open(Path.Combine(folder, "logs")); return;
        }
        if (active == null) return;
        bool ok = name switch {
            "toggle" => await active.TryTogglePlayPauseAsync(),
            "prev" => await active.TrySkipPreviousAsync(),
            "next" => await active.TrySkipNextAsync(),
            "seek" => double.TryParse(value, CultureInfo.InvariantCulture, out var sec) && await active.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(sec).Ticks),
            _ => true
        };
        if (!ok) Send(new { error = "control" });
        await Poll();
    }

    void OpenSpotify() {
        try { Start("spotify:"); }
        catch (Exception e) { Log.Error("Spotify not opened", e); Send(new { error = "spotify" }); }
    }
    static void Open(string target) { try { Start(target); } catch (Exception e) { Log.Error("not opened", e); } }
    static void Start(string target) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
}
