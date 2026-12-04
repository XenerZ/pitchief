using System.Net;
using System.Text;

namespace PitChief.Tests.Fakes;

/// <summary>Answers every request with the given release JSON (or a status); nothing leaves the process.</summary>
public sealed class FakeReleaseHandler : HttpMessageHandler
{
    public string Json { get; set; } = "{}";

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    public List<string> Requests { get; } = [];

    /// <summary>A release <paramref name="tag"/> with a well-formed setup asset whose digest is <paramref name="sha256"/>.</summary>
    public static string Release(string tag, string sha256, string repository = PitChief.UI.Updates.UpdateService.Repository)
    {
        var name = $"PitChief-Setup-{tag.TrimStart('v')}.exe";
        return $$"""{ "tag_name": "{{tag}}", "assets": [ { "name": "{{name}}", "browser_download_url": "https://github.com/{{repository}}/releases/download/{{tag}}/{{name}}", "digest": "sha256:{{sha256}}" } ] }""";
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!.ToString());
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Json, Encoding.UTF8, "application/json") });
    }
}
