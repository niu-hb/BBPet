using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;

namespace BBPet;

// Only reads the version number of the latest release. Nothing is downloaded or installed.
internal static class UpdateChecker
{
    private const string LatestReleaseUrl = "https://github.com/niu-hb/BBPet/releases/latest";
    private const string TagPath = "/releases/tag/v";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    public static string CurrentLabel { get; } = typeof(App).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "未知";

    public static async Task<Version> ReadLatestAsync()
    {
        // GitHub redirects this address to the latest stable release. The target holds the version, so no page is loaded.
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = RequestTimeout };
        using var request = new HttpRequestMessage(HttpMethod.Head, LatestReleaseUrl);
        using var response = await client.SendAsync(request);
        string target = response.Headers.Location?.ToString() ?? "";
        int tag = target.IndexOf(TagPath, StringComparison.Ordinal);
        return tag >= 0 && Version.TryParse(target[(tag + TagPath.Length)..], out var latest) ? latest
            : throw new HttpRequestException($"无法识别最新版本（HTTP {(int)response.StatusCode}）。");
    }

    public static bool IsNewer(Version latest)
    {
        string[] parts = CurrentLabel.Split('-', 2);
        if (!Version.TryParse(parts[0], out var current))
            return false;
        // A stable release replaces its own previews.
        return latest > current || (latest == current && parts.Length > 1);
    }

    public static bool IsNetworkError(Exception error) =>
        error is HttpRequestException or TaskCanceledException or IOException;

    public static void OpenDownloadPage()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(LatestReleaseUrl) { UseShellExecute = true });
        }
        catch (Exception error) { ConfigurationStore.Log("打开下载页失败", error); }
    }
}
