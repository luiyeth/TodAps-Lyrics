using NAudio.CoreAudioApi;
using System.Diagnostics;

// Only scalar render peaks leave Core Audio. No samples or capture devices are opened.
sealed class PlaybackMeter : IDisposable {
    readonly List<MMDevice> devices = new();
    readonly List<AudioSessionControl> sessions = new();
    long refreshAt;
    bool spotify;
    public float Maximum { get; private set; }
    public int Matches { get; private set; }

    public float Peak(bool spotifyOnly) {
        long now = Environment.TickCount64;
        try {
            if (now >= refreshAt || spotify != spotifyOnly) {
                Dispose();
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
            Dispose();
            refreshAt = now + 1500;
            return 0;
        }
    }

    public void Dispose() {
        foreach (var session in sessions) session.Dispose();
        sessions.Clear();
        foreach (var device in devices) device.Dispose();
        devices.Clear();
    }
}
