using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using LyricOverlay.Diagnostics;

namespace LyricOverlay.Lyrics;

/// <summary>One song of jw.org, as its public media catalogue describes it.</summary>
public sealed record JwItem(string Key, string Language, string Title, string Collection, double Duration, string Art, string Subtitles)
{
    public bool Video => Key.EndsWith("_VIDEO", StringComparison.Ordinal);
    /// <summary>"28. Título" is shown as its title; the number goes with the collection.</summary>
    public string Name => Number.Replace(Title, "");
    public string By => Number.Match(Title) is { Success: true } m ? $"{int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)} · {Collection}" : Collection;
    private static readonly Regex Number = new(@"^(\d{1,3})(?:\.\s+|\s+(?=\p{Lu}))", RegexOptions.Compiled);
}

/// <summary>
/// Songs played on jw.org or in JW Library. JW Library tells Windows neither title nor cover, but its length is exact
/// to the millisecond, and that identifies the recording in the public catalogue. Texts and times come from the same
/// public pages when a song plays. Nothing is bundled with the app and what is being played is not reported to anyone.
/// </summary>
public sealed class JwMedia(string folder, HttpMessageHandler? handler = null)
{
    private const string Api = "https://b.jw-cdn.org/apis/";
    /// <summary>The videos open with a title card: their voices enter this much later than in the audio edition.</summary>
    public const double VideoLead = .6;
    private static readonly string[] Categories = ["VODSJJMeetings", "VODOriginalSongs", "ChildrensSongs", "SJJMeetings", "SJJChorus", "AudioOriginalSongs", "AudioChildrenSongs", "SJJInstrumental", "Vocal", "KingdomMelodies"];
    private static readonly TimeSpan CatalogLife = TimeSpan.FromDays(5);
    private readonly HttpClient http = Client(handler);
    private readonly Dictionary<string, List<JwItem>> catalogs = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    private long retryAt;
    private bool complete;

    private static HttpClient Client(HttpMessageHandler? handler)
    {
        var client = new HttpClient(handler ?? new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 12_000_000 };
        // The site turns away programs that do not say who they are.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TodapsLyrics/" + AppInfo.Version);
        return client;
    }

    public static bool Library(string source) => source.Contains("WatchtowerBible", StringComparison.OrdinalIgnoreCase);

    /// <summary>A browser tab that may belong to jw.org. Its pages send their own title and no artist.</summary>
    public static bool Page(string source, string title, string artist) =>
        artist.Length == 0 && Players.Browser(source) && (title.Contains("jw.org", StringComparison.OrdinalIgnoreCase) || title.Contains(" | "));

    /// <summary>jw.org's code for a language of Windows.</summary>
    public static string Code(string iso) => iso switch
    { "es" => "S", "en" => "E", "pt" => "T", "fr" => "F", "it" => "I", "de" => "X", "ja" => "J", "ko" => "KO", "ru" => "U", "pl" => "P", "nl" => "O", "ro" => "M", _ => "E" };

    /// <summary>Reads the catalogue once per session, from disk while it is recent. Returns whether there is something new.</summary>
    public async Task<bool> LoadAsync(IEnumerable<string> languages)
    {
        if (complete || Environment.TickCount64 < retryAt || !await gate.WaitAsync(0)) return false;
        try
        {
            bool all = true, changed = false;
            foreach (var language in languages.Distinct().Take(3))
            {
                if (catalogs.ContainsKey(language)) continue;
                var path = Path.Combine(folder, $"jw-{language}.json");
                var saved = await Task.Run(() => ReadSaved(path));
                if (saved == null || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > CatalogLife)
                {
                    var fresh = await Download(language);
                    if (fresh != null)
                    {
                        saved = fresh;
                        try { Directory.CreateDirectory(folder); await File.WriteAllTextAsync(path, JsonSerializer.Serialize(fresh)); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("jw catalogue not saved", e); }
                    }
                }
                if (saved == null) { all = false; continue; }
                lock (catalogs) catalogs[language] = saved;
                changed = true;
            }
            complete = all;
            if (!all) retryAt = Environment.TickCount64 + 30_000;
            return changed;
        }
        finally { gate.Release(); }
    }

