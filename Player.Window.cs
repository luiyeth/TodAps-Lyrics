using LyricOverlay.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

/// <summary>Positions in the preferences list shared with the interface (prefkeys in the HTML).</summary>
static class P {
    public const int Extra = 9, Language = 11, Eco = 12, Translate = 13, MiniOpacity = 14, Tray = 15, Hotkeys = 16, SkipUpdates = 17;
}

/// <summary>Window placement, floating mode, tray, global shortcuts, power saving and updates.</summary>
sealed partial class Player {
    sealed class WindowMemory {
        public int[]? Main { get; set; }
        public int[]? Mini { get; set; }
        public bool Maximized { get; set; }
        public DateTime UpdateCheck { get; set; }
    }

    int[] prefs = [];
    WindowMemory memory = new();
    bool compact, full, exiting, eco, powerSent, hotkeysOn, verified;
    Rectangle saved;
    FormWindowState state;
    NotifyIcon? tray;
    Version? newer;

    int Pref(int index) => index < prefs.Length ? prefs[index] : 0;
    static bool SystemEnglish => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "es";
    bool English => Pref(P.Language) switch { 1 => false, 2 => true, _ => SystemEnglish };
    string Say(string es, string en) => English ? en : es;

    // ---- Saved settings
    void LoadPrefs() {
        try { prefs = JsonSerializer.Deserialize<int[]>(File.ReadAllText(Path.Combine(folder, "look.json"))) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { prefs = []; }
        extra = Pref(P.Extra) == 1;
    }
    void SavePrefs() { if (prefs.Length > 0) WriteFile("look.json", JsonSerializer.Serialize(prefs)); }
    void LoadState() {
        try { memory = JsonSerializer.Deserialize<WindowMemory>(File.ReadAllText(Path.Combine(folder, "window.json"))) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { memory = new(); }
    }
    void SaveState() {
        if (compact) memory.Mini = Pack(Bounds);
        else if (!full) { memory.Maximized = WindowState == FormWindowState.Maximized; memory.Main = Pack(WindowState == FormWindowState.Normal ? Bounds : RestoreBounds); }
        WriteFile("window.json", JsonSerializer.Serialize(memory));
    }
    void WriteFile(string name, string text) {
        try {
            var path = Path.Combine(folder, name);
            File.WriteAllText(path + ".tmp", text); File.Move(path + ".tmp", path, true);
        } catch (Exception e) { Log.Error("settings not saved", e); }
    }
    static int[] Pack(Rectangle r) => [r.X, r.Y, r.Width, r.Height];
    /// <summary>Ignores positions left on a monitor that is no longer connected.</summary>
    static Rectangle? Unpack(int[]? v) {
        if (v is not { Length: 4 } || v[2] < 200 || v[3] < 60) return null;
        var r = new Rectangle(v[0], v[1], v[2], v[3]);
        return Screen.AllScreens.Any(s => { var o = Rectangle.Intersect(s.WorkingArea, r); return o.Width >= 120 && o.Height >= 50; }) ? r : null;
    }

    void ApplyPrefs(int[] values) {
        bool wasEnglish = English, wasTranslating = Pref(P.Translate) == 1;
        prefs = values;
        extra = Pref(P.Extra) == 1;
        SavePrefs(); UpdatePower(); UpdateOpacity(); UpdateTray(); UpdateHotkeys();
        if (wasEnglish != English || wasTranslating != (Pref(P.Translate) == 1)) _ = Translate(generation);
    }

    // ---- Window
    void PlaceWindow() {
        MinimumSize = new Size(520, 350);
        if (Unpack(memory.Main) is { } last) {
            StartPosition = FormStartPosition.Manual; Bounds = last;
            if (memory.Maximized) WindowState = FormWindowState.Maximized;
            return;
        }
        var area = Screen.PrimaryScreen!.WorkingArea;
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(Math.Min(1180, area.Width), Math.Min(755, area.Height));
    }

    void ToggleMini() { if (compact) ChangeView(false, false); else ChangeView(true, false); }
    void ToggleFull() => ChangeView(false, !full);

    void ChangeView(bool mini, bool fullscreen) {
        if (compact) memory.Mini = Pack(Bounds);
        if (!compact && !full) { state = WindowState; WindowState = FormWindowState.Normal; saved = Bounds; }
        var area = Screen.FromControl(this);
        compact = mini; full = fullscreen;
        MinimumSize = compact ? new Size(300, 80) : new Size(520, 350);
        FormBorderStyle = compact || full ? FormBorderStyle.None : FormBorderStyle.Sizable;
        TopMost = compact;
        if (compact) {
            var rect = area.WorkingArea; int w = Math.Min(810, rect.Width);
            Bounds = Unpack(memory.Mini) ?? new Rectangle(rect.Left + (rect.Width - w) / 2, rect.Bottom - 161, w, 137);
        }
        else if (full) Bounds = area.Bounds;
        else { Bounds = saved; WindowState = state == FormWindowState.Minimized ? FormWindowState.Normal : state; }
        UpdateOpacity(); UpdateMeter();
        Send(new { compact, full });
        if (!test) SaveState();
    }

    void UpdateOpacity() {
        var percent = Pref(P.MiniOpacity) is var p && p is >= 30 and < 100 && compact ? p : 100;
        if (Math.Abs(Opacity - percent / 100d) > .004) Opacity = percent / 100d;
    }

    /// <summary>Hands the drag to Windows: 2 moves, 10 to 17 resize from an edge or corner.</summary>
    void DragWindow(int part) {
        ReleaseCapture(); SendMessage(Handle, 0xA1, part, 0);
        if (compact) { memory.Mini = Pack(Bounds); if (!test) SaveState(); }
    }

    // ---- Tray
    void UpdateTray() {
        if (Pref(P.Tray) != 1) { tray?.Dispose(); tray = null; return; }
        if (tray == null) {
            tray = new NotifyIcon { Icon = Icon, Text = "TodAps Lyrics", Visible = true };
            tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) BringUp(); };
            tray.BalloonTipClicked += (_, _) => BringUp();
        }
        var menu = new ContextMenuStrip();
        void Add(string text, Action action) => menu.Items.Add(text, null, (_, _) => action());
        Add(Say("Mostrar TodAps Lyrics", "Show TodAps Lyrics"), BringUp);
        Add(Say("Letras flotantes", "Floating lyrics"), () => { bool hidden = !Visible; BringUp(); if (!hidden || !compact) ToggleMini(); });
        menu.Items.Add(new ToolStripSeparator());
        Add(Say("Reproducir o pausar", "Play or pause"), () => _ = Command("toggle"));
        Add(Say("Canción anterior", "Previous song"), () => _ = Command("prev"));
        Add(Say("Canción siguiente", "Next song"), () => _ = Command("next"));
        menu.Items.Add(new ToolStripSeparator());
        Add(Say("Salir", "Exit"), Quit);
        var old = tray.ContextMenuStrip; tray.ContextMenuStrip = menu; old?.Dispose();
    }

