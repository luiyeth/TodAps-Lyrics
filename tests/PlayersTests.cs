using System.Net;
using LyricOverlay.Lyrics;

public class PlayersTests
{
    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("Brave", "Brave")]
    [InlineData("MSEdge", "Edge")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App", "Apple Music")]
    [InlineData("WatchtowerBibleandTractSo.45909CDBADF3C_5rz59y55nfz3e!App", "JW Library")]
    [InlineData("Contoso.Tunes_abc123!App", "Tunes")]
    [InlineData(@"C:\Apps\MyPlayer.exe", "MyPlayer")]
    public void NamesThePlayer(string source, string name) => Assert.Equal(name, Players.Name(source));

    [Theory]
    [InlineData("Spotify.exe", "Hey - Live", "Banda", "Disco", "Hey - Live", "Banda")]
    [InlineData("Chrome", "Coldplay - Yellow (Official Video)", "Coldplay", "", "Yellow", "Coldplay")]
    [InlineData("Chrome", "(3) Yellow - YouTube", "Coldplay - Topic", "", "Yellow", "Coldplay")]
    [InlineData("MSEdge", "Queen – Bohemian Rhapsody [Official Audio]", "Un Fan", "", "Bohemian Rhapsody", "Queen")]
    [InlineData("Brave", "Yellow - Coldplay (Letra)", "ColdplayVEVO", "", "Yellow", "Coldplay")]
    [InlineData("Brave", "Yellow - Live", "Coldplay", "", "Yellow - Live", "Coldplay")]
    [InlineData("Brave", "Yellow - Remastered 2011", "Coldplay", "Parachutes", "Yellow - Remastered 2011", "Coldplay")]
    [InlineData("vlc.exe", "Coldplay - Yellow.mp3", "", "", "Yellow", "Coldplay")]
    [InlineData("foobar2000.exe", "Yellow", "Coldplay", "Parachutes", "Yellow", "Coldplay")]
    [InlineData("Brave", "Netflix", "", "", "Netflix", "")]
    public void TidiesTitles(string source, string title, string artist, string album, string wantTitle, string wantArtist)
    {
        var (t, a, _) = Players.Tidy(source, title, artist, album);
        Assert.Equal((wantTitle, wantArtist), (t, a));
    }

    [Fact]
    public void AppleMusicSplitsItsArtistField()
    {
        Assert.Equal(("Yellow", "Coldplay", "Parachutes"), Players.Tidy("AppleInc.AppleMusicWin_x!App", "Yellow", "Coldplay — Parachutes", ""));
    }

    [Fact]
    public void FollowsTheMusicThatBeganLast()
    {
        Players.Heard spotify = new("Spotify.exe", true, true, 100, true), other = new("AIMP.exe", true, true, 200, false), clip = new("Brave", true, false, 300, false);
        Assert.Equal(1, Players.Choose([spotify, other]));
        Assert.Equal(0, Players.Choose([spotify, clip]));
        // What sounds wins over what is paused, and a pause alone changes nothing.
        Assert.Equal(1, Players.Choose([spotify with { Playing = false }, clip]));
        Assert.Equal(0, Players.Choose([spotify with { Playing = false }, other with { Playing = false }]));
        Assert.Equal(-1, Players.Choose([]));
    }

    [Fact]
    public void KnowsAClipFromASong()
    {
        Assert.False(Players.Musical("Brave", "Netflix", "", 1357));
        Assert.False(Players.Musical("Brave", "Un clip", "Alguien", 18));
        Assert.True(Players.Musical("Brave", "Yellow", "Coldplay", 267));
        Assert.True(Players.Musical("WatchtowerBible.x!App", "", "", 141));
    }
}

public class JwMediaTests
{
    // Invented texts: the app never carries real ones.
    const string Category = """
    {"category":{"name":"Cantos (para probar)","media":[
      {"languageAgnosticNaturalKey":"pub-aa_7_VIDEO","title":"7. La mañana","duration":141.888,"images":{"sqr":{"md":"https://cms-imgp.jw-cdn.org/a.jpg"}},"files":[{"label":"240p"}]},
      {"languageAgnosticNaturalKey":"pub-aa_7_AUDIO","title":"7. La mañana","duration":140.784,"images":{"sqr":{"lg":"https://evil.example/a.jpg"}},"files":[{}]},
      {"languageAgnosticNaturalKey":"pub-bb_2_AUDIO","title":"El río","duration":141.888,"images":{},"files":[{"subtitles":{"url":"https://cfp2.jw-cdn.org/b.vtt"}}]}]}}
    """;

