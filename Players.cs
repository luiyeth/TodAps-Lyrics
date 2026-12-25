using System.Text.RegularExpressions;

namespace LyricOverlay.Lyrics;

/// <summary>What each player calls itself, how it writes its titles and which one the listener is hearing.</summary>
public static class Players
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;
    private static readonly (string Part, string Name)[] Names =
    [
        ("spotify", "Spotify"), ("applemusic", "Apple Music"), ("itunes", "iTunes"), ("tidal", "TIDAL"), ("deezer", "Deezer"), ("amazonmusic", "Amazon Music"), ("amazon music", "Amazon Music"),
        ("qobuz", "Qobuz"), ("youtubemusic", "YouTube Music"), ("youtube-music", "YouTube Music"), ("youtube music", "YouTube Music"), ("ytmdesktop", "YouTube Music"), ("zunemusic", "Media Player"), ("zunevideo", "Movies & TV"),
        ("wmplayer", "Windows Media Player"), ("vlc", "VLC"), ("foobar2000", "foobar2000"), ("musicbee", "MusicBee"), ("aimp", "AIMP"), ("winamp", "Winamp"), ("plexamp", "Plexamp"), ("plex", "Plex"), ("soundcloud", "SoundCloud"),
        ("watchtowerbible", "JW Library"), ("msedge", "Edge"), ("microsoftedge", "Edge"), ("chrome", "Chrome"), ("brave", "Brave"), ("firefox", "Firefox"), ("308046b0af4a39cb", "Firefox"), ("opera", "Opera"), ("vivaldi", "Vivaldi"), ("arc.exe", "Arc"), ("thebrowsercompany", "Arc"),
    ];
    private static readonly string[] Browsers = ["Edge", "Chrome", "Brave", "Firefox", "Opera", "Vivaldi", "Arc"];
    private static readonly Regex Site = new(@"\s+[-–|·•]\s+(?:YouTube(?: Music)?|SoundCloud|Spotify|Deezer|TIDAL|Apple Music|Vimeo|Dailymotion|Bandcamp)\s*$", Options);
    private static readonly Regex Counter = new(@"^\(\d+\+?\)\s+", Options);
    private static readonly Regex Extension = new(@"\.(?:mp3|flac|m4a|aac|ogg|opus|wav|wma|mp4|mkv|webm|avi)$", Options);
    private static readonly Regex Label = new(@"\s*[\(\[【][^\)\]】]*\b(?:official|oficial|video\s?clip|videoclip|video|audio|lyrics?|letra|visuali[sz]er|visualizador|hd|hq|4k|mv|m/v|explicit)\b[^\)\]】]*[\)\]】]", Options);
    private static readonly Regex BareLabel = new(@"\s+[-–|]?\s*(?:official (?:music )?video|video oficial|official audio|audio oficial|official lyric video|lyric video)\s*$", Options);
    private static readonly Regex Channel = new(@"(?:\s+-\s+(?:topic|tema)|\s*vevo|\s+official|\s+oficial)$", Options);

    private static readonly Regex Version = new(@"^(?:live|en vivo|en directo|ao vivo|acoustic|acústic[ao]|remaster|\d{4} remaster|remix|unplugged|demo|karaoke|instrumental|single version|radio edit)\b|\b(?:remaster(?:ed|izado)?|remix|version|versión|edit)\b", Options);

    public static string Name(string source)
    {
        foreach (var (part, name) in Names) if (source.Contains(part, StringComparison.OrdinalIgnoreCase)) return name;
        // "Company.App_hash!App" and "player.exe" leave their readable part.
        var plain = source.Split('!')[0].Split('_')[0].Split('\\', '/')[^1];
        plain = plain.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? plain[..^4] : plain.Split('.')[^1];
        return plain.Length > 0 ? plain : "Windows";
    }

    public static bool Browser(string source) => Browsers.Contains(Name(source));

    /// <summary>Title and artist as a catalogue would write them.</summary>
    public static (string Title, string Artist, string Album) Tidy(string source, string title, string artist, string album)
    {
        (title, artist, album) = (title.Trim(), artist.Trim(), album.Trim());
        var player = Name(source);
        if (player == "Spotify") return (title, artist, album);
        // Apple Music for Windows writes "Artist — Album" in one field.
        if (player == "Apple Music" && artist.IndexOf(" — ", StringComparison.Ordinal) is > 0 and var cut)
        {
            if (album.Length == 0) album = artist[(cut + 3)..].Trim();
            artist = artist[..cut].Trim();
        }
        title = Site.Replace(Counter.Replace(Extension.Replace(title, ""), ""), "");
        if (!Browser(source) && artist.Length > 0) return (title, artist, album);
        var clean = BareLabel.Replace(Label.Replace(title, ""), "").Trim();
        if (clean.Length > 0) title = clean;
        var channel = Channel.Replace(artist, "").Trim();
        // Videos are called "Artist - Title". The channel is not always the artist.
        var parts = Regex.Split(title, @"\s+[-–—]\s+", RegexOptions.None);
        // A tab that names an album already writes its fields properly, and "- Live" is not a title.
        if (parts.Length >= 2 && album.Length == 0 && !Version.IsMatch(parts[^1]) && !artist.EndsWith("- Topic", StringComparison.OrdinalIgnoreCase))
        {
            var (first, rest) = (parts[0].Trim(), string.Join(" - ", parts[1..]).Trim());
            if (channel.Length > 0 && !TrackMatch.SameArtist(first, channel) && TrackMatch.SameArtist(rest, channel)) (title, channel) = (first, rest);
            else if (first.Length > 0 && rest.Length > 0 && !title.Contains(" | ")) (title, channel) = (rest, first);
        }
        return (title.Trim('"', '“', '”', ' '), channel, album);
    }

    /// <summary>A player that Windows reports, with the moment it last began to sound.</summary>
    public sealed record Heard(string Source, bool Playing, bool Music, long Since, bool Current);

    /// <summary>Which player to follow: the music that began last. A clip in a browser does not take over from a song.</summary>
    public static int Choose(IReadOnlyList<Heard> list)
    {
        int best = -1;
        for (int i = 0; i < list.Count; i++) if (best < 0 || Compare(list[i], list[best]) > 0) best = i;
        return best;
        static int Compare(Heard a, Heard b) =>
            a.Playing != b.Playing ? a.Playing.CompareTo(b.Playing)
            : a.Playing && a.Music != b.Music ? a.Music.CompareTo(b.Music)
            : !a.Playing && a.Current != b.Current ? a.Current.CompareTo(b.Current)
            : a.Since != b.Since ? a.Since.CompareTo(b.Since)
            : (Name(a.Source) == "Spotify").CompareTo(Name(b.Source) == "Spotify");
    }

    /// <summary>Whether this looks like a song rather than a clip, a film or a notification.</summary>
    public static bool Musical(string source, string title, string artist, double seconds) =>
        JwMedia.Library(source) || JwMedia.Page(source, title, artist) && title.Contains("jw.org", StringComparison.OrdinalIgnoreCase)
        || title.Trim().Length > 0 && (!Browser(source) || artist.Trim().Length > 0 && (seconds <= 1 || seconds >= 60));
}
