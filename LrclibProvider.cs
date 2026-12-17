using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Text;
using System.Text.RegularExpressions;
using LyricOverlay.Diagnostics;
using LyricOverlay.Services;

namespace LyricOverlay.Lyrics;

/// <summary>
/// LRCLIB (lrclib.net): free, keyless, community lyrics. The exact endpoint is tried first;
/// the search fallback must filter by duration, because the same title and artist are
/// published as radio edits, live versions and 30-second snippets alike.
/// </summary>
public sealed class LrclibProvider
{
    /// <summary>
    /// How far a search hit's duration may differ from the playing track. Anything looser
    /// starts matching other edits, which is the classic cause of drifting lyrics.
    /// </summary>
    private static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(2.5);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };

    public LrclibProvider()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("TodapsLyrics/3.0 (Windows desktop lyrics)");
    }

    private static string Key(string text) =>
        Regex.Replace(text.ToLowerInvariant().Normalize(NormalizationForm.FormD), @"[^\p{L}\p{N}]", "");

    private static string Credit(string text) =>
        Key(Regex.Replace(text, @"(?i)\b(?:feat(?:uring)?|ft)\b\.?", " "));

    private static string Field(JsonElement item, string key) =>
        item.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() ?? "" : "";

    internal static bool IsRemix(string title) =>
        Regex.IsMatch(title, @"(?i)\b(?:remix|rmx|rework|mashup|club mix|extended mix)\b");

    // Some Windows sessions only expose the lead artist. LRCLIB also has a
    // solo-English transcription filed under this exact bilingual remix title.
    private static bool IsLeidenVersion(PlaybackSnapshot song) =>
        Key(song.Title) == "thisiswhatfallinginlovefeelslikeleonleidenremix" &&
        Credit(song.Artist) is "jvke" or "jvkeleonleiden" or "leonleidenjvke";

    private static bool MatchesVersion(JsonElement record, PlaybackSnapshot song)
    {
        string title = Field(record, "trackName");
        if (!IsRemix(song.Title) && !IsRemix(title)) return true;
        if (Key(title) != Key(song.Title)) return false;

        string artist = Credit(Field(record, "artistName"));
        if (IsLeidenVersion(song))
        {
            if (artist is not ("jvkeleonleiden" or "leonleidenjvke")) return false;
        }
        else if (artist != Credit(song.Artist)) return false;

        return song.Duration.TotalSeconds <= 1 ||
            (record.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number &&
             Math.Abs(d.GetDouble() - song.Duration.TotalSeconds) <= DurationTolerance.TotalSeconds);
    }

    public async Task<LyricsResult> GetAsync(PlaybackSnapshot snapshot)
    {
        try
        {
            if (IsLeidenVersion(snapshot))
            {
                snapshot = snapshot with {
                    Artist = "JVKE, Leon Leiden",
                    Title = "this is what falling in love feels like - Leon Leiden Remix"
                };
                return await SearchAsync(snapshot);
            }
            if (string.IsNullOrWhiteSpace(snapshot.Album)) return await SearchAsync(snapshot);
            var seconds = snapshot.Duration.TotalSeconds;
            var duration = seconds is > 1 and < 3600 ? $"&duration={(int)Math.Round(seconds)}" : string.Empty;

            var url = "https://lrclib.net/api/get" +
                      $"?artist_name={Uri.EscapeDataString(snapshot.Artist)}" +
                      $"&track_name={Uri.EscapeDataString(snapshot.Title)}" +
                      $"&album_name={Uri.EscapeDataString(snapshot.Album)}" +
                      duration;

            using var response = await _http.GetAsync(url);

            if (response.IsSuccessStatusCode)
            {
                var raw = await response.Content.ReadAsStringAsync();
                using var record = JsonDocument.Parse(raw);
                if (MatchesVersion(record.RootElement, snapshot))
                {
                    var result = ReadRecord(raw);
                    if (result.State != LyricsState.NotFound) return result;
                }
                return await SearchAsync(snapshot);
            }

            if (response.StatusCode == HttpStatusCode.NotFound || response.StatusCode == HttpStatusCode.BadRequest)
            {
                return await SearchAsync(snapshot);
            }

            return new LyricsResult(LyricsState.Error, null, $"lrclib HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex)
        {
            Log.Error("lrclib lookup failed", ex);
            return new LyricsResult(LyricsState.Error, null, ex.Message);
        }
    }

    /// <summary>
    /// Filters search hits by duration and prefers word-level timings, instead of taking
    /// whichever synced record happens to come back first.
    /// </summary>
    private async Task<LyricsResult> SearchAsync(PlaybackSnapshot snapshot)
    {
        var url = "https://lrclib.net/api/search" +
                  $"?track_name={Uri.EscapeDataString(snapshot.Title)}" +
                  $"&artist_name={Uri.EscapeDataString(snapshot.Artist)}";

        using var response = await _http.GetAsync(url);
        if (!response.IsSuccessStatusCode)
        {
            return new LyricsResult(LyricsState.NotFound, null, "not on lrclib");
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (json.RootElement.ValueKind != JsonValueKind.Array)
        {
            return new LyricsResult(LyricsState.NotFound, null, "not on lrclib");
        }

        var playerSeconds = snapshot.Duration.TotalSeconds;
        var candidates = new List<(double Delta, bool WordSync, LyricsResult Result)>();

        foreach (var record in json.RootElement.EnumerateArray())
        {
            if (!MatchesVersion(record, snapshot)) continue;
            var recordSeconds = record.TryGetProperty("duration", out var duration) && duration.ValueKind == JsonValueKind.Number
                ? duration.GetDouble()
                : 0;

            if (playerSeconds > 1 && recordSeconds > 1 &&
                Math.Abs(recordSeconds - playerSeconds) > DurationTolerance.TotalSeconds)
            {
                continue; // a different edit, live take or snippet
            }

            var result = ReadRecord(record.GetRawText());
            if (result.State != LyricsState.Synced)
            {
                continue;
            }

            var wordSync = record.TryGetProperty("lyricsfile", out var file) && file.ValueKind == JsonValueKind.String;
            var delta = recordSeconds > 1 ? Math.Abs(recordSeconds - playerSeconds) : double.MaxValue;
            candidates.Add((delta, wordSync, result));
        }

        if (candidates.Count == 0)
        {
            return new LyricsResult(LyricsState.NotFound, null, "no lrclib match at this duration");
        }

        var best = candidates
            .OrderBy(c => c.Delta)
            .ThenByDescending(c => c.WordSync)
            .First();

        Log.Info($"lrclib search match: {best.Result.Message} (delta {best.Delta:0.0}s of {candidates.Count} candidates)");
        return best.Result;
    }

    private static LyricsResult ReadRecord(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("instrumental", out var instrumental) &&
            instrumental.ValueKind == JsonValueKind.True)
        {
            return new LyricsResult(LyricsState.Instrumental, null, "instrumental");
        }

        // Word-level timings, when the record ships them, beat interpolated line-level ones.
        if (root.TryGetProperty("lyricsfile", out var lyricsFile) &&
            lyricsFile.ValueKind == JsonValueKind.String)
        {
            var wordTimed = LyricsFileParser.Parse(lyricsFile.GetString());
            if (wordTimed is not null)
            {
                return new LyricsResult(LyricsState.Synced, wordTimed.Value.Document, "lrclib word sync", wordTimed.Value.Words);
            }
        }

        if (root.TryGetProperty("syncedLyrics", out var synced) &&
            synced.ValueKind == JsonValueKind.String)
        {
            var parsed = LrcDocument.Parse(synced.GetString());
            if (parsed is not null)
            {
                return new LyricsResult(LyricsState.Synced, parsed, "lrclib.net");
            }
        }

        return new LyricsResult(LyricsState.NotFound, null, "no synced lyrics");
    }
}