    sealed class Server(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(request.Headers.UserAgent.Count == 0 ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                : answer(request.RequestUri!.ToString()) is { } body
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static async Task<JwMedia> Ready(Func<string, string?>? more = null)
    {
        var jw = new JwMedia(Path.Combine(Path.GetTempPath(), "jw-" + Guid.NewGuid().ToString("N")), new Server(url => url.Contains("VODSJJMeetings") ? Category : more?.Invoke(url)));
        Assert.True(await jw.LoadAsync(["S"]));
        return jw;
    }

    [Fact]
    public void ReadsTheCatalogue()
    {
        var list = JwMedia.ReadCategory(Category, "S");
        Assert.Equal(3, list.Count);
        Assert.Equal(("La mañana", "7 · Cantos", true), (list[0].Name, list[0].By, list[0].Video));
        Assert.Equal("", list[1].Art);
        Assert.Equal("https://cfp2.jw-cdn.org/b.vtt", list[2].Subtitles);
    }

    [Fact]
    public async Task TheLengthIdentifiesWhatJwLibraryPlays()
    {
        var jw = await Ready();
        Assert.Equal("pub-aa_7_VIDEO", jw.Match(141.888, "", true, true)?.Key);
        Assert.Equal("pub-bb_2_AUDIO", jw.Match(141.888, "", false, true)?.Key);
        Assert.Equal("pub-aa_7_AUDIO", jw.Match(140.788, "", false, true)?.Key);
        Assert.Null(jw.Match(139.9, "", true, true));
    }

    [Fact]
    public async Task ABrowserAlsoNeedsTheTitleOrTheSite()
    {
        var jw = await Ready();
        Assert.Equal("pub-aa_7_AUDIO", jw.Match(140.784, "Canción 7: La mañana | Canción cristiana", false, false)?.Key);
        Assert.Equal("pub-aa_7_VIDEO", jw.Match(141.888, "Videoteca | Videos de jw.org en español", true, false)?.Key);
        Assert.Null(jw.Match(140.784, "Otra cosa | Un canal", false, false));
    }

    [Fact]
    public async Task JoinsParagraphsWithTheirTimes()
    {
        const string links = """
        {"files":{"S":{"MP3":[{"duration":140.788,"markers":{"documentId":99,"markers":[
          {"startTime":"00:00:10.500","duration":"00:00:04.000","mepsParagraphId":4},{"startTime":"00:00:14.500","duration":"00:00:03.000","mepsParagraphId":5},{"startTime":"00:00:30.000","duration":"00:00:05.000","mepsParagraphId":6}]}}]}}}
        """;
        const string page = """<p id="p4" data-pid="4"><sup>1. </sup>Sale el&nbsp;sol</p><p data-pid="5" class="x">y canta <em>el</em> mar</p><p data-pid="6">otra vez</p><p data-pid="9">Pie de página</p>""";
        var jw = await Ready(url => url.Contains("GETPUBMEDIALINKS") ? links : url.Contains("docid=99") ? page : null);
        var song = await jw.LyricsAsync(jw.Match(141.888, "", true, true)!);
        Assert.Equal(LyricsState.Synced, song.State);
        Assert.Equal(["Sale el sol", "y canta el mar", "", "otra vez"], song.Document!.Lines.Take(4).Select(l => l.Text));
        // The video runs a little behind the audio that carries the times.
        Assert.Equal(10.5 + JwMedia.VideoLead, song.Document.Lines[0].Time.TotalSeconds, 3);
        Assert.Null(song.WordTimings);
    }

    [Fact]
    public void ReadsSubtitles()
    {
        var d = JwMedia.ReadSubtitles("WEBVTT\r\n\r\n00:00:14.080 --> 00:00:18.920 line:90%\r\n♪♪ Sale el sol,\r\n\r\n00:01:00.000 --> 00:01:02.000\r\ny canta\r\nel mar\r\n")!;
        Assert.Equal(["Sale el sol,", "", "y canta el mar"], d.Lines.Take(3).Select(l => l.Text));
        Assert.Equal(14.08, d.Lines[0].Time.TotalSeconds, 2);
    }

    [Fact]
    public async Task WithoutTimesThereAreNoLyrics()
    {
        var jw = await Ready(url => url.Contains("GETPUBMEDIALINKS") ? """{"files":{"S":{"MP3":[{"duration":140.788}]}}}""" : null);
        Assert.Equal(LyricsState.NotFound, (await jw.LyricsAsync(jw.Match(141.888, "", true, true)!)).State);
    }
}
