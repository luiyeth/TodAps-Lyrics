using System.Net;
using System.Text;
using System.Text.Json;
using LyricOverlay.Lyrics;
using LyricOverlay.Services;

/// <summary>Answers every request from memory, so no test depends on the network.</summary>
sealed class FakeHttp(Func<string, int, (int Status, string Body)> answer) : HttpMessageHandler
{
    public List<string> Urls { get; } = [];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        Urls.Add(request.RequestUri!.ToString());
        var (status, body) = answer(Urls[^1], Urls.Count);
        if (status == 0) throw new HttpRequestException("offline");
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) });
    }
}

public class LrclibTests
{
    const string Lrc = "[00:01.00]";

    static string Record(string title, double duration, string text, string artist = "Artista", bool instrumental = false,
        bool words = false, string album = "", long id = 1) => JsonSerializer.Serialize(new
        {
            id, trackName = title, artistName = artist, albumName = album, duration, instrumental,
            syncedLyrics = instrumental ? null : Lrc + text,
            lyricsfile = $"version: 1\nlines:\n- text: {text}\n  start_ms: 1000\n  end_ms: 3000\n" +
                         (words ? $"  words:\n  - text: '{text}'\n    start_ms: 1000\n" : "")
        });

    static async Task<(LyricsResult Result, FakeHttp Http)> Get(Func<string, int, (int, string)> answer,
        string title = "Home", string artist = "Artista", string album = "", double duration = 200)
    {
        var http = new FakeHttp(answer);
        var provider = new LrclibProvider(http, _ => Task.CompletedTask);
        return (await provider.GetAsync(new(title, artist, album, default, TimeSpan.FromSeconds(duration), true, "Spotify")), http);
    }

    static Func<string, int, (int, string)> Search(params string[] records) => (_, _) => (200, "[" + string.Join(",", records) + "]");

    [Fact]
    public async Task Rejects_other_titles_and_artists_of_the_same_length()
    {
        var (result, _) = await Get(Search(Record("Home Alone Tonight", 200, "otra"), Record("Home", 200, "ajena", "Alguien Más"), Record("Home", 201, "correcta")));
        Assert.Equal("correcta", result.Document!.Lines[0].Text);
    }

    [Fact]
    public async Task Only_wrong_songs_means_not_found() =>
        Assert.Equal(LyricsState.NotFound, (await Get(Search(Record("Otra", 200, "otra")))).Result.State);

    [Theory]
    [InlineData(503), InlineData(429), InlineData(0)]
    public async Task Outages_are_retried_and_reported_as_errors(int status)
    {
        var (result, http) = await Get((_, _) => (status, ""));
        Assert.Equal(LyricsState.Error, result.State);
        Assert.Equal(3, http.Urls.Count);
    }

    [Fact]
    public async Task Recovers_after_one_failure() =>
        Assert.Equal(LyricsState.Synced, (await Get((_, n) => n == 1 ? (503, "") : (200, "[" + Record("Home", 200, "ok") + "]"))).Result.State);

    [Fact]
    public async Task Search_reports_instrumentals() =>
        Assert.Equal(LyricsState.Instrumental, (await Get(Search(Record("Home", 200, "", instrumental: true)))).Result.State);

    [Fact]
    public async Task Unknown_length_does_not_pick_the_snippet()
    {
        var (result, _) = await Get(Search(Record("Home", 30, "fragmento"), Record("Home", 200, "completa"), Record("Home", 201, "completa")), duration: 0);
        Assert.Equal("completa", result.Document!.Lines[0].Text);
    }

    [Fact]
    public async Task Prefers_real_word_timings()
    {
        var (result, _) = await Get(Search(Record("Home", 200, "linea"), Record("Home", 200.8, "palabra", words: true)));
        Assert.Equal("palabra", result.Document!.Lines[0].Text);
        Assert.NotNull(result.WordTimings);
    }

    [Fact]
    public async Task Exact_record_without_word_timings_does_not_claim_them()
    {
        var (result, _) = await Get((url, _) => url.Contains("/api/get") ? (200, Record("Home", 200, "exacta")) : (200, "[]"), album: "Disco");
        Assert.Equal("exacta", result.Document!.Lines[0].Text);
        Assert.Null(result.WordTimings);
    }

