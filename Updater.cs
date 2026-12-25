using System.Net.Http;
using System.Text.Json;
using LyricOverlay.Diagnostics;

/// <summary>Asks GitHub for the latest release. It never downloads or runs anything by itself.</summary>
sealed class Updater(HttpMessageHandler? handler = null)
{
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(12) };

    /// <summary>The newer version, or null when this one is up to date. Throws when offline.</summary>
    public async Task<Version?> CheckAsync(Version current)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/luiyeth/TodAps-Lyrics/releases/latest");
        request.Headers.UserAgent.ParseAdd("TodapsLyrics/" + AppInfo.Version);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await _http.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var latest = Parse(json.RootElement.GetProperty("tag_name").GetString());
        Log.Info("latest release: " + latest);
        return latest is not null && latest > current ? latest : null;
    }

    internal static Version? Parse(string? tag) =>
        Version.TryParse(tag?.TrimStart('v', 'V').Split('-')[0], out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
}
