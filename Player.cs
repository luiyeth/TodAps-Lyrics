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
    string mode = "auto", key = "", following = "";
    readonly Dictionary<string, (long Since, long Last)> heard = [];
    readonly JwMedia jw;
    bool busy, ready, meterPlaying, spotifyMeter;
    int generation;
    readonly Queue<long> crashes = new();

    public Player(bool verify, string profile) {
        test = verify; folder = profile;
        store = new SongStore(Path.Combine(folder, "songs")); jw = new JwMedia(Path.Combine(folder, "catalog"));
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

    bool Metering => ready && meterPlaying && Visible && WindowState != FormWindowState.Minimized && mode != "local";
    void UpdateMeter() { meter.SpotifyOnly = spotifyMeter; meter.Active = Metering; }
    void SendPeak(float peak) { if (Metering) Send(new { peak = Math.Round(peak, 4) }); }

    /// <summary>Invalidates every pending request that belongs to the previous song.</summary>
    void Advance() { generation++; translating.Cancel(); translating = new(); }

    static bool Spotify(string id) => id.Contains("spotify", StringComparison.OrdinalIgnoreCase);
    static bool Playing(Session s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
    static bool Own(string id) => id.Contains("TodapsMusic", StringComparison.OrdinalIgnoreCase) || id.Contains("TodapsLyrics", StringComparison.OrdinalIgnoreCase);

    /// <summary>The player that is sounding. The most recent music wins, wherever it comes from.</summary>
    async Task<Session?> Listen(Manager from) {
        var list = from.GetSessions().Where(x => !Own(x.SourceAppUserModelId)).ToList();
        if (mode == "spotify") return list.FirstOrDefault(x => Spotify(x.SourceAppUserModelId));
        long now = Environment.TickCount64;
        int sounding = list.Count(Playing);
        var names = new List<string>(); var all = new List<Players.Heard>();
        foreach (var s in list) {
            string id = s.SourceAppUserModelId, name = id + "#" + names.Count(n => n.StartsWith(id + "#", StringComparison.Ordinal));
            bool playing = Playing(s), music = true;
            var (since, last) = heard.GetValueOrDefault(name);
            // Players pause for an instant between two songs: that is not starting again.
            if (playing) { if (last == 0 || now - last > 3500) since = now; last = now; }
            heard[name] = (since, last);
            if (playing && sounding > 1) {
                try {
                    var m = await s.TryGetMediaPropertiesAsync(); var seconds = s.GetTimelineProperties().EndTime.TotalSeconds;
                    music = m != null && Players.Musical(id, m.Title, m.Artist, seconds);
                    // Song pages of jw.org look like any other tab: the catalogue tells them apart.
                    if (m != null && !music && JwMedia.Page(id, m.Title.Trim(), m.Artist.Trim())) {
                        music = jw.Match(seconds, m.Title, m.PlaybackType == Windows.Media.MediaPlaybackType.Video, false) != null;
                        if (!music) _ = LoadJw();
                    }
                }
                catch (System.Runtime.InteropServices.COMException) { music = false; }
            }
            names.Add(name); all.Add(new(id, playing, music, since, name == following));
        }
        int chosen = Players.Choose(all);
        following = chosen < 0 ? "" : names[chosen];
        return chosen < 0 ? null : list[chosen];
    }

    IEnumerable<string> JwLanguages => [JwMedia.Code(English ? "en" : "es"), JwMedia.Code(CultureInfo.InstalledUICulture.TwoLetterISOLanguageName), "S", "E"];

    async Task Poll() {
        if (!ready || busy || mode == "local") return;
        busy = true;
        try {
            int v = generation;
            manager ??= await Manager.RequestAsync();
            var s = await Listen(manager);
            var m = s == null ? null : await s.TryGetMediaPropertiesAsync();
            if (v != generation || IsDisposed) return;
            bool library = s != null && JwMedia.Library(s.SourceAppUserModelId);
            if (s == null || m == null || string.IsNullOrWhiteSpace(m.Title) && !library) {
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
            var snap = Describe(m, s.SourceAppUserModelId, library, pos, dur, playing);
            bool dj = DjVoice.Is(snap.SourceApp, snap.Title, snap.Artist, dur.TotalSeconds);
            // The timeline can lag behind the titles, so a late change of verdict counts as a new track.
            var next = string.Join("\u241f", snap.SourceApp, snap.Artist, snap.Title, snap.Album, dur.TotalSeconds > 1, dj);
            bool changed = next != key;
            if (changed) { key = next; Advance(); }
            Send(new {
                track = true, changed, dj, title = snap.Title, artist = snap.Artist, playing,
                position = Math.Max(0, pos.TotalSeconds), duration = Math.Max(0, dur.TotalSeconds),
                source = snap.Jw != null && !library ? "jw.org" : Players.Name(snap.SourceApp), rate = info?.PlaybackRate ?? 1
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

    PlaybackSnapshot Describe(GlobalSystemMediaTransportControlsSessionMediaProperties m, string id, bool library, TimeSpan pos, TimeSpan dur, bool playing) {
        string title = m.Title.Trim(), artist = m.Artist.Trim();
        if (library || JwMedia.Page(id, title, artist)) {
            if (jw.Match(dur.TotalSeconds, title, m.PlaybackType == Windows.Media.MediaPlaybackType.Video, library) is { } item)
                return new(item.Name, item.By, $"{item.Key}/{item.Language}", pos, dur, playing, id) { Jw = item };
            _ = LoadJw();
            if (title.Length == 0) return new("JW Library", artist, "", pos, dur, playing, id);
        }
        (title, artist, var album) = Players.Tidy(id, title, artist, m.AlbumTitle);
        return new(title, artist, album, pos, dur, playing, id);
    }

    async Task LoadJw() {
        try { await jw.LoadAsync(JwLanguages); }
        catch (Exception e) { Log.Error("jw catalogue", e); }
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