    [Fact]
    public async Task Exact_record_survives_a_failed_search()
    {
        var (result, _) = await Get((url, _) => url.Contains("/api/get") ? (200, Record("Home", 200, "exacta")) : (500, ""), album: "Disco");
        Assert.Equal(LyricsState.Synced, result.State);
    }

    [Fact]
    public async Task Remix_needs_the_same_credits()
    {
        var (result, _) = await Get(Search(Record("Home - Remix", 200, "otra", "Alguien"), Record("Home", 200, "original")), title: "Home - Remix");
        Assert.Equal(LyricsState.NotFound, result.State);
    }

    [Fact]
    public async Task Lists_versions_for_manual_choice()
    {
        var provider = new LrclibProvider(new FakeHttp(Search(Record("Home", 260, "larga", id: 5), Record("Home", 200, "igual", id: 7))), _ => Task.CompletedTask);
        var list = await provider.ListAsync(new("Home", "Artista", "", default, TimeSpan.FromSeconds(200), true, ""));
        Assert.Equal([7, 5], list.Select(o => o.Id));
    }
}

public class NearestEditionTests
{
    static string Record(string title, double length, string? synced, string? plain = null, int id = 1) => JsonSerializer.Serialize(
        new { id, trackName = title, artistName = "Artista", albumName = "Disco", duration = length, instrumental = false, plainLyrics = plain, syncedLyrics = synced });

    static async Task<(LyricsResult Result, string Source)> Near(double seconds, params string[] records) =>
        await new LrclibProvider(new FakeHttp((_, _) => (200, "[" + string.Join(",", records) + "]")), _ => Task.CompletedTask)
            .NearestAsync(new("Home", "Artista", "Disco", default, TimeSpan.FromSeconds(seconds), true, "Spotify"));

    [Fact]
    public async Task Takes_the_closest_edition_and_says_so()
    {
        var (result, source) = await Near(208, Record("Home", 230, "[00:10.00]lejos", id: 1), Record("Home", 215, "[00:10.00]cerca", id: 2), Record("Home (Live)", 209, "[00:10.00]en vivo", id: 3));
        Assert.Equal(("cerca", "approx"), (result.Document!.Lines[0].Text, source));
    }

    [Fact]
    public async Task Leaves_other_recordings_alone()
    {
        var (result, _) = await Near(208, Record("Home", 300, "[00:10.00]extendida", id: 1), Record("Home (Club Mix)", 208, "[00:10.00]mezcla", id: 2), Record("Away", 208, "[00:10.00]otra", id: 3));
        Assert.Equal(LyricsState.NotFound, result.State);
    }

    [Fact]
    public async Task Words_without_times_are_spread_over_the_song()
    {
        var (result, source) = await Near(200, Record("Home", 200, null, "uno\ndos\n\ntres\ncuatro\ncinco"));
        var lines = result.Document!.Lines;
        Assert.Equal("plain", source);
        Assert.Equal(["uno", "dos", "tres", "cuatro", "cinco"], lines.Select(l => l.Text));
        Assert.True(lines.Zip(lines.Skip(1), (a, b) => a.Time < b.Time).All(x => x) && lines[^1].Time.TotalSeconds < 190);
    }

    [Fact]
    public async Task An_outage_is_not_a_missing_song()
    {
        var provider = new LrclibProvider(new FakeHttp((_, _) => (0, "")), _ => Task.CompletedTask);
        Assert.Equal(LyricsState.Error, (await provider.NearestAsync(new("Home", "Artista", "", default, TimeSpan.FromSeconds(200), true, ""))).Result.State);
    }

    [Fact]
    public void Songs_missed_by_an_older_search_are_asked_again()
    {
        var now = DateTime.UtcNow;
        Assert.False(new SongEntry { State = LyricsState.NotFound, Saved = now }.IsFresh(now));
        var entry = new SongEntry(); entry.SetLyrics(new(LyricsState.NotFound, null, ""), "lrclib", now);
        Assert.True(entry.IsFresh(now));
    }
}

