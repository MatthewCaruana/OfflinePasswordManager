using System.Net;
using System.Security.Cryptography;
using OfflinePasswordManager.Services;

internal static class GitHubUpdateChecks
{
    public static async Task RunAsync()
    {
        var installed = new Version(1, 0, 2, 0);
        await CheckAsync(HttpStatusCode.OK, Release("v1.0.10"), new Version(1, 0, 10));
        await CheckAsync(HttpStatusCode.OK, Release("v1.0.2"), null);
        await CheckAsync(HttpStatusCode.OK, Release("v1.0.1"), null);
        await CheckAsync(HttpStatusCode.OK, Release("v1.1.0-preview"), null);
        await CheckAsync(HttpStatusCode.OK, """{"tag_name":"v1.1.0","assets":[]}""", null);
        await CheckAsync(HttpStatusCode.OK, Release("v1.1.0", "sha256:invalid"), null);
        await CheckAsync(HttpStatusCode.OK, "invalid json", null);
        await CheckAsync(HttpStatusCode.NotFound, "", null);
        await CheckAsync(null, "", null);
        await CheckDownloadAsync();

        async Task CheckAsync(HttpStatusCode? status, string body, Version? expected)
        {
            using var client = new HttpClient(new ReleaseHandler(status, body));
            var actual = (await new GitHubUpdateChecker(client).FindUpdateAsync(installed))?.Version;
            if (actual != expected)
                throw new InvalidOperationException($"Expected update {expected}, got {actual} for HTTP {status}: {body}");
        }
    }

    private static string Release(string tag, string? digest = null) =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"OfflinePasswordManager.Wpf.exe","digest":"{{digest ?? ("sha256:" + new string('a', 64))}}"}]}""";

    private static async Task CheckDownloadAsync()
    {
        const string payload = "test update content";
        byte[] expected = System.Text.Encoding.UTF8.GetBytes(payload);
        string hash = Convert.ToHexString(SHA256.HashData(expected));
        var update = new GitHubUpdateChecker.Update(new Version(1, 0, 10), hash);
        var directory = Directory.CreateTempSubdirectory("opm-update-");
        try
        {
            using var client = new HttpClient(new ReleaseHandler(HttpStatusCode.OK, payload));
            var checker = new GitHubUpdateChecker(client);
            var existing = Path.Combine(directory.FullName, "OfflinePasswordManager-1.0.10.exe");
            await File.WriteAllTextAsync(existing, "keep this file");

            var downloaded = await checker.DownloadAsync(update, directory.FullName, CancellationToken.None);
            if (downloaded == existing || !expected.SequenceEqual(await File.ReadAllBytesAsync(downloaded)) ||
                await File.ReadAllTextAsync(existing) != "keep this file")
                throw new InvalidOperationException("The verified download did not preserve an existing file.");

            if (OperatingSystem.IsWindows() &&
                !(await File.ReadAllTextAsync(downloaded + ":Zone.Identifier")).Contains("ZoneId=3"))
                throw new InvalidOperationException("The downloaded file is missing its Internet zone mark.");

            try
            {
                await checker.DownloadAsync(update with { Sha256 = new string('0', 64) },
                    directory.FullName, CancellationToken.None);
                throw new InvalidOperationException("The downloader accepted a mismatched checksum.");
            }
            catch (InvalidDataException)
            {
                if (directory.EnumerateFiles().Count() != 2)
                    throw new InvalidOperationException("A failed download left files behind.");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private sealed class ReleaseHandler(HttpStatusCode? status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            status is { } code
                ? Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) })
                : Task.FromException<HttpResponseMessage>(new HttpRequestException("Offline"));
    }
}
