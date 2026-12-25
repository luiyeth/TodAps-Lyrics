using LyricOverlay.Diagnostics;
using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using System.Net.Http;
using System.Text.Json;
using Windows.Storage.Streams;

/// <summary>Cover from the Windows session, improved with a sharper copy of the same artwork.</summary>
sealed partial class Player {
    static readonly HttpClient artHttp = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 14_000_000 };
    int coverAttempts;
    bool hasArt, fetching;
    long retryCover;

    void ResetArt() { coverAttempts = 0; hasArt = false; fetching = false; retryCover = 0; }

    void RequestArt(IRandomAccessStreamReference? thumb, PlaybackSnapshot snap) {
        if (hasArt || fetching || coverAttempts >= 6 || Environment.TickCount64 < retryCover || thumb == null) return;
        fetching = true; coverAttempts++; retryCover = Environment.TickCount64 + 2000 * coverAttempts;
        _ = Cover(thumb, generation, snap);
    }

    async Task Cover(IRandomAccessStreamReference thumb, int v, PlaybackSnapshot snap) {
        try {
            using var stream = await thumb.OpenReadAsync();
            if (stream.Size is > 5_000_000 or 0) return;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            uint n = await reader.LoadAsync((uint)stream.Size); byte[] b = new byte[n]; reader.ReadBytes(b);
            if (v != generation || n == 0) return;
            Send(new { cover = Convert.ToBase64String(b) }); hasArt = true; _ = Upgrade(snap, v);
        } catch (Exception e) { Log.Error("cover", e); } finally { if (v == generation) fetching = false; }
    }

    static string Field(JsonElement e, string k) => e.TryGetProperty(k, out var f) ? f.ToString() : "";

    async Task Upgrade(PlaybackSnapshot song, int v) {
        try {
            if (!Spotify(song.SourceApp) || DjVoice.Is(song.SourceApp, song.Title, song.Artist, song.Duration.TotalSeconds) || song.Artist.Length == 0 || song.Title.Length == 0 || song.Duration.TotalSeconds > 1200) return;
            await Task.Delay(600); if (v != generation || IsDisposed) return;
            string name = TrackMatch.LeadArtist(song.Artist);
            string query = Uri.EscapeDataString(name + " " + song.Title);
            foreach (string region in new[] { "mx", "us" }) {
                if (v != generation || IsDisposed) return;
                using var doc = JsonDocument.Parse(await artHttp.GetStringAsync($"https://itunes.apple.com/search?term={query}&entity=song&country={region}&limit=12"));
                var results = doc.RootElement.GetProperty("results").EnumerateArray()
                    .Where(r => TrackMatch.Key(Field(r, "artistName")).Contains(TrackMatch.Key(name)) && TrackMatch.Key(Field(r, "trackName")) == TrackMatch.Key(song.Title))
                    .Where(r => song.Duration.TotalSeconds < 2 || !r.TryGetProperty("trackTimeMillis", out var m) || Math.Abs(m.GetDouble() / 1000 - song.Duration.TotalSeconds) < 5)
                    .OrderByDescending(r => TrackMatch.Key(Field(r, "collectionName")) == TrackMatch.Key(song.Album))
                    .Select(r => Field(r, "artworkUrl100")).Distinct().Take(2).ToList();
                foreach (var link in results) {
                    if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !uri.Host.EndsWith(".mzstatic.com", StringComparison.OrdinalIgnoreCase) || !link.Contains("100x100bb")) continue;
                    foreach (var size in eco ? new[] { 1200 } : [3000, 1600]) {
                        if (v != generation || IsDisposed) return;
                        try {
                            var data = await artHttp.GetByteArrayAsync(link.Replace("100x100bb", $"{size}x{size}bb"));
                            if (v != generation || IsDisposed) return;
                            if (data.Length > 5000) { Send(new { upgrade = Convert.ToBase64String(data) }); break; }
                        } catch (HttpRequestException) { }
                    }
                }
                if (results.Count > 0) return;
            }
        } catch (Exception ex) { Log.Error("artwork upgrade", ex); }
    }
}
