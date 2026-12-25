using System.Text;

namespace LyricOverlay.Lyrics;

/// <summary>Reads .lrc files in the encodings found in the wild.</summary>
public static class LrcFile
{
    static LrcFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        // Old Windows editors saved Spanish text as ANSI.
        catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(bytes); }
    }

    public static LyricsResult? Read(byte[] bytes) =>
        LrcDocument.Parse(Decode(bytes)) is { } document
            ? new LyricsResult(LyricsState.Synced, document, "file") : null;
}