public class TrackMatchTests
{
    [Theory]
    [InlineData("Hello", "Hello (2015 Remaster)")]
    [InlineData("Yellow - Remastered 2011", "Yellow")]
    [InlineData("Mónaco", "MONACO")]
    [InlineData("Stay (feat. Mikky Ekko)", "Stay")]
    [InlineData("Eres ft. Alguien", "Eres")]
    public void Same_title(string a, string b) => Assert.True(TrackMatch.SameTitle(a, b));

    [Theory]
    [InlineData("Home", "Homesick")]
    [InlineData("Amor", "Amor Prohibido")]
    public void Different_title(string a, string b) => Assert.False(TrackMatch.SameTitle(a, b));

    [Theory]
    [InlineData("Edward Sharpe", "Edward Sharpe & The Magnetic Zeros")]
    [InlineData("Rihanna, Mikky Ekko", "Rihanna")]
    [InlineData("Café Tacvba", "Cafe Tacvba")]
    [InlineData("Beatles", "The Beatles")]
    public void Same_artist(string a, string b) => Assert.True(TrackMatch.SameArtist(a, b));

    [Fact]
    public void Different_artist() => Assert.False(TrackMatch.SameArtist("Adele", "Lionel Richie"));
}

public class TimingTests
{
    [Theory]
    [InlineData("1000", 9), InlineData("-500", 10.5), InlineData("+0", 10)]
    public void Positive_offset_shows_lyrics_sooner(string offset, double seconds) =>
        Assert.Equal(seconds, LrcDocument.Parse($"[offset:{offset}]\n[00:10.00]hola")!.Lines[0].Time.TotalSeconds);

    [Fact]
    public void Offset_moves_word_stamps_too()
    {
        var line = LrcDocument.Parse("[offset:1000]\n[00:10.00]<00:10.00>hola <00:12.50>mundo")!.Lines[0];
        Assert.Equal([9000, 11500], WordTiming.Build(line, TimeSpan.FromSeconds(14)).Select(w => w.StartMs));
    }

    [Fact]
    public void Reads_all_stamp_shapes() =>
        Assert.Equal([10, 11.5, 12.25], LrcDocument.Parse("[00:10]a\n[00:11:50]b\n[00:12.250]c")!.Lines.Select(l => l.Time.TotalSeconds));

    [Fact]
    public void Line_only_documents_have_no_word_timings() =>
        Assert.Null(LyricsFileParser.Parse("lines:\n- text: hola mundo\n  start_ms: 1000\n  end_ms: 3000\n")!.Value.Words);

    [Fact]
    public void Syllables_stay_joined()
    {
        var words = LyricsFileParser.Parse("lines:\n- text: ever after\n  start_ms: 1000\n  end_ms: 3000\n  words:\n  - text: 'ev'\n    start_ms: 1000\n  - text: 'er '\n    start_ms: 1500\n  - text: 'after'\n    start_ms: 2000\n")!.Value.Words![0];
        Assert.Equal([false, true, false], words.Select(w => w.Glued));
    }

    [Fact]
    public void Words_follow_their_line_when_the_file_is_unordered()
    {
        var parsed = LyricsFileParser.Parse("lines:\n- text: b\n  start_ms: 5000\n  words:\n  - text: b\n    start_ms: 5000\n- text: a\n  start_ms: 1000\n  words:\n  - text: a\n    start_ms: 1000\n")!.Value;
        Assert.Equal(parsed.Document.Lines.Select(l => l.Text), parsed.Words!.Select(w => w[0].Text));
    }

    [Fact]
    public void Words_do_not_crawl_through_a_long_pause()
    {
        var words = WordTiming.Build(new LyricLine(TimeSpan.FromSeconds(10), "Hola mundo"), TimeSpan.FromSeconds(30));
        Assert.True(words[^1].EndMs < 13_000);
    }

