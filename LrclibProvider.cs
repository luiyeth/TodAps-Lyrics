using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using LyricOverlay.Diagnostics;
using LyricOverlay.Services;

namespace LyricOverlay.Lyrics;

/// <summary>
/// LRCLIB (lrclib.net): free, keyless, community lyrics. The exact endpoint is tried first.
/// The search fallback filters by title, artist and duration, because the same song is
/// published as radio edits, live versions and 30-second snippets alike.
/// </summary>
public sealed class LrclibProvider
{
    /// <summary>
    /// How far a search hit's duration may differ from the playing track. Anything looser
    /// starts matching other edits, which is the classic cause of drifting lyrics.
    /// </summary>
    private const double DurationTolerance = 2.5;

    /// <summary>Radio edits and album versions are rarely further apart than this.</summary>
    private const double NearestEdition = 32;

    /// <summary>Seconds of duration mismatch that real word timings are worth.</summary>
    private const double WordSyncBonus = 1.25;

    private readonly HttpClient _http;
    private readonly Func<TimeSpan, Task> _wait;

    public LrclibProvider(HttpMessageHandler? handler = null, Func<TimeSpan, Task>? wait = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"TodapsLyrics/{AppInfo.Version} (https://github.com/luiyeth/TodAps-Lyrics)");
        _wait = wait ?? Task.Delay;
    }

    private static string Credit(string text) =>
        TrackMatch.Key(Regex.Replace(text, @"(?i)\b(?:feat(?:uring)?|ft)\b\.?", " "));

    private static string Field(JsonElement item, string key) =>
        item.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() ?? "" : "";

    private static double Seconds(JsonElement item) =>
        item.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;

    // Some Windows sessions only expose the lead artist. LRCLIB also has a
    // solo-English transcription filed under this exact bilingual remix title.
    private static bool IsLeidenVersion(PlaybackSnapshot song) =>
        TrackMatch.Key(song.Title) == "thisiswhatfallinginlovefeelslikeleonleidenremix" &&
        Credit(song.Artist) is "jvke" or "jvkeleonleiden" or "leonleidenjvke";

    private static bool MatchesVersion(JsonElement record, PlaybackSnapshot song)
    {
        string title = Field(record, "trackName"), artist = Field(record, "artistName");
        if (!TrackMatch.IsRemix(song.Title) && !TrackMatch.IsRemix(title))
            return TrackMatch.SameTitle(title, song.Title) && TrackMatch.SameArtist(artist, song.Artist);

        if (TrackMatch.Key(title) != TrackMatch.Key(song.Title)) return false;
        string credit = Credit(artist);
        if (IsLeidenVersion(song))
        {
            if (credit is not ("jvkeleonleiden" or "leonleidenjvke")) return false;
        }
        else if (credit != Credit(song.Artist)) return false;

        return song.Duration.TotalSeconds <= 1 ||
            Math.Abs(Seconds(record) - song.Duration.TotalSeconds) <= DurationTolerance;
    }

    public async Task<LyricsResult> GetAsync(PlaybackSnapshot snapshot)
    {
        try
        {
            if (IsLeidenVersion(snapshot))
            {
                return await SearchAsync(snapshot with
                {
                    Artist = "JVKE, Leon Leiden",
                    Title = "this is what falling in love feels like - Leon Leiden Remix"
                });
            }
            if (string.IsNullOrWhiteSpace(snapshot.Album)) return await SearchAsync(snapshot);

            var seconds = snapshot.Duration.TotalSeconds;
            var url = "https://lrclib.net/api/get" +
                      $"?artist_name={Uri.EscapeDataString(snapshot.Artist)}" +
                      $"&track_name={Uri.EscapeDataString(snapshot.Title)}" +
                      $"&album_name={Uri.EscapeDataString(snapshot.Album)}" +
                      (seconds is > 1 and < 3600 ? $"&duration={(int)Math.Round(seconds)}" : "");

            var (status, body) = await FetchAsync(url);
            if (status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return await SearchAsync(snapshot);
            if (body is null) return Failure($"lrclib HTTP {(int)status}");

            using var record = JsonDocument.Parse(body);
            var exact = MatchesVersion(record.RootElement, snapshot) ? ReadRecord(record.RootElement) : null;
            if (exact is { State: LyricsState.Instrumental } or { WordTimings: not null }) return exact;

            // Another transcription of the same recording may carry real word timings.
            var better = await SearchAsync(snapshot);
            if (exact is not { State: LyricsState.Synced }) return better;
            return better is { State: LyricsState.Synced, WordTimings: not null } ? better : exact;
        }
        catch (Exception ex)
        {
            Log.Error("lrclib lookup failed", ex);
            return Failure(ex.Message);
        }
    }

    /// <summary>
    /// For songs without lyrics at their exact length. A wider search first; then the closest edition of the
    /// same version ("approx"); then the words alone, spread over the song ("plain").
    /// </summary>
    public async Task<(LyricsResult Result, string Source)> NearestAsync(PlaybackSnapshot song)
    {
        var none = (new LyricsResult(LyricsState.NotFound, null, "no other edition"), "lrclib");
        var playing = song.Duration.TotalSeconds;
        if (playing is <= 20 or > 3600 || TrackMatch.IsRemix(song.Title)) return none;
        string title = TrackMatch.BaseTitle(song.Title), artist = TrackMatch.LeadArtist(song.Artist);
        var failed = 0;
        var found = new Dictionary<long, (double Off, double Cost, LyricsResult Result, string Plain)>();
        foreach (var url in new[] { "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(artist + " " + title), SearchUrl(title, artist) })
        {
            string? body = null;
            try { (_, body) = await FetchAsync(url); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { Log.Info($"lrclib wider search: {ex.GetType().Name}"); }
            if (body is null) { failed++; continue; }
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Array) continue;
            foreach (var record in json.RootElement.EnumerateArray())
            {
                string name = Field(record, "trackName");
                var length = Seconds(record);
                var cost = TrackMatch.Penalty(song.Title, name);
                // Another take or a remix is a different recording, not another edition.
                if (length <= 1 || cost >= 3 || TrackMatch.IsRemix(name) || !MatchesVersion(record, song)) continue;
                var result = ReadRecord(record);
                if (result.State == LyricsState.Instrumental) continue;
                found[result.Id] = (Math.Abs(length - playing), cost, result, Field(record, "plainLyrics"));
            }
        }
        var near = found.Values.Where(f => f.Off <= NearestEdition).OrderBy(f => f.Off + f.Cost).ToList();
        if (near.FirstOrDefault(f => f.Result.State == LyricsState.Synced) is { Result: { } synced } best)
            return (synced, best.Off <= DurationTolerance ? "lrclib" : "approx");
        foreach (var f in near)
            if (Spread(f.Plain, playing) is { } document) return (new LyricsResult(LyricsState.Synced, document, "plain", null, f.Result.Id), "plain");
        return failed == 2 ? (Failure("lrclib unreachable"), "lrclib") : none;
    }

    /// <summary>Words without times, placed along the song by the length of each line.</summary>
    public static LrcDocument? Spread(string plain, double seconds)
    {
        var lines = plain.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).ToList();
        if (lines.Count(l => l.Length > 0) < 4) return null;
        static double Weight(string line) => line.Length > 0 ? 14 + line.Length : 16;
        double from = Math.Clamp(seconds * .06, 3, 16), room = seconds * .95 - from, all = lines.Sum(Weight), at = 0;
        var timed = new List<LyricLine>();
        foreach (var line in lines)
        {
            if (line.Length > 0) timed.Add(new LyricLine(TimeSpan.FromSeconds(from + room * at / all), line));
            at += Weight(line);
        }
        return LrcDocument.FromTimed(timed);
    }

    /// <summary>Every synced transcription for the track, or for a free-text query, best match first.</summary>
    public async Task<IReadOnlyList<LyricsOption>> ListAsync(PlaybackSnapshot snapshot, string? query = null)
    {
        var url = string.IsNullOrWhiteSpace(query)
            ? SearchUrl(TrackMatch.BaseTitle(snapshot.Title), TrackMatch.LeadArtist(snapshot.Artist))
            : "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(query.Trim());
        var (status, body) = await FetchAsync(url);
        if (body is null) throw new HttpRequestException($"lrclib HTTP {(int)status}");

        using var json = JsonDocument.Parse(body);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return [];
        var length = snapshot.Duration.TotalSeconds;
        var options = new List<LyricsOption>();
        foreach (var record in json.RootElement.EnumerateArray())
        {
            var result = ReadRecord(record);
            if (result.State != LyricsState.Synced) continue;
            options.Add(new LyricsOption(result.Id, Field(record, "trackName"), Field(record, "artistName"),
                Field(record, "albumName"), Seconds(record), result.WordTimings is not null, result));
        }
        return options
            .OrderBy(o => (length > 1 ? Math.Abs(o.Duration - length) : 0) - (o.WordSync ? WordSyncBonus : 0))
            .ToList();
    }

    private static string SearchUrl(string title, string artist) =>
        "https://lrclib.net/api/search" +
        $"?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";

    private async Task<LyricsResult> SearchAsync(PlaybackSnapshot snapshot)
    {
        var (status, body) = await FetchAsync(SearchUrl(snapshot.Title, snapshot.Artist));
        // An outage is not the same as a song without lyrics: the caller retries the former.
        if (body is null)
            return status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest
                ? new LyricsResult(LyricsState.NotFound, null, "not on lrclib")
                : Failure($"lrclib HTTP {(int)status}");

        using var json = JsonDocument.Parse(body);
        if (json.RootElement.ValueKind != JsonValueKind.Array)
            return new LyricsResult(LyricsState.NotFound, null, "not on lrclib");

        var matches = json.RootElement.EnumerateArray()
            .Where(r => MatchesVersion(r, snapshot))
            .Select(r => (Record: r, Length: Seconds(r), Result: ReadRecord(r)))
            .ToList();

        var playing = snapshot.Duration.TotalSeconds;
        if (playing > 1)
        {
            // Drop other edits, live takes and snippets.
            matches.RemoveAll(m => m.Length > 1 && Math.Abs(m.Length - playing) > DurationTolerance);
        }
        else if (matches.Any(m => m.Length > 1))
        {
            // The player does not report a length: the most typical recording is the safest guess.
            var lengths = matches.Where(m => m.Length > 1).Select(m => m.Length).Order().ToList();
            playing = lengths[lengths.Count / 2];
        }

        var synced = matches.Where(m => m.Result.State == LyricsState.Synced).ToList();
        if (synced.Count == 0)
        {
            return matches.Any(m => m.Result.State == LyricsState.Instrumental)
                ? new LyricsResult(LyricsState.Instrumental, null, "instrumental")
                : new LyricsResult(LyricsState.NotFound, null, "no lrclib match at this duration");
        }

        var album = TrackMatch.Key(snapshot.Album);
        return synced
            .OrderBy(m => (m.Length > 1 ? Math.Abs(m.Length - playing) : DurationTolerance)
                + TrackMatch.Penalty(snapshot.Title, Field(m.Record, "trackName"))
                - (m.Result.WordTimings is not null ? WordSyncBonus : 0)
                - (album.Length > 0 && TrackMatch.Key(Field(m.Record, "albumName")) == album ? .3 : 0))
            .First().Result;
    }

    /// <summary>Retries what is worth retrying: network errors, rate limits and server failures.</summary>
    private async Task<(HttpStatusCode Status, string? Body)> FetchAsync(string url)
    {
        for (var attempt = 0; ; attempt++)
        {
            var pause = TimeSpan.FromSeconds(attempt == 0 ? .7 : 2);
            try
            {
                using var response = await _http.GetAsync(url);
                if (response.IsSuccessStatusCode) return (response.StatusCode, await response.Content.ReadAsStringAsync());
                var code = (int)response.StatusCode;
                if (attempt == 2 || code != 429 && code < 500) return (response.StatusCode, null);
                if (response.Headers.RetryAfter?.Delta is { } asked)
                {
                    if (asked > TimeSpan.FromSeconds(10)) return (response.StatusCode, null);
                    if (asked > pause) pause = asked;
                }
            }
            catch (Exception ex) when (attempt < 2 && ex is HttpRequestException or TaskCanceledException)
            {
                Log.Info($"lrclib attempt {attempt + 1} failed: {ex.GetType().Name}");
            }
            await _wait(pause);
        }
    }

    private static LyricsResult Failure(string message) => new(LyricsState.Error, null, message);

    private static LyricsResult ReadRecord(JsonElement root)
    {
        var id = root.TryGetProperty("id", out var number) && number.ValueKind == JsonValueKind.Number ? number.GetInt64() : 0;
        if (root.TryGetProperty("instrumental", out var instrumental) && instrumental.ValueKind == JsonValueKind.True)
            return new LyricsResult(LyricsState.Instrumental, null, "instrumental", null, id);

        // Every record ships a "lyricsfile", but only some of them hold word timings.
        var timed = LyricsFileParser.Parse(Field(root, "lyricsfile"));
        if (timed is { Words: not null })
            return new LyricsResult(LyricsState.Synced, timed.Value.Document, "lrclib word sync", timed.Value.Words, id);

        var parsed = LrcDocument.Parse(Field(root, "syncedLyrics")) ?? timed?.Document;
        return parsed is null
            ? new LyricsResult(LyricsState.NotFound, null, "no synced lyrics", null, id)
            : new LyricsResult(LyricsState.Synced, parsed, "lrclib.net", null, id);
    }
}
