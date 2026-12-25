using LyricOverlay.Diagnostics;
using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using System.Net.Http;
using System.Text.Json;
using Windows.Storage.Streams;

/// <summary>Cover from the Windows session, improved with a sharper copy of the same artwork.</summary>
sealed partial class Player {
    static readonly HttpClient artHttp = new() { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 14_000_000 };
    int coverAttempts, blankPolls;
    bool hasArt, fetching;
    long retryCover;

    void ResetArt() { coverAttempts = blankPolls = 0; hasArt = false; fetching = false; retryCover = 0; }

    void RequestArt(IRandomAccessStreamReference? thumb, PlaybackSnapshot snap) {
        if (hasArt || fetching || coverAttempts >= 6 || Environment.TickCount64 < retryCover) return;
        // Some players never hand over a cover, and others are only slow.
        if (thumb == null && snap.Jw is { Art.Length: 0 }) return;
        bool named = snap.Jw == null && thumb == null;
        if (named && (++blankPolls < 5 || !Searchable(snap))) return;
        fetching = true; coverAttempts++; retryCover = Environment.TickCount64 + 2000 * coverAttempts;
        _ = snap.Jw is { Art.Length: > 0 } item ? JwCover(item, generation) : thumb != null ? Cover(thumb, generation, snap) : NamedCover(snap, generation);
    }

    async Task Cover(IRandomAccessStreamReference thumb, int v, PlaybackSnapshot snap) {
        try {
            using var stream = await thumb.OpenReadAsync();
            if (stream.Size is > 5_000_000 or 0) return;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            uint n = await reader.LoadAsync((uint)stream.Size); byte[] b = new byte[n]; reader.ReadBytes(b);
            if (v != generation || n == 0) return;
            Send(new { cover = Convert.ToBase64String(b) }); hasArt = true; _ = Upgrade(snap, b, v);
        } catch (Exception e) { Log.Error("cover", e); } finally { if (v == generation) fetching = false; }
    }

    async Task JwCover(JwItem item, int v) {
        try {
            var data = await artHttp.GetByteArrayAsync(item.Art);
            if (v == generation) { Send(new { cover = Convert.ToBase64String(data) }); hasArt = true; }
        } catch (Exception e) { Log.Info($"jw cover: {e.GetType().Name}"); } finally { if (v == generation) fetching = false; }
    }

    async Task NamedCover(PlaybackSnapshot song, int v) {
        try {
            if (await Sleeve(song, v) is { } data && v == generation && !IsDisposed) { Send(new { cover = Convert.ToBase64String(data) }); hasArt = true; }
        } catch (Exception e) { Log.Info($"cover by name: {e.GetType().Name}"); } finally { if (v == generation) fetching = false; }
    }

    static bool Searchable(PlaybackSnapshot s) => s.Artist.Length > 0 && s.Title.Length > 0 && s.Duration.TotalSeconds is > 45 and < 1200;

    /// <summary>The album cover of this very recording: same artist, same title and same length.</summary>
    async Task<byte[]?> Sleeve(PlaybackSnapshot song, int v) {
        var words = Uri.EscapeDataString(TrackMatch.LeadArtist(song.Artist) + " " + TrackMatch.BaseTitle(song.Title));
        foreach (string region in new[] { "mx", "us" }) {
            if (v != generation || IsDisposed) return null;
            using var doc = JsonDocument.Parse(await artHttp.GetStringAsync($"https://itunes.apple.com/search?term={words}&entity=song&country={region}&limit=25"));
            var link = doc.RootElement.GetProperty("results").EnumerateArray()
                .Where(r => TrackMatch.SameArtist(Field(r, "artistName"), song.Artist) && TrackMatch.SameTitle(Field(r, "trackName"), song.Title) && IsApple(Field(r, "artworkUrl100")))
                .Select(r => (link: Field(r, "artworkUrl100"), off: r.TryGetProperty("trackTimeMillis", out var t) ? Math.Abs(t.GetDouble() / 1000 - song.Duration.TotalSeconds) : 99))
                .Where(x => x.off <= 6).OrderBy(x => x.off).Select(x => x.link).FirstOrDefault();
            if (link != null && await Large(link, v) is { } data) return data;
        }
        return null;
    }