    [Fact]
    public void Old_ansi_files_keep_their_accents()
    {
        Assert.Equal("corazón", LrcFile.Read(Encoding.Latin1.GetBytes("[00:12.00]corazón"))!.Document!.Lines[0].Text);
        Assert.Equal("corazón", LrcFile.Read(Encoding.UTF8.GetBytes("[00:12.00]corazón"))!.Document!.Lines[0].Text);
        Assert.Null(LrcFile.Read("sin tiempos"u8.ToArray()));
    }
}

public sealed class SongStoreTests : IDisposable
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "todaps-tests-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    static PlaybackSnapshot Song(string title, double seconds = 200) => new(title, "Artista", "", default, TimeSpan.FromSeconds(seconds), true, "Spotify");

    static LyricsResult Lyrics() => new(LyricsState.Synced, LrcDocument.Parse("[00:01.00]hola mundo\n[00:03.00]\n[00:05.00]adiós"), "lrclib",
        [[new("hola", 1000, 1500), new("mundo", 1500, 2000, true)], [], []], 42);

    [Fact]
    public void Lyrics_and_adjustments_come_back_intact()
    {
        var store = new SongStore(_folder);
        var key = SongStore.KeyFor(Song("Uno"));
        var entry = new SongEntry { DelayTicks = -3 };
        entry.SetLyrics(Lyrics(), "lrclib", DateTime.UtcNow);
        store.Save(key, entry);

        var back = store.Load(key)!;
        Assert.Equal(-3, back.DelayTicks);
        Assert.True(back.IsFresh(DateTime.UtcNow));
        var result = back.GetLyrics()!;
        Assert.Equal(["hola mundo", "", "adiós"], result.Document!.Lines.Select(l => l.Text));
        Assert.Equal(3, result.WordTimings!.Count);
        Assert.True(result.WordTimings[0][1].Glued);
    }

    [Fact]
    public void Unknown_length_is_never_saved() => Assert.Null(SongStore.KeyFor(Song("Uno", 0)));

    [Fact]
    public void Missing_lyrics_are_asked_again_the_next_day()
    {
        var entry = new SongEntry();
        entry.SetLyrics(new(LyricsState.NotFound, null, null), "", DateTime.UtcNow.AddDays(-1));
        Assert.False(entry.IsFresh(DateTime.UtcNow));
    }

    [Fact]
    public void Clean_up_keeps_what_the_user_chose()
    {
        var store = new SongStore(_folder, 1);
        for (var i = 0; i < 4; i++)
        {
            var entry = new SongEntry { DelayTicks = i == 0 ? 5 : 0, Choice = i == 1 ? LyricsChoice.Manual : LyricsChoice.Auto };
            entry.SetLyrics(Lyrics(), "lrclib", DateTime.UtcNow);
            store.Save(SongStore.KeyFor(Song("Canción " + i)), entry);
            File.SetLastWriteTimeUtc(Path.Combine(_folder, SongStore.KeyFor(Song("Canción " + i)) + ".json"), DateTime.UtcNow.AddMinutes(i));
        }
        store.Trim();
        Assert.Equal([true, true, false, true], Enumerable.Range(0, 4).Select(i => store.Load(SongStore.KeyFor(Song("Canción " + i))) != null));
        store.ClearDownloads();
        Assert.Equal(5, store.Load(SongStore.KeyFor(Song("Canción 0")))!.DelayTicks);
        Assert.Null(store.Load(SongStore.KeyFor(Song("Canción 0")))!.Lines);
        Assert.NotNull(store.Load(SongStore.KeyFor(Song("Canción 1")))!.Lines);
        Assert.Null(store.Load(SongStore.KeyFor(Song("Canción 3"))));
    }

    [Fact]
    public void Damaged_file_is_ignored()
    {
        Directory.CreateDirectory(_folder);
        var key = SongStore.KeyFor(Song("Uno"));
        File.WriteAllText(Path.Combine(_folder, key + ".json"), "{roto");
        Assert.Null(new SongStore(_folder).Load(key));
    }
}

public class ServiceTests
{
    static string Reply(string text, object? status = null) =>
        JsonSerializer.Serialize(new { responseData = new { translatedText = text }, responseStatus = status ?? 200, quotaFinished = false });