    void HideToTray() {
        SaveState(); SavePrefs(); UpdateTray(); Hide();
        tray?.ShowBalloonTip(3000, "TodAps Lyrics", Say("Sigue abierta aquí. Usa Salir para cerrarla.", "Still running here. Use Exit to close it."), ToolTipIcon.None);
    }

    void Quit() { exiting = true; Close(); }

    void BringUp() {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) ShowWindowAsync(Handle, 9);
        Activate(); SetForegroundWindow(Handle);
    }

    public void ShowFromOutside() { try { if (IsHandleCreated) BeginInvoke(BringUp); } catch (InvalidOperationException) { } }

    // ---- Global shortcuts: Ctrl+Alt+O, L and T
    static readonly (int Id, Keys Key)[] Shortcuts = [(1, Keys.O), (2, Keys.L), (3, Keys.T)];

    void UpdateHotkeys() {
        bool wanted = Pref(P.Hotkeys) == 1 && !test;
        if (wanted == hotkeysOn || !IsHandleCreated) return;
        hotkeysOn = wanted;
        var taken = new List<string>();
        foreach (var (id, k) in Shortcuts) {
            if (!wanted) UnregisterHotKey(Handle, id);
            else if (!RegisterHotKey(Handle, id, 0x4003, (int)k)) taken.Add("Ctrl+Alt+" + k);
        }
        if (taken.Count > 0) { Log.Info("shortcut in use: " + string.Join(", ", taken)); Send(new { error = "hotkeys", detail = string.Join(", ", taken) }); }
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); hotkeysOn = false; UpdateHotkeys(); UpdateTray(); }

    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x0312) {
            switch ((int)m.WParam) {
                case 1: if (Visible && WindowState != FormWindowState.Minimized && GetForegroundWindow() == Handle) { if (tray != null) Hide(); else WindowState = FormWindowState.Minimized; } else BringUp(); break;
                case 2: if (!Visible || WindowState == FormWindowState.Minimized) { BringUp(); if (compact) break; } ToggleMini(); break;
                case 3: Send(new { nextTheme = true }); break;
            }
        }
        base.WndProc(ref m);
    }

    // ---- Power saving
    void UpdatePower() {
        bool on = Pref(P.Eco) == 1 || Pref(P.Eco) == 0 && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
        if (powerSent && on == eco) return;
        eco = on; meter.Interval = on ? 90 : 16;
        if (ready) { powerSent = true; Send(new { eco }); }
    }

    // ---- Updates
    async Task CheckUpdate(bool asked) {
        if (!asked && (Pref(P.SkipUpdates) == 1 || DateTime.UtcNow - memory.UpdateCheck < TimeSpan.FromHours(20))) return;
        try {
            newer = await new Updater().CheckAsync(AppInfo.Number);
            memory.UpdateCheck = DateTime.UtcNow;
            if (newer != null) ShowUpdate(); else if (asked) Send(new { update = "" });
        } catch (Exception e) { Log.Error("update check", e); if (asked) Send(new { error = "update" }); }
    }
    void ShowUpdate() { if (newer != null) Send(new { update = newer.ToString(3) }); }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle, int command);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle, int id, int modifiers, int key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle, int id);
}
