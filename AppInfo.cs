using System.Reflection;

/// <summary>Single source for the version shown, sent to services and compared with releases.</summary>
static class AppInfo
{
    public const string Releases = "https://github.com/luiyeth/TodAps-Lyrics/releases";

    public static Version Number { get; } =
        typeof(AppInfo).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    public static string Version => Number.ToString(3);
}
