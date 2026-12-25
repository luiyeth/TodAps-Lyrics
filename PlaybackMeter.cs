using LyricOverlay.Diagnostics;
using Microsoft.Win32.SafeHandles;
using NAudio.CoreAudioApi;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Only scalar render peaks leave Core Audio. No samples or capture devices are opened.
// One background thread creates, reads and releases every Core Audio object; the window only gets the numbers.
sealed class PlaybackMeter : IDisposable {
    readonly List<MMDevice> devices = new();
    readonly List<AudioSessionControl> sessions = new();
    long refreshAt;
    bool spotify;
    public float Maximum { get; private set; }
    public int Matches { get; private set; }

    // Set by the window.
    public volatile bool Active, SpotifyOnly;
    public volatile int Interval = 16;

    readonly ManualResetEvent stop = new(false);
    Thread? thread;

    /// <summary>Starts reading. <paramref name="deliver"/> runs on the window's thread, one call pending at most.</summary>
    public void Start(Control window, Action<float> deliver) {
        if (thread != null) return;
        thread = new Thread(() => Run(window, deliver)) { IsBackground = true, Name = "meter", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    void Run(Control window, Action<float> deliver) {
        using var timer = PreciseTimer();
        var waits = timer == null ? null : new WaitHandle[] { stop, timer };
        var clock = Stopwatch.StartNew();
        IAsyncResult? post = null;
        double next = 0, postedAt = 0;
        float last = 0;
        try {
            while (true) {
                if (!Active) {
                    last = 0;
                    if (stop.WaitOne(200)) break;
                    continue;
                }
                double now = clock.Elapsed.TotalMilliseconds;
                next += Interval;
                if (next <= now || next > now + Interval) next = now + Interval;
                if (waits != null) {
                    long due = -(long)((next - now) * 10_000);
                    SetWaitableTimer(timer!.SafeWaitHandle, ref due, 0, 0, 0, false);
                    if (WaitHandle.WaitAny(waits) == 0) break;
                } else if (stop.WaitOne(Math.Max(1, (int)(next - now) - 2))) break;
                if (!Active) continue;
                float peak = Peak(SpotifyOnly);
                if (peak == 0 && last == 0) continue;
                now = clock.Elapsed.TotalMilliseconds;
                // A message lost while the window handle was recreated must not silence the meter.
                if (post is { IsCompleted: false } && now - postedAt < 1000) continue;
                try {
                    if (!window.IsHandleCreated) continue;
                    post = window.BeginInvoke(deliver, peak);
                    postedAt = now; last = peak;
                } catch (InvalidOperationException) { /* window closing */ }
            }
        }
        catch (Exception e) { Log.Error("meter", e); }
        finally { Release(); }
    }

    /// <summary>.NET waits move in 15.6 ms steps; this Windows timer does not. Null where unsupported.</summary>
    static WaitHandle? PreciseTimer() {
        var handle = CreateWaitableTimerEx(0, null, 2 /* high resolution */, 0x1F0003);
        if (handle.IsInvalid) { handle.Dispose(); return null; }
        var wait = new AutoResetEvent(false);
        wait.SafeWaitHandle.Dispose();
        wait.SafeWaitHandle = handle;
        return wait;
    }

    float Peak(bool spotifyOnly) {
        long now = Environment.TickCount64;
        try {
            if (now >= refreshAt || spotify != spotifyOnly) {
                Release();
                spotify = spotifyOnly;
                refreshAt = now + 2500;
                using var api = new MMDeviceEnumerator();
                if (!spotify) {
                    devices.Add(api.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia));
                } else {
                    foreach (var device in api.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)) {
                        devices.Add(device);
                        try {
                            var list = device.AudioSessionManager.Sessions;
                            for (int j = 0; j < list.Count; j++) {
                                var session = list[j];
                                try {
                                    using var p = Process.GetProcessById((int)session.GetProcessID);
                                    if (p.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase)) {
                                        sessions.Add(session);
                                        continue;
                                    }
                                } catch { /* session closed */ }
                                session.Dispose();
                            }
                        } catch { /* endpoint disconnected */ }
                    }
                }
                Matches = sessions.Count;
                if (!spotify || sessions.Count > 0) refreshAt = now + 12000;
            }
            float peak = 0;
            if (!spotify && devices.Count > 0) peak = devices[0].AudioMeterInformation.MasterPeakValue;
            foreach (var s in sessions) peak = Math.Max(peak, s.AudioMeterInformation.MasterPeakValue);
            Maximum = Math.Max(Maximum, peak);
            return peak;
        } catch {
            Release();
            refreshAt = now + 1500;
            return 0;
        }
    }

    void Release() {
        foreach (var session in sessions) try { session.Dispose(); } catch { /* endpoint disconnected */ }
        sessions.Clear();
        foreach (var device in devices) try { device.Dispose(); } catch { /* endpoint disconnected */ }
        devices.Clear();
    }

    public void Dispose() {
        stop.Set();
        // The event stays alive if the thread is stuck in the audio service.
        if (thread?.Join(1000) != false) stop.Dispose();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeWaitHandle CreateWaitableTimerEx(nint security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(SafeWaitHandle timer, ref long due, int period, nint routine, nint argument, bool resume);
}
