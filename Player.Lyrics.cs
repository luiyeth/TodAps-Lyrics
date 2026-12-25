using LyricOverlay.Diagnostics;
using LyricOverlay.Lyrics;
using LyricOverlay.Services;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>Finds, saves, translates and lets the user replace the lyrics of the current song.</summary>
sealed partial class Player {
    static readonly int[] RetrySeconds = [15, 45, 120];
    readonly LrclibProvider provider = new();
    readonly Translator translator = new();
    readonly SongStore store;
    readonly Dictionary<long, LyricsOption> options = [];
    CancellationTokenSource translating = new();
    PlaybackSnapshot? song;
    string? songKey;
    SongEntry entry = new();
    LyricsResult? shown;
    TimeSpan shownLength;
    bool extra;

    async Task Lookup(PlaybackSnapshot snap, int v, int attempt = 0, bool refresh = false) {
        try {
            if (attempt == 0 && !refresh) {
                song = snap; songKey = SongStore.KeyFor(snap); entry = store.Load(songKey) ?? new(); shown = null;
                Send(new { songDelay = entry.DelayTicks });
            }
            if (entry.Choice == LyricsChoice.None) { Send(new { status = "hidden" }); return; }
            var saved = entry.GetLyrics();
            if (saved != null && entry.IsFresh(DateTime.UtcNow) && (!refresh || entry.Choice != LyricsChoice.Auto)) { Publish(saved, snap.Duration); return; }
            if (snap.Artist.Length == 0) { Send(new { status = "noArtist" }); return; }

            var (found, source) = await Find(snap, v);
            if (v != generation || entry.Choice != LyricsChoice.Auto) return;
            if (found.State == LyricsState.Error) {
                if (saved?.State == LyricsState.Synced) { Publish(saved, snap.Duration); return; }
                Send(new { status = "offline" });
                // The connection may take a while to come back: keep asking while this song plays.
                await Task.Delay(RetrySeconds[Math.Min(attempt, RetrySeconds.Length - 1)] * 1000);
                if (v == generation && !IsDisposed) await Lookup(snap, v, attempt + 1, refresh);
                return;
            }
            entry.SetLyrics(found, source, DateTime.UtcNow);
            store.Save(songKey, entry);
            Publish(found, snap.Duration);
        } catch (Exception e) {
            Log.Error("lyrics lookup", e);
            if (v == generation) Send(new { status = "missing" });
        }
    }

    async Task<(LyricsResult Result, string Source)> Find(PlaybackSnapshot snap, int v) {
        if (snap.Jw is { } item) return (await jw.LyricsAsync(item), "jw");
        var r = await provider.GetAsync(snap);
        if (v == generation && r.State == LyricsState.NotFound && !TrackMatch.IsRemix(snap.Title)) {
            var artist = TrackMatch.LeadArtist(snap.Artist);
            var title = TrackMatch.BaseTitle(snap.Title);
            if (artist != snap.Artist || title != snap.Title) r = await provider.GetAsync(snap with { Artist = artist, Title = title, Album = "" });
        }
        if (v == generation && extra && r.State is LyricsState.Error or LyricsState.NotFound && await Fallback.Find(snap) is { } other) return (other, "kugou");
        if (v == generation && r.State == LyricsState.NotFound) return await provider.NearestAsync(snap);
        return (r, "lrclib");
    }

    void Publish(LyricsResult r, TimeSpan length) {
        shown = r.Document != null ? r : null; shownLength = length;
        if (r.Document == null) { Send(new { status = r.State == LyricsState.Instrumental ? "instrumental" : "missing" }); return; }
        Send(new { rows = Rows(r, length), status = entry.Source, words = r.WordTimings != null, picked = entry.Choice == LyricsChoice.Manual });
        _ = Translate(generation);
    }

    static object[] Rows(LyricsResult r, TimeSpan duration) {
        var l = r.Document!.Lines;
        return l.Select((line, i) => {
            // Lines without real word timings get an estimate that stops where the voice does.
            var words = r.WordTimings is { } all && i < all.Count && all[i].Count > 0
                ? all[i] : WordTiming.Build(line, i + 1 < l.Count ? l[i + 1].Time : duration);
            return (object)new object[] {
                line.Time.TotalSeconds, Regex.Replace(line.Text, @"<\d+:[\d.:]+>", ""),
                words.Select(w => new object[] { w.Text, w.StartMs / 1000, w.EndMs / 1000, w.Glued })
            };
        }).ToArray();
    }

