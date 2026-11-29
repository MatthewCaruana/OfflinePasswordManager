using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OfflinePasswordManager.Services;

public sealed class GitHubUpdateChecker(HttpClient httpClient)
{
    private const string Repository = "MatthewCaruana/OfflinePasswordManager";
    private const string ExecutableName = "OfflinePasswordManager.Wpf.exe";

    public sealed record Update(Version Version, string Sha256);

    public async Task<Update?> FindUpdateAsync(Version installedVersion)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("OfflinePasswordManager");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        try
        {
            using var response = await httpClient.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            var release = await response.Content.ReadFromJsonAsync<Release>(timeout.Token).ConfigureAwait(false);
            if (!Version.TryParse(release?.Tag?.TrimStart('v'), out var version) ||
                version.Build < 0 || version.Revision >= 0 || release?.Tag != $"v{version}")
                return null;

            // Assembly versions include a revision. Release tags use major.minor.patch.
            var installed = new Version(installedVersion.Major, installedVersion.Minor,
                Math.Max(installedVersion.Build, 0));

            var digest = release.Assets?.FirstOrDefault(asset => asset?.Name == ExecutableName)?.Digest;
            const string prefix = "sha256:";
            if (version <= installed || digest is null || !digest.StartsWith(prefix, StringComparison.Ordinal))
                return null;

            var hash = digest[prefix.Length..];
            return hash.Length == 64 && hash.All(Uri.IsHexDigit) ? new Update(version, hash) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            return null;
        }
    }

    public async Task<string> DownloadAsync(Update update, string directory, CancellationToken cancellationToken)
    {
        var downloadUri = new Uri($"https://github.com/{Repository}/releases/download/v{update.Version}/{ExecutableName}");
        using var response = await httpClient.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".vault-update-{Guid.NewGuid():N}.download");
        var fileName = $"OfflinePasswordManager-{update.Version}";
        var destination = Path.Combine(directory, fileName + ".exe");

        using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            bufferSize: 81920, useAsync: true);
        try
        {
            await using (file.ConfigureAwait(false))
            {
                await source.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                file.Position = 0;
                var digest = await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(Convert.ToHexString(digest), update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download did not match GitHub's checksum.");
            }

            if (OperatingSystem.IsWindows())
            {
                // Keep the Windows Internet-zone mark on the file when the user opens it.
                await File.WriteAllTextAsync(temporaryPath + ":Zone.Identifier",
                    "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=" + downloadUri.AbsoluteUri + "\r\n",
                    cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporaryPath, destination);
            }
            catch (IOException) when (File.Exists(destination))
            {
                destination = Path.Combine(directory, $"{fileName}-{Guid.NewGuid():N}.exe");
                File.Move(temporaryPath, destination);
            }

            return destination;
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? Tag,
        [property: JsonPropertyName("assets")] Asset?[]? Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("digest")] string? Digest);
}
