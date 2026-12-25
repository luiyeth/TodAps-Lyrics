namespace LyricOverlay.Lyrics {
    public enum LyricsState { Synced, Instrumental, NotFound, Error }

    public sealed record LyricsResult(
        LyricsState State,
        LrcDocument? Document,
        string? Message,
        IReadOnlyList<IReadOnlyList<TimedWord>>? WordTimings = null,
        long Id = 0);

    /// <summary>One synced transcription the user can pick by hand.</summary>
    public sealed record LyricsOption(
        long Id, string Title, string Artist, string Album, double Duration, bool WordSync, LyricsResult Result);
}

namespace LyricOverlay.Services {
    public sealed record PlaybackSnapshot(
        string Title, string Artist, string Album, TimeSpan Position, TimeSpan Duration, bool IsPlaying, string SourceApp) {
        /// <summary>Set when the song belongs to jw.org's catalogue.</summary>
        public LyricOverlay.Lyrics.JwItem? Jw { get; init; }
    }
}