    [Fact]
    public async Task Translates_repeated_lines_once()
    {
        var http = new FakeHttp((_, _) => (200, Reply("uno\ndos")));
        var result = await new Translator(http).TranslateAsync(["one", "♪", "two", "one"], "es");
        Assert.Equal(["uno", null, "dos", "uno"], result);
        Assert.Single(http.Urls);
    }

    [Fact]
    public async Task Merged_lines_are_paired_again()
    {
        var http = new FakeHttp((url, _) => (200, Reply(url.Contains("%0A") ? "uno dos" : url.Contains("q=one") ? "uno" : "dos")));
        Assert.Equal(["uno", "dos"], await new Translator(http).TranslateAsync(["one", "two"], "es"));
    }

    [Fact]
    public async Task Same_language_and_daily_limit()
    {
        Assert.Equal([null], await new Translator(new FakeHttp((_, _) => (200, Reply("PLEASE SELECT TWO DISTINCT LANGUAGES", "403")))).TranslateAsync(["hola"], "es"));
        await Assert.ThrowsAsync<TranslationLimitException>(() => new Translator(new FakeHttp((_, _) => (429, ""))).TranslateAsync(["one"], "es"));
    }

    [Theory]
    [InlineData("v3.10.0", true), InlineData("v3.2.0", false), InlineData("v3.1.9", false), InlineData("v4.0", true)]
    public async Task Detects_newer_releases(string tag, bool newer)
    {
        var found = await new Updater(new FakeHttp((_, _) => (200, $$"""{"tag_name":"{{tag}}"}"""))).CheckAsync(new Version(3, 2, 0));
        Assert.Equal(newer, found is not null);
    }
}

public class DjVoiceTests
{
    const string App = "Spotify.exe";

    [Theory]
    [InlineData("Up next", "DJ X"), InlineData("DJ Livi", ""), InlineData("Hablando", "dj  lívi"), InlineData("Livi", "Livi")]
    [InlineData("DJ", "Spotify"), InlineData("DJ for you", "Spotify"), InlineData("Your DJ", ""), InlineData("AI DJ", "AI DJ")]
    [InlineData("Tu DJ", "Spotify"), InlineData("Welcome", "Spotify DJ")]
    [InlineData("Siguiente", "DJ Nico"), InlineData("Siguiente", "DJ Fabi"), InlineData("Hola", "DJ Nico"), InlineData("À suivre", "DJ Maïa"), InlineData("Up next", "DJ Somebody New")]
    public void Recognises_the_dj(string title, string artist) => Assert.True(DjVoice.Is(App, title, artist, 30));

    [Theory]
    [InlineData("Turn Down for What", "DJ Snake"), InlineData("Wild Thoughts", "DJ Khaled"), InlineData("Adagio", "DJ Tiësto")]
    [InlineData("Home", "Livingston"), InlineData("Noche", "DJ Nelson"), InlineData("DJ", "David Bowie"), InlineData("DJ", "Alizée")]
    [InlineData("Livi", "Real Artist"), InlineData("Yellow", "Coldplay"), InlineData("Djent", "Spotify"), InlineData("Advertisement", "")]
    public void Leaves_music_alone(string title, string artist) => Assert.False(DjVoice.Is(App, title, artist, 30));

    [Fact]
    public void Needs_Spotify_and_a_short_segment()
    {
        Assert.False(DjVoice.Is("chrome.exe", "Up next", "DJ X", 30));
        Assert.False(DjVoice.Is(App, "Up next", "DJ X", 151));
        // Spotify gives no length for these segments.
        Assert.True(DjVoice.Is(App, "Siguiente", "DJ Nico", 0));
        // A track of an artist with the same name, before and after its length is known.
        Assert.False(DjVoice.Is(App, "Mi canción", "DJ Alex", 0));
        Assert.False(DjVoice.Is(App, "Mi canción", "DJ Alex", 140));
        Assert.True(DjVoice.Is("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Up next", "DJ X", 0));
    }
}