    async Task SearchAgain() {
        if (song == null) { key = ""; await Poll(); return; }
        if (entry.Choice == LyricsChoice.None) { entry.Choice = LyricsChoice.Auto; store.Save(songKey, entry); }
        Send(new { status = "searching" });
        await Lookup(song, generation, 0, true);
    }

    async Task ListVersions(string query) {
        if (song == null) { Send(new { versions = Array.Empty<object>() }); return; }
        int v = generation;
        try {
            var list = await provider.ListAsync(song, query);
            if (v != generation) return;
            options.Clear();
            foreach (var o in list) options[o.Id] = o;
            Send(new {
                versions = list.Select(o => new { id = o.Id, title = o.Title, artist = o.Artist, album = o.Album, duration = o.Duration, words = o.WordSync,
                    preview = o.Result.Document!.Lines.FirstOrDefault(l => l.Text.Length > 0)?.Text }),
                chosen = shown?.Id ?? 0, hidden = entry.Choice == LyricsChoice.None, length = song.Duration.TotalSeconds
            });
        } catch (Exception e) { Log.Error("versions", e); if (v == generation) Send(new { versionsError = true }); }
    }

    async Task Pick(string value) {
        if (song == null) return;
        if (value == "auto") {
            entry.Choice = LyricsChoice.Auto; entry.State = null; entry.Lines = null; entry.Translations = null;
            store.Save(songKey, entry);
            await SearchAgain();
        } else if (value == "none") {
            entry.Choice = LyricsChoice.None; shown = null;
            store.Save(songKey, entry);
            Send(new { status = "hidden", rows = Array.Empty<object>() });
        } else if (long.TryParse(value, out var id) && options.TryGetValue(id, out var option)) {
            entry.SetLyrics(option.Result, "lrclib", DateTime.UtcNow);
            entry.Choice = LyricsChoice.Manual;
            store.Save(songKey, entry);
            Publish(option.Result, song.Duration);
        }
    }

    void SetSongDelay(int ticks) {
        entry.DelayTicks = Math.Clamp(ticks, -100, 100);
        if (song != null) store.Save(songKey, entry);
    }

    sealed record LrcMessage(string Data, double Duration);

    /// <summary>A file opened by the user: it replaces the lyrics of the current song and is remembered.</summary>
    void OpenLrc(string value) {
        var message = JsonSerializer.Deserialize<LrcMessage>(value, JsonSerializerOptions.Web)!;
        var result = message.Data.Length < 3_000_000 ? LrcFile.Read(Convert.FromBase64String(message.Data)) : null;
        if (result == null) { Send(new { error = "lrc" }); return; }
        if (song == null) {
            entry = new(); songKey = null;
            shown = result; shownLength = TimeSpan.FromSeconds(message.Duration);
            Send(new { local = Rows(result, shownLength) });
            _ = Translate(generation);
            return;
        }
        entry.SetLyrics(result, "file", DateTime.UtcNow);
        entry.Choice = LyricsChoice.File;
        store.Save(songKey, entry);
        Publish(result, song.Duration);
    }

    async Task Translate(int v) {
        var target = English ? "en" : "es";
        if (Pref(P.Translate) != 1 || shown is not { Document: { } document } current) { Send(new { translation = Array.Empty<string>() }); return; }
        try {
            if (entry.Translations?.GetValueOrDefault(target) is not { } lines || lines.Count != document.Lines.Count) {
                var (owner, ownerKey, token) = (entry, songKey, translating.Token);
                // Skipping through songs must not spend the daily allowance.
                await Task.Delay(1500, token);
                lines = await translator.TranslateAsync(document.Lines.Select(l => Regex.Replace(l.Text, @"<\d+:[\d.:]+>", "")).ToList(), target, token);
                if (v != generation || shown != current) return;
                (owner.Translations ??= [])[target] = lines;
                store.Save(ownerKey, owner);
            }
            Send(new { translation = lines });
        } catch (OperationCanceledException) when (v != generation) {
        } catch (TranslationLimitException) { Send(new { error = "translationLimit" });
        } catch (Exception e) { Log.Error("translation", e); if (v == generation) Send(new { error = "translation" }); }
    }
}
