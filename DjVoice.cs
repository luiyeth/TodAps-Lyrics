using System.Globalization;
using System.Text;

/// <summary>Recognises the spoken segments of Spotify's DJ, which Windows reports as tracks.</summary>
static class DjVoice {
    static readonly HashSet<string> Personas = ["dj", "dj x", "dj livi", "livi", "spotify dj", "ai dj", "tu dj", "your dj"];

    public static bool Is(string source, string title, string artist, double seconds) {
        // Spoken segments are short; a longer track is music whatever its name.
        if (!source.Contains("spotify", StringComparison.OrdinalIgnoreCase) || seconds > 150) return false;
        string by = Fold(artist), name = Fold(title);
        if (Personas.Contains(by)) return true;
        if (by == "spotify") return Personas.Contains(name) || name.StartsWith("dj ");
        // A title alone is not enough: real artists have songs called "DJ".
        return by.Length == 0 && Personas.Contains(name);
    }

    /// <summary>Lower case, without accents or repeated spaces.</summary>
    static string Fold(string text) {
        var plain = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) plain.Append(char.ToLowerInvariant(c));
        return string.Join(' ', plain.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
