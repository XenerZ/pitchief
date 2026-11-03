using System.Net;
using System.Text;

namespace PitChief.Tests.Fakes;

/// <summary>Stands in for SimHub's web server: answers by path, can be slow or refuse, and counts parallel requests.</summary>
public sealed class FakeSimHubHandler : HttpMessageHandler
{
    private int _inFlight;

    /// <summary>Path (e.g. <c>/api/GetGamedata</c>) → body; null refuses the connection.</summary>
    public Func<string, string?> Respond { get; set; } = _ => null;

    public TimeSpan Delay { get; set; }

    public int MaxConcurrent { get; private set; }

    public List<string> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var now = Interlocked.Increment(ref _inFlight);
        lock (Requests)
        {
            MaxConcurrent = Math.Max(MaxConcurrent, now);
            Requests.Add(request.RequestUri!.AbsolutePath);
        }

        try
        {
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
            var body = Respond(request.RequestUri!.AbsolutePath) ?? throw new HttpRequestException("Connection refused");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }
}