    async Task<byte[]?> Large(string link, int v) {
        foreach (var size in eco ? new[] { 1200 } : [3000, 2000, 1200]) {
            try {
                var data = await artHttp.GetByteArrayAsync(link.Replace("100x100bb", $"{size}x{size}bb"));
                if (v != generation || IsDisposed) return null;
                if (data.Length > 5000) return data;
            } catch (HttpRequestException) { }
        }
        return null;
    }

    static string Field(JsonElement e, string k) => e.TryGetProperty(k, out var f) ? f.ToString() : "";

    static readonly int[] ArtRetrySeconds = [0, 15, 60, 180];

    /// <summary>Looks for the same picture in the size a television needs. Windows only hands over a small one.</summary>
    async Task Upgrade(PlaybackSnapshot song, byte[] small, int v) {
        if (song.Jw != null || DjVoice.Is(song.SourceApp, song.Title, song.Artist, song.Duration.TotalSeconds) || song.Artist.Length == 0 || song.Title.Length == 0 || song.Duration.TotalSeconds > 1200) return;
        foreach (var pause in ArtRetrySeconds) {
            await Task.Delay(600 + pause * 1000);
            if (v != generation || IsDisposed) return;
            try {
                // A video's thumbnail is a frame: the album cover of the same recording looks better.
                if (!await Sharper(song, small, v) && Players.Browser(song.SourceApp) && Searchable(song) && await Sleeve(song, v) is { } data && v == generation) Send(new { upgrade = Convert.ToBase64String(data) });
                return;
            }
            catch (Exception ex) { Log.Info($"artwork upgrade: {ex.GetType().Name}"); }
        }
    }

    async Task<bool> Sharper(PlaybackSnapshot song, byte[] small, int v) {
        var wanted = Fingerprint(small);
        if (wanted == null) return false;
        string name = TrackMatch.LeadArtist(song.Artist), title = TrackMatch.BaseTitle(song.Title), album = TrackMatch.BaseTitle(song.Album);
        var seen = new HashSet<string>();
        foreach (var (words, kind) in new[] { (name + " " + title, "song"), (name + " " + album, "album") }) {
            if (kind == "album" && song.Album.Length == 0) continue;
            foreach (string region in new[] { "mx", "us" }) {
                if (v != generation || IsDisposed) return true;
                using var doc = JsonDocument.Parse(await artHttp.GetStringAsync($"https://itunes.apple.com/search?term={Uri.EscapeDataString(words)}&entity={kind}&country={region}&limit=25"));
                var links = doc.RootElement.GetProperty("results").EnumerateArray()
                    .Where(r => TrackMatch.SameArtist(Field(r, "artistName"), song.Artist))
                    .OrderByDescending(r => TrackMatch.Key(Field(r, "collectionName")) == TrackMatch.Key(song.Album))
                    .ThenByDescending(r => TrackMatch.SameTitle(Field(r, "collectionName"), song.Album))
                    .Select(r => Field(r, "artworkUrl100")).Where(link => IsApple(link) && seen.Add(link)).Take(8).ToList();
                // The picture decides, not the names: every edition of an album has its own sleeve.
                var looks = await Task.WhenAll(links.Select(async link => {
                    try { return (link, off: Difference(wanted, Fingerprint(await artHttp.GetByteArrayAsync(link)))); }
                    catch (HttpRequestException) { return (link, off: double.MaxValue); }
                }));
                if (v != generation || IsDisposed) return true;
                foreach (var (link, off) in looks.Where(x => x.off < 13).OrderBy(x => x.off).Take(2)) {
                    if (await Large(link, v) is not { } data) continue;
                    Send(new { upgrade = Convert.ToBase64String(data) });
                    return true;
                }
            }
        }
        return false;
    }

    static bool IsApple(string link) => link.Contains("100x100bb") && Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host.EndsWith(".mzstatic.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>A 16 by 16 reduction, enough to tell two sleeves apart.</summary>
    static byte[]? Fingerprint(byte[] picture) {
        try {
            using var image = Image.FromStream(new MemoryStream(picture));
            using var tiny = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(tiny)) {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(image, 0, 0, 16, 16);
            }
            var result = new byte[768];
            for (int i = 0; i < 256; i++) { var c = tiny.GetPixel(i % 16, i / 16); (result[i * 3], result[i * 3 + 1], result[i * 3 + 2]) = (c.R, c.G, c.B); }
            return result;
        } catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.ExternalException) { return null; }
    }

    static double Difference(byte[] a, byte[]? b) => b == null ? double.MaxValue : a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
}
