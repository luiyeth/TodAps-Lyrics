using System.Text;
using System.Text.RegularExpressions;

namespace LyricOverlay.Lyrics;

/// <summary>
/// Decides whether a catalogue record is the playing track. LRCLIB's search is fuzzy, so its hits
/// have to be checked by title and artist, not only by duration.
/// </summary>
public static class TrackMatch
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex Featured = new(@"[\(\[]\s*(?:feat|ft|featuring|with|con)\b[^\)\]]*[\)\]]|\s+(?:feat|ft|featuring)\b\.?.*$", Options);
    private static readonly Regex Bracketed = new(@"\([^\)]*\)|\[[^\]]*\]", Options);
    private static readonly Regex DashSuffix = new(@"\s[-–—]\s.*$", Options);
    private static readonly Regex ArtistSplit = new(@"\s*(?:,|;|/|&|\+|\bfeat\b\.?|\bft\b\.?|\bfeaturing\b|\bx\b|\by\b|\band\b|\bcon\b|\bwith\b)\s*", Options);
    private static readonly Regex Remix = new(@"\b(?:remix|rmx|rework|mashup|club mix|extended mix)\b", Options);

    private static readonly (string Name, Regex Pattern)[] Versions =
    [
        ("live", new(@"\b(?:live|en vivo|en directo|ao vivo|unplugged)\b", Options)),
        ("acoustic", new(@"\b(?:acoustic|ac[uú]stic[ao]?)\b", Options)),
        ("karaoke", new(@"\b(?:karaoke|instrumental)\b", Options)),
        ("speed", new(@"\b(?:sped up|slowed|nightcore|speed up)\b", Options)),
        ("demo", new(@"\bdemo\b", Options)),
    ];

    /// <summary>Lower case, without accents, spaces or punctuation.</summary>
    public static string Key(string text) =>
        Regex.Replace(text.ToLowerInvariant().Normalize(NormalizationForm.FormD), @"[^\p{L}\p{N}]", "");

    public static bool IsRemix(string title) => Remix.IsMatch(title);

    public static string LeadArtist(string artist)
    {
        var lead = Regex.Split(artist, @", |; | & | feat\. ", RegexOptions.IgnoreCase)[0].Trim();
        return lead.Length > 0 ? lead : artist;
    }

    /// <summary>Title without credits, remaster notes or edition suffixes.</summary>
    public static string BaseTitle(string title)
    {
        var text = Featured.Replace(title, " ");
        var plain = DashSuffix.Replace(Bracketed.Replace(text, " "), "").Trim();
        // "(Intro)" or "- 1" would leave nothing: keep the original then.
        return Key(plain).Length > 0 ? plain : title;
    }

    public static bool SameTitle(string a, string b)
    {
        string x = Key(a), y = Key(b);
        if (x.Length > 0 && x == y) return true;
        string p = Key(BaseTitle(a)), q = Key(BaseTitle(b));
        return p.Length > 0 && p == q;
    }

    public static bool SameArtist(string a, string b)
    {
        string x = Key(a), y = Key(b);
        if (x.Length == 0 || y.Length == 0) return false;
        if (x == y || Contains(x, y) || Contains(y, x)) return true;
        var left = Names(a);
        var right = Names(b);
        return left.Any(l => right.Any(r => l == r || Contains(l, r) || Contains(r, l)));
    }

    /// <summary>Extra cost, in seconds of mismatch, for records that look like another version.</summary>
    public static double Penalty(string playing, string candidate)
    {
        double cost = 0;
        foreach (var (_, pattern) in Versions)
            if (pattern.IsMatch(playing) != pattern.IsMatch(candidate)) cost += 3;
        if (Key(playing) != Key(candidate)) cost += .4;
        return cost;
    }

    private static bool Contains(string text, string part) => part.Length >= 4 && text.Contains(part, StringComparison.Ordinal);

    private static List<string> Names(string artist) =>
        ArtistSplit.Split(artist).Select(Key).Where(n => n.Length > 1).ToList();
}
