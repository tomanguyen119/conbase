using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Conbase.Application.Ai;
using Microsoft.Extensions.Logging;

namespace Conbase.Infrastructure.Ai;

/// <summary>
/// Provider-neutral gateway over HTTP (named HttpClient "llm"): the Anthropic Messages API, and OpenAI-style chat completions
/// (OpenAI, Azure OpenAI, or any compatible server). Errors are reported without echoing the key or the response body.
/// </summary>
public sealed class LlmClient(IHttpClientFactory factory, ILogger<LlmClient> log) : ILlmClient
{
    public const string HttpClientName = "llm";
    public const string AnthropicVersion = "2026-10-21";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<LlmResponse> CompleteAsync(LlmEndpoint endpoint, LlmRequest request, CancellationToken ct = default)
    {
        using var message = endpoint.ProviderCode == AiProviderCodes.Anthropic ? Anthropic(endpoint, request) : ChatCompletions(endpoint, request);
        HttpResponseMessage response;
        try
        {
            response = await factory.CreateClient(HttpClientName).SendAsync(message, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "AI provider {Provider} unreachable", endpoint.ProviderCode);
            throw new LlmException("không kết nối được máy chủ AI.");
        }
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("AI provider {Provider} returned {Status}: {Body}", endpoint.ProviderCode, (int)response.StatusCode,
                    body.Length > 500 ? body[..500] : body);
                throw new LlmException((int)response.StatusCode switch
                {
                    401 or 403 => "khóa API không hợp lệ hoặc không có quyền.",
                    404 => "không tìm thấy mô hình hoặc địa chỉ máy chủ.",
                    429 => "nhà cung cấp đang giới hạn tần suất, thử lại sau.",
                    >= 500 => "máy chủ AI đang gặp sự cố.",
                    _ => $"yêu cầu bị từ chối (HTTP {(int)response.StatusCode}).",
                });
            }
            try
            {
                var root = JsonNode.Parse(body) as JsonObject ?? throw new JsonException();
                return endpoint.ProviderCode == AiProviderCodes.Anthropic ? ParseAnthropic(root) : ParseChat(root);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                log.LogWarning(ex, "AI provider {Provider} returned an unreadable response", endpoint.ProviderCode);
                throw new LlmException("phản hồi của máy chủ AI không đúng định dạng.");
            }
        }
    }

    // ------------------------------------------------------------------ Anthropic Messages API
    private static HttpRequestMessage Anthropic(LlmEndpoint e, LlmRequest r)
    {
        var messages = new JsonArray();
        JsonObject? last = null;
        foreach (var m in r.Messages)
        {
            JsonNode content;
            string role;
            switch (m.Role)
            {
                case "assistant":
                    role = "assistant";
                    if (m.Raw is not null) content = JsonNode.Parse(m.Raw)!; // provider's own blocks (thinking included), replayed unchanged
                    else
                    {
                        var blocks = new JsonArray();
                        if (!string.IsNullOrEmpty(m.Text)) blocks.Add(new JsonObject { ["type"] = "text", ["text"] = m.Text });
                        foreach (var c in m.ToolCalls ?? [])
                            blocks.Add(new JsonObject { ["type"] = "tool_use", ["id"] = c.Id, ["name"] = c.Name, ["input"] = ParseObject(c.ArgumentsJson) });
                        if (blocks.Count == 0) blocks.Add(new JsonObject { ["type"] = "text", ["text"] = "…" });
                        content = blocks;
                    }
                    break;
                case "tool":
                    role = "user";
                    content = new JsonArray(new JsonObject
                    {
                        ["type"] = "tool_result", ["tool_use_id"] = m.ToolCallId, ["content"] = m.Text ?? "", ["is_error"] = m.IsError,
                    });
                    break;
                default:
                    role = "user";
                    var parts = new JsonArray();
                    foreach (var img in m.Images ?? [])
                        parts.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = img.MediaType, ["data"] = img.Base64 } });
                    parts.Add(new JsonObject { ["type"] = "text", ["text"] = m.Text ?? "" });
                    content = parts;
                    break;
            }
            // consecutive same-role turns are merged (all tool results of one step travel in a single user message)
            if (last is not null && (string?)last["role"] == role && last["content"] is JsonArray prev && content is JsonArray next)
            {
                foreach (var block in next.ToList()) { next.Remove(block); prev.Add(block); }
                continue;
            }
            last = new JsonObject { ["role"] = role, ["content"] = content };
            messages.Add(last);
        }

        var body = new JsonObject
        {
            ["model"] = r.Model,
            ["max_tokens"] = r.MaxTokens,
            ["system"] = r.System,
            ["messages"] = messages,
        };
        if (r.Tools.Count > 0)
            body["tools"] = new JsonArray(r.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["name"] = t.Name, ["description"] = t.Description, ["input_schema"] = JsonNode.Parse(t.InputSchema.GetRawText()),
            }).ToArray());
        // current Opus/Sonnet/Fable generations: explicit effort (Opus 5.5 defaults to medium) and server-side refusal fallback
        var modern = r.Model.StartsWith("claude-opus-5", StringComparison.Ordinal) || r.Model.StartsWith("claude-sonnet-5-5", StringComparison.Ordinal)
                     || r.Model.StartsWith("claude-fable-5", StringComparison.Ordinal);
        if (modern)
        {
            body["output_config"] = new JsonObject { ["effort"] = "medium" };
            body["fallbacks"] = "default";
        }

        var req = new HttpRequestMessage(HttpMethod.Post, (e.BaseUrl ?? "https://api.anthropic.com") + "/v1/messages")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-api-key", e.ApiKey);
        req.Headers.Add("anthropic-version", AnthropicVersion);
        if (modern) req.Headers.Add("anthropic-beta", "server-side-fallback-2026-07-01");
        return req;
    }

    private static LlmResponse ParseAnthropic(JsonObject root)
    {
        var content = root["content"] as JsonArray ?? [];
        var text = new StringBuilder();
        var calls = new List<LlmToolCall>();
        foreach (var block in content.OfType<JsonObject>())
        {
            switch ((string?)block["type"])
            {
                case "text":
                    text.Append((string?)block["text"]);
                    break;
                case "tool_use":
                    calls.Add(new LlmToolCall((string)block["id"]!, (string)block["name"]!, block["input"]?.ToJsonString() ?? "{}"));
                    break;
            }
        }
        var usage = root["usage"] as JsonObject;
        var tokensIn = Int(usage?["input_tokens"]) + Int(usage?["cache_creation_input_tokens"]) + Int(usage?["cache_read_input_tokens"]);
        return new LlmResponse(text.Length > 0 ? text.ToString() : null, calls, tokensIn, Int(usage?["output_tokens"]),
            (string?)root["stop_reason"] ?? "end_turn", content.ToJsonString());
    }

    // ------------------------------------------------------------------ OpenAI-style chat completions
    private static HttpRequestMessage ChatCompletions(LlmEndpoint e, LlmRequest r)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = r.System } };
        foreach (var m in r.Messages)
        {
            switch (m.Role)
            {
                case "assistant":
                    var a = new JsonObject { ["role"] = "assistant", ["content"] = m.Text ?? "" };
                    if (m.ToolCalls is { Count: > 0 })
                        a["tool_calls"] = new JsonArray(m.ToolCalls.Select(c => (JsonNode)new JsonObject
                        {
                            ["id"] = c.Id, ["type"] = "function", ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.ArgumentsJson },
                        }).ToArray());
                    messages.Add(a);
                    break;
                case "tool":
                    messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = m.ToolCallId, ["content"] = m.Text ?? "" });
                    break;
                default:
                    if (m.Images is { Count: > 0 })
                    {
                        var parts = new JsonArray();
                        foreach (var img in m.Images)
                            parts.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{img.MediaType};base64,{img.Base64}" } });
                        parts.Add(new JsonObject { ["type"] = "text", ["text"] = m.Text ?? "" });
                        messages.Add(new JsonObject { ["role"] = "user", ["content"] = parts });
                    }
                    else messages.Add(new JsonObject { ["role"] = "user", ["content"] = m.Text ?? "" });
                    break;
            }
        }
        var body = new JsonObject { ["messages"] = messages };
        if (e.ProviderCode != AiProviderCodes.AzureOpenAi) body["model"] = r.Model;
        body[e.ProviderCode == AiProviderCodes.OpenAi ? "max_completion_tokens" : "max_tokens"] = r.MaxTokens;
        if (r.Tools.Count > 0)
            body["tools"] = new JsonArray(r.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject { ["name"] = t.Name, ["description"] = t.Description, ["parameters"] = JsonNode.Parse(t.InputSchema.GetRawText()) },
            }).ToArray());

        var url = e.ProviderCode switch
        {
            AiProviderCodes.AzureOpenAi => $"{e.BaseUrl}/openai/deployments/{Uri.EscapeDataString(r.Model)}/chat/completions?api-version=2024-10-21",
            AiProviderCodes.OpenAi => (e.BaseUrl ?? "https://api.openai.com/v1") + "/chat/completions",
            _ => e.BaseUrl + "/chat/completions",
        };
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (e.ProviderCode == AiProviderCodes.AzureOpenAi) req.Headers.Add("api-key", e.ApiKey);
        else req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", e.ApiKey);
        return req;
    }

    private static LlmResponse ParseChat(JsonObject root)
    {
        var choice = (root["choices"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault() ?? throw new JsonException("no choices");
        var msg = choice["message"] as JsonObject ?? throw new JsonException("no message");
        var calls = (msg["tool_calls"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(c => new LlmToolCall((string)c["id"]!, (string)c["function"]!["name"]!, (string?)c["function"]!["arguments"] ?? "{}"))
            .ToList();
        var usage = root["usage"] as JsonObject;
        var finish = (string?)choice["finish_reason"] switch { "length" => "max_tokens", "content_filter" => "refusal", "tool_calls" => "tool_use", _ => "end_turn" };
        return new LlmResponse((string?)msg["content"], calls, Int(usage?["prompt_tokens"]), Int(usage?["completion_tokens"]), finish, null);
    }

    private static int Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;

    private static JsonNode ParseObject(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { return new JsonObject(); }
    }
}
