using System.Net;
using System.Text;
using MattEland.HopeLab.SignIn;

namespace MattEland.HopeLab.Tests.SignIn;

/// <summary>Answers HTTP calls in-process: one handler per "METHOD /path", and a record of what was sent.</summary>
internal sealed class FakeServer : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public List<HttpRequestMessage> Sent { get; } = [];

    /// <summary>While set, each request sent waits for it (or for its own cancellation) before it's answered.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<string?> Bodies { get; } = [];

    public FakeServer On(string method, string path, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        _routes[$"{method} {path}"] = answer;
        return this;
    }

    public FakeServer On(string method, string path, HttpStatusCode status, string? json = null, params (string Name, string Value)[] headers) =>
        On(method, path, _ => Respond(status, json, headers));

    public static HttpResponseMessage Respond(HttpStatusCode status, string? json = null, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status);
        if (json is not null)
        {
            response.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        foreach (var (name, value) in headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    public int Calls(string method, string path) =>
        Sent.Count(r => r.Method.Method == method && r.RequestUri!.AbsolutePath == path);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Sent.Add(request);
        Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        var key = $"{request.Method.Method} {request.RequestUri!.AbsolutePath}";
        return _routes.TryGetValue(key, out var answer)
            ? answer(request)
            : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request };
    }
}

/// <summary>A server that is not there.</summary>
internal sealed class NoServer : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new HttpRequestException("Connection refused");
}

internal static class Servers
{
    public const string Owner = """{"subject":"google:owner","email":"owner@example.test","name":"Owner","isOwner":true}""";

    public const string Guest = """{"subject":"google:guest","email":"guest@example.test","name":"Guest","isOwner":false}""";

    public const string DesktopClient = """{"clientId":"desktop-client.apps.googleusercontent.com","clientSecret":"public-desktop-secret"}""";

    public static readonly Uri DevelopmentServer = new("http://localhost:5173/");

    public static DesktopSessionOptions Options { get; } = new("Example")
    {
        NotSetUpHint = "Its owner sets the desktop client in the server's settings.",
        NotApprovedHint = "Its owner approves accounts in Settings.",
        UnreachableHint = "Check that the server is running.",
        SignsInByItself = origin => origin == DevelopmentServer,
    };
}