    private static List<JwItem>? ReadSaved(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<JwItem>>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private async Task<List<JwItem>?> Download(string language)
    {
        try
        {
            var pages = await Task.WhenAll(Categories.Select(async name =>
            {
                using var reply = await http.GetAsync($"{Api}mediator/v1/categories/{language}/{name}?detailed=1&clientType=www");
                // Some languages lack a collection.
                if (reply.StatusCode == HttpStatusCode.NotFound) return [];
                reply.EnsureSuccessStatusCode();
                return ReadCategory(await reply.Content.ReadAsStringAsync(), language);
            }));
            var list = pages.SelectMany(x => x).GroupBy(x => x.Key).Select(g => g.First()).ToList();
            return list.Count > 0 ? list : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        { Log.Info($"jw catalogue {language}: {e.GetType().Name}"); return null; }
    }

    public static List<JwItem> ReadCategory(string json, string language)
    {
        using var doc = JsonDocument.Parse(json);
        var category = doc.RootElement.GetProperty("category");
        var collection = Regex.Replace(Text(category, "name"), @"\s*\([^)]*\)", "");
        var result = new List<JwItem>();
        if (!category.TryGetProperty("media", out var media)) return result;
        foreach (var m in media.EnumerateArray())
        {
            string art = "", subtitles = "";
            if (m.TryGetProperty("images", out var images))
                foreach (var (shape, size) in new[] { ("sqr", "xl"), ("sqr", "lg"), ("cnt", "lg"), ("sqr", "md"), ("lsr", "xl"), ("sqs", "lg"), ("sqs", "sm") })
                    if (art.Length == 0 && images.TryGetProperty(shape, out var sizes)) art = Text(sizes, size);
            if (m.TryGetProperty("files", out var files))
                foreach (var f in files.EnumerateArray())
                    if (subtitles.Length == 0 && f.TryGetProperty("subtitles", out var s) && s.ValueKind == JsonValueKind.Object) subtitles = Text(s, "url");
            if (m.TryGetProperty("duration", out var d) && d.TryGetDouble(out var seconds) && seconds > 0)
                result.Add(new(Text(m, "languageAgnosticNaturalKey"), language, Text(m, "title").Trim(), collection, seconds, Official(art), Official(subtitles)));
        }
        return result;
    }

    private static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    /// <summary>Only the site's own servers are ever contacted.</summary>
    private static string Official(string link) => Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == "https" && (u.Host.EndsWith(".jw-cdn.org") || u.Host.EndsWith(".jw.org")) ? link : "";

    /// <summary>Finds the song being played by its exact length, helped by the title when there is one.</summary>
    public JwItem? Match(double seconds, string title, bool video, bool library)
    {
        if (seconds < 20) return null;
        List<JwItem> all;
        lock (catalogs) all = catalogs.Values.SelectMany(x => x).ToList();
        var page = PageTitle(title);
        // Every language but the first one can only win by being closer.
        var near = all.Where(x => Math.Abs(x.Duration - seconds) <= .06)
            .OrderByDescending(x => page.Length > 0 && TrackMatch.Key(x.Name) == page)
            .ThenBy(x => library && x.Video != video)
            .ThenBy(x => Math.Round(Math.Abs(x.Duration - seconds) / .006)).ToList();
        var best = near.FirstOrDefault();
        if (best == null || library) return best;
        return TrackMatch.Key(best.Name) == page || title.Contains("jw.org", StringComparison.OrdinalIgnoreCase) ? best : null;
    }

    /// <summary>"Canción 28: Título | Canción cristiana" → the title alone.</summary>
    private static string PageTitle(string title) => TrackMatch.Key(Regex.Replace(title.Split(" | ")[0], @"^(?:\p{L}+\s+\d+\s*[:.]\s*|\d+\.\s*)", ""));

    public async Task<LyricsResult> LyricsAsync(JwItem item)
    {
        try
        {
            if (item.Subtitles.Length > 0) return Result(ReadSubtitles(await http.GetStringAsync(item.Subtitles)));
            var parts = Regex.Match(item.Key, @"^pub-(.+)_(\d+)_(?:AUDIO|VIDEO)$");
            if (!parts.Success) return Result(null);
            var (pub, track) = (parts.Groups[1].Value, parts.Groups[2].Value);
            using var reply = await http.GetAsync($"{Api}pub-media/GETPUBMEDIALINKS?output=json&alllangs=0&fileformat=MP3&pub={Uri.EscapeDataString(pub)}&track={track}&langwritten={item.Language}&txtCMSLang={item.Language}");
            if (reply.StatusCode == HttpStatusCode.NotFound) return Result(null);
            reply.EnsureSuccessStatusCode();
            var (document, times) = ReadMarkers(await reply.Content.ReadAsStringAsync(), item);
            if (times.Count == 0) return Result(null);
            var html = await http.GetStringAsync($"https://www.jw.org/finder?wtlocale={item.Language}&docid={document}");
            return Result(Join(html, times, item.Video ? VideoLead : 0));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Info($"jw lyrics: {e.GetType().Name}");
            return new(LyricsState.Error, null, null);
        }
    }

    private static LyricsResult Result(LrcDocument? d) => new(d == null ? LyricsState.NotFound : LyricsState.Synced, d, null);

    /// <summary>Start and end of every paragraph, taken from the recording closest in length.</summary>
    public static (long Document, List<(int Paragraph, double From, double To)> Times) ReadMarkers(string json, JwItem item)
    {
        using var doc = JsonDocument.Parse(json);
        long document = 0; double off = double.MaxValue;
        var times = new List<(int, double, double)>();
        foreach (var file in doc.RootElement.GetProperty("files").GetProperty(item.Language).GetProperty("MP3").EnumerateArray())
        {
            if (!file.TryGetProperty("markers", out var markers) || markers.ValueKind != JsonValueKind.Object) continue;
            var gap = Math.Abs(file.GetProperty("duration").GetDouble() - item.Duration);
            if (gap >= off) continue;
            (off, document) = (gap, markers.GetProperty("documentId").GetInt64());
            times = markers.GetProperty("markers").EnumerateArray().Select(m =>
            {
                var from = Seconds(Text(m, "startTime"));
                return (m.GetProperty("mepsParagraphId").GetInt32(), from, from + Seconds(Text(m, "duration")));
            }).ToList();
        }
        return off <= 8 ? (document, times) : (0, []);
    }

    private static double Seconds(string clock) => TimeSpan.TryParse(clock, CultureInfo.InvariantCulture, out var t) ? t.TotalSeconds : 0;

    /// <summary>Pairs the paragraphs of the page with their times.</summary>
    public static LrcDocument? Join(string html, List<(int Paragraph, double From, double To)> times, double lead)
    {
        var texts = new Dictionary<int, string>();
        foreach (Match m in Regex.Matches(html, @"<(p|h[1-4]|li|div)\b[^>]*\bdata-pid=""(\d+)""[^>]*>(.*?)</\1>", RegexOptions.Singleline))
            texts.TryAdd(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), Clean(m.Groups[3].Value));
        var spans = times.Where(t => texts.GetValueOrDefault(t.Paragraph)?.Length > 0).Select(t => (t.From + lead, t.To + lead, texts[t.Paragraph])).ToList();
        // A page that lacks most lines belongs to something else.
        return spans.Count * 10 >= times.Count * 6 ? Timed(spans) : null;
    }

    public static LrcDocument? ReadSubtitles(string vtt)
    {
        var spans = new List<(double, double, string)>();
        foreach (var block in Regex.Split(vtt.Replace("\r", ""), @"\n\s*\n"))
        {
            var m = Regex.Match(block, @"(\d{2,}:\d{2}:\d{2}\.\d{3}|\d{2}:\d{2}\.\d{3})\s+-->\s+(\d{2,}:\d{2}:\d{2}\.\d{3}|\d{2}:\d{2}\.\d{3})[^\n]*\n(.+)", RegexOptions.Singleline);
            if (!m.Success) continue;
            var text = Clean(m.Groups[3].Value.Replace('\n', ' '));
            if (text.Length > 0) spans.Add((Seconds(Long(m.Groups[1].Value)), Seconds(Long(m.Groups[2].Value)), text));
        }
        return Timed(spans);
        static string Long(string clock) => clock.Count(c => c == ':') == 1 ? "00:" + clock : clock;
    }

    private static string Clean(string html)
    {
        var text = WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"<br\s*/?>", " "), "<[^>]+>", ""));
        text = Regex.Replace(text.Replace('\u00a0', ' '), @"[♪♫\u00ad\u200b\u2060]", "");
        // The number of the verse is not sung.
        return Regex.Replace(Regex.Replace(text, @"\s+", " ").Trim(), @"^\d{1,2}\.\s+", "");
    }

    /// <summary>Where the voices rest for a while, a blank line ends the verse instead of stretching it.</summary>
    private static LrcDocument? Timed(List<(double From, double To, string Text)> spans)
    {
        var lines = new List<LyricLine>();
        for (int i = 0; i < spans.Count; i++)
        {
            lines.Add(new(TimeSpan.FromSeconds(spans[i].From), spans[i].Text));
            var next = i + 1 < spans.Count ? spans[i + 1].From : double.MaxValue;
            if (spans[i].To > spans[i].From && next - spans[i].To > 1.2) lines.Add(new(TimeSpan.FromSeconds(spans[i].To), ""));
        }
        return LrcDocument.FromTimed(lines);
    }
}
