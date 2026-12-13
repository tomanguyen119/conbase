using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Conbase.Tests.Infrastructure;

/// <summary>Stands in for the AI provider over HTTP (named client "llm"): replies are scripted per test, requests are recorded.</summary>
public sealed class ScriptedLlm
{
    public sealed record Call(string Url, Dictionary<string, string> Headers, JsonObject Body);

    private readonly ConcurrentQueue<Func<Call, HttpResponseMessage>> _replies = new();
    public ConcurrentQueue<Call> Calls { get; } = new();

    public void Reset()
    {
        _replies.Clear();
        Calls.Clear();
    }

    public void Enqueue(Func<Call, HttpResponseMessage> reply) => _replies.Enqueue(reply);

    // --- OpenAI-compatible replies
    public void ChatText(string text, int tokensIn = 100, int tokensOut = 20) =>
        Enqueue(_ => Json(new { choices = new[] { new { message = new { role = "assistant", content = text }, finish_reason = "stop" } },
            usage = new { prompt_tokens = tokensIn, completion_tokens = tokensOut } }));

    public void ChatTool(string name, object args, string id = "call_1", int tokensIn = 100, int tokensOut = 20) =>
        Enqueue(_ => Json(new
        {
            choices = new[] { new { message = new { role = "assistant", content = (string?)null,
                tool_calls = new[] { new { id, type = "function", function = new { name, arguments = JsonSerializer.Serialize(args) } } } }, finish_reason = "tool_calls" } },
            usage = new { prompt_tokens = tokensIn, completion_tokens = tokensOut },
        }));

    public void Status(HttpStatusCode code) => Enqueue(_ => new HttpResponseMessage(code) { Content = new StringContent("{\"error\":{\"message\":\"secret detail\"}}") });

    public static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    internal async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var headers = request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => string.Join(",", h.Value));
        var body = request.Content is null ? new JsonObject() : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct)) as JsonObject ?? new JsonObject();
        var call = new Call(request.RequestUri!.ToString(), headers, body);
        Calls.Enqueue(call);
        return _replies.TryDequeue(out var reply)
            ? reply(call)
            : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("no scripted reply") };
    }
}

public sealed class ScriptedLlmHandler(ScriptedLlm script) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => script.HandleAsync(request, ct);
}
