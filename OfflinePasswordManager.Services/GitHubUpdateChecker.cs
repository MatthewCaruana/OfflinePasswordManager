using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OfflinePasswordManager.Services;

public sealed class GitHubUpdateChecker(HttpClient httpClient)
{
    private const string Repository = "MatthewCaruana/OfflinePasswordManager";
    private const string ExecutableName = "OfflinePasswordManager.Wpf.exe";

    public async Task<Version?> FindUpdateAsync(Version installedVersion)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("OfflinePasswordManager");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        try
        {
            using var response = await httpClient.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            var release = await response.Content.ReadFromJsonAsync<Release>().ConfigureAwait(false);
            if (!Version.TryParse(release?.Tag?.TrimStart('v'), out var version) ||
                version.Build < 0 || version.Revision >= 0 || release?.Tag != $"v{version}")
                return null;

            // Assembly versions include a revision. Release tags use major.minor.patch.
            var installed = new Version(installedVersion.Major, installedVersion.Minor,
                Math.Max(installedVersion.Build, 0));

            return version > installed && release.Assets?.Any(asset => asset?.Name == ExecutableName) == true
                ? version
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null;
        }
    }

    public static Uri GetReleasePage(Version version) =>
        new($"https://github.com/{Repository}/releases/tag/v{version}");

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? Tag,
        [property: JsonPropertyName("assets")] Asset?[]? Assets);

    private sealed record Asset([property: JsonPropertyName("name")] string? Name);
}
