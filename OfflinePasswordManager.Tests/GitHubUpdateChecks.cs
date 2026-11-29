using System.Net;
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
        await CheckAsync(HttpStatusCode.OK, "invalid json", null);
        await CheckAsync(HttpStatusCode.NotFound, "", null);
        await CheckAsync(null, "", null);

        async Task CheckAsync(HttpStatusCode? status, string body, Version? expected)
        {
            using var client = new HttpClient(new ReleaseHandler(status, body));
            var actual = await new GitHubUpdateChecker(client).FindUpdateAsync(installed);
            if (actual != expected)
                throw new InvalidOperationException($"Expected update {expected}, got {actual} for HTTP {status}: {body}");
        }
    }

    private static string Release(string tag) =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"OfflinePasswordManager.Wpf.exe"}]}""";

    private sealed class ReleaseHandler(HttpStatusCode? status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            status is { } code
                ? Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) })
                : Task.FromException<HttpResponseMessage>(new HttpRequestException("Offline"));
    }
}
