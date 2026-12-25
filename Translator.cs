using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace LyricOverlay.Lyrics;

public sealed class TranslationLimitException : Exception;

/// <summary>
/// Optional line-by-line translation through MyMemory (mymemory.translated.net), which needs no
/// account and allows about 5000 characters per day. Results are saved with the song.
/// </summary>
public sealed class Translator(HttpMessageHandler? handler = null)
{
    /// <summary>The service accepts up to 500 bytes per request.</summary>
    private const int MaxBytes = 480;

    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>One entry per line; null where the line needs no translation.</summary>
    public async Task<List<string?>> TranslateAsync(IReadOnlyList<string> lines, string target, CancellationToken cancel = default)
    {
        var found = new Dictionary<string, string?>();
        foreach (var chunk in Split(lines))
        {
            cancel.ThrowIfCancellationRequested();
            await Resolve(chunk, target, found, cancel);
        }
        return lines.Select(l => found.GetValueOrDefault(l.Trim())).ToList();
    }

    /// <summary>Repeated choruses are sent once.</summary>
    internal static List<List<string>> Split(IReadOnlyList<string> lines)
    {
        var chunks = new List<List<string>>();
        var size = MaxBytes;
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.Any(char.IsLetter)).Distinct())
        {
            var bytes = Encoding.UTF8.GetByteCount(line) + 1;
            if (bytes > MaxBytes) continue;
            if (size + bytes > MaxBytes) { chunks.Add([]); size = 0; }
            chunks[^1].Add(line);
            size += bytes;
        }
        return chunks;
    }

    private async Task Resolve(List<string> chunk, string target, Dictionary<string, string?> found, CancellationToken cancel)
    {
        var text = await Request(string.Join('\n', chunk), target, cancel);
        if (text is null) return; // already in the target language
        var parts = text.Split('\n').Select(p => p.Trim()).ToList();
        if (parts.Count == chunk.Count)
        {
            for (var i = 0; i < chunk.Count; i++)
                found[chunk[i]] = TrackMatch.Key(parts[i]) == TrackMatch.Key(chunk[i]) ? null : parts[i];
        }
        else if (chunk.Count > 1)
        {
            // The service merged lines: halve the block until every line finds its pair.
            await Resolve(chunk[..(chunk.Count / 2)], target, found, cancel);
            await Resolve(chunk[(chunk.Count / 2)..], target, found, cancel);
        }
    }

    private async Task<string?> Request(string text, string target, CancellationToken cancel)
    {
        using var response = await _http.GetAsync(
            $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair=Autodetect|{target}", cancel);
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new TranslationLimitException();
        var body = await response.Content.ReadAsStringAsync(cancel);
        if (!body.StartsWith('{')) throw new HttpRequestException($"translation HTTP {(int)response.StatusCode}");
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        // The status arrives as a number or as text.
        var status = root.TryGetProperty("responseStatus", out var s) ? s.ToString() : "";
        var result = root.TryGetProperty("responseData", out var data) && data.TryGetProperty("translatedText", out var t) ? t.ToString() : "";
        if (status == "429" || result.Contains("USED ALL AVAILABLE FREE TRANSLATIONS", StringComparison.OrdinalIgnoreCase) ||
            root.TryGetProperty("quotaFinished", out var quota) && quota.ValueKind == JsonValueKind.True)
            throw new TranslationLimitException();
        if (result.Contains("DISTINCT LANGUAGES", StringComparison.OrdinalIgnoreCase)) return null;
        if (status != "200") throw new HttpRequestException("translation status " + status);
        return WebUtility.HtmlDecode(result);
    }
}
