using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LyricOverlay.Diagnostics;
using LyricOverlay.Services;

namespace LyricOverlay.Lyrics;

public enum LyricsChoice { Auto, Manual, File, None }

public sealed record SavedWord(string Text, double From, double To, bool Glued);
public sealed record SavedLine(double Time, string Text, List<SavedWord>? Words);

/// <summary>What the app remembers about one recording.</summary>
public sealed class SongEntry
{
    public LyricsChoice Choice { get; set; }
    /// <summary>Sync adjustment for this recording, in tenths of a second.</summary>
    public int DelayTicks { get; set; }
    /// <summary>Which version of the search found (or missed) these lyrics.</summary>
    public int Rules { get; set; }
    public LyricsState? State { get; set; }
    public string Source { get; set; } = "";
    public long Id { get; set; }
    public DateTime Saved { get; set; }
    public List<SavedLine>? Lines { get; set; }
    public Dictionary<string, List<string?>>? Translations { get; set; }

    /// <summary>User decisions survive the automatic clean-up of old lyrics.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Personal => Choice != LyricsChoice.Auto || DelayTicks != 0;

    /// <summary>Goes up when the search improves, so that songs it used to miss are asked for again.</summary>
    public const int CurrentRules = 1;

    /// <summary>Lyrics whose times come from another edition, or from no edition at all.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Approximate => Source is "approx" or "plain";

    public bool IsFresh(DateTime now) => State switch
    {
        LyricsState.Synced when Approximate && Choice == LyricsChoice.Auto => Lines is { Count: > 0 } && now - Saved < TimeSpan.FromDays(2),
        LyricsState.Synced => Lines is { Count: > 0 } && (Choice != LyricsChoice.Auto || now - Saved < TimeSpan.FromDays(60)),
        LyricsState.Instrumental => now - Saved < TimeSpan.FromDays(60),
        // New transcriptions appear every day: ask again soon.
        LyricsState.NotFound => Rules == CurrentRules && now - Saved < TimeSpan.FromHours(12),
        _ => false
    };

    public void SetLyrics(LyricsResult result, string source, DateTime now)
    {
        State = result.State;
        Rules = CurrentRules;
        Source = source;
        Id = result.Id;
        Saved = now;
        Translations = null;
        Lines = result.Document?.Lines.Select((line, i) => new SavedLine(line.Time.TotalMilliseconds, line.Text,
            result.WordTimings is { } all && i < all.Count && all[i].Count > 0
                ? all[i].Select(w => new SavedWord(w.Text, w.StartMs, w.EndMs, w.Glued)).ToList() : null)).ToList();
    }

    public LyricsResult? GetLyrics()
    {
        if (State is not { } state) return null;
        if (state != LyricsState.Synced) return new LyricsResult(state, null, Source, null, Id);
        var document = LrcDocument.FromTimed((Lines ?? []).Select(l => new LyricLine(TimeSpan.FromMilliseconds(l.Time), l.Text)));
        if (document is null) return null;
        var words = Lines!.Any(l => l.Words is not null)
            ? Lines!.Select(l => (IReadOnlyList<TimedWord>)(l.Words ?? []).Select(w => new TimedWord(w.Text, w.From, w.To, w.Glued)).ToList()).ToList()
            : null;
        return new LyricsResult(state, document, Source, words, Id);
    }
}

/// <summary>Lyrics and per-song settings kept in the user's profile, one small file per recording.</summary>
public sealed class SongStore(string folder, int limit = 800)
{
    private readonly object _gate = new();

    /// <summary>Null while the player does not report the length: that would mix up different edits.</summary>
    public static string? KeyFor(PlaybackSnapshot song)
    {
        if (song.Duration.TotalSeconds <= 1 || song.Title.Length == 0) return null;
        var id = $"{TrackMatch.Key(song.Artist)}|{TrackMatch.Key(song.Title)}|{Math.Round(song.Duration.TotalSeconds)}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..32];
    }

    private string PathFor(string key) => Path.Combine(folder, key + ".json");

    public SongEntry? Load(string? key)
    {
        if (key is null) return null;
        lock (_gate)
        {
            try
            {
                var path = PathFor(key);
                return File.Exists(path) ? JsonSerializer.Deserialize<SongEntry>(File.ReadAllText(path)) : null;
            }
            catch (Exception e) { Log.Error("saved song unreadable", e); return null; }
        }
    }

    public void Save(string? key, SongEntry entry)
    {
        if (key is null) return;
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var path = PathFor(key);
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(entry));
                File.Move(path + ".tmp", path, true);
            }
            catch (Exception e) { Log.Error("song not saved", e); }
        }
    }

    /// <summary>Removes the oldest downloads above the limit, keeping what the user adjusted.</summary>
    public void Trim()
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            var files = new DirectoryInfo(folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            foreach (var file in files.Skip(limit)) Forget(file, false);
        }
        catch (Exception e) { Log.Error("clean-up failed", e); }
    }

    /// <summary>Deletes downloaded lyrics. Chosen versions and sync adjustments stay.</summary>
    public int ClearDownloads()
    {
        if (!Directory.Exists(folder)) return 0;
        return new DirectoryInfo(folder).GetFiles("*.json").Count(file => Forget(file, true));
    }

    private bool Forget(FileInfo file, bool keepDelay)
    {
        lock (_gate)
        {
            try
            {
                var key = Path.GetFileNameWithoutExtension(file.Name);
                if (Load(key) is { Personal: true } entry)
                {
                    if (!keepDelay || entry.Choice != LyricsChoice.Auto || entry.State is null) return false;
                    Save(key, new SongEntry { DelayTicks = entry.DelayTicks });
                    return true;
                }
                file.Delete();
                return true;
            }
            catch (IOException e) { Log.Error("clean-up failed", e); return false; }
        }
    }
}
