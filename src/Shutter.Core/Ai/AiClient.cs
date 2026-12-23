// Copyright (c) 2026 Jayden Mistry. All rights reserved. Proprietary and confidential. Unauthorised copying, modification or distribution of this software, via any medium, is strictly prohibited.

// One JSON-schema call to Claude (Messages API), ChatGPT (Responses API) or the subscription proxy.
// Same endpoints, headers, schemas and error handling as askClaude/askOpenAI in Smart.swift.
// Runs inside the service only: the key never leaves SYSTEM-only storage.

using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shutter.Core.Ai;

public enum AiErrorKind { NoKey, Rejected, Billing, Unavailable, Unreachable, BadReply, Lapsed, Capped }

public sealed class AiException(AiErrorKind kind, string message = "") : Exception(message)
{
    public AiErrorKind Kind { get; } = kind;
}

public static class Keys
{
    /// A PCBricker / MacBricker subscription token: goes to the proxy, not to Anthropic.
    public static bool IsSubscription(string key) => key.StartsWith("mbs_");
    /// An OpenAI key: "sk-" or "sk-proj-", but not Anthropic's "sk-ant-".
    public static bool IsOpenAI(string key) => key.StartsWith("sk-") && !key.StartsWith("sk-ant-");
    public static string Kind(string key) => key.Length == 0 ? "" : IsSubscription(key) ? "subscription" : IsOpenAI(key) ? "openai" : "claude";
    public static string AiName(string key) => IsOpenAI(key) ? "ChatGPT" : "Claude";
    public static string Console(string key) => IsOpenAI(key) ? "platform.openai.com" : "platform.claude.com";

    /// Shared with the Mac app (Config.swift subscriptionAPIBase). Set once the Worker is deployed.
    public const string SubscriptionApiBase = "https://api.macbricker.co.uk";

    public static string ApiBase(string key) => IsSubscription(key) ? SubscriptionApiBase
        : IsOpenAI(key) ? "https://api.openai.com" : "https://api.anthropic.com";

    public static string ApiHost(string key) => new Uri(ApiBase(key)).Host;
}

public static class Models
{
    // MacBricker TODO.md "Next release", done here first (14 Dec 2026), still open for the Mac:
    // veto on Sonnet at high effort (was Opus; tested 51/51, half the cost) and explanation
    // judging on Haiku at high effort (was Sonnet low; 66/66, about a tenth of the cost).
    // Haiku has no server-side refusal fallback, so a refusal shows up as BadReply.
    // 21 Dec 2026: Sonnet and Opus moved to 5.6 (same prices as 5.5; matches MacBricker 2.42).
    // Haiku stays on 5.5, the current Haiku.
    public const string Haiku = "claude-haiku-5-5";
    public const string Sonnet = "claude-sonnet-5-6";
    public const string Opus = "claude-opus-5-6";

    /// The OpenAI model standing in for each Claude model (same tiers).
    public static string OpenAIFor(string claudeModel) =>
        claudeModel.Contains("haiku") ? "gpt-6-luna" : claudeModel.Contains("opus") ? "gpt-6.3-astra" : "gpt-6.2-sol";

    /// TODO.md "Pick the GPT models per feature": chosen per job, not only by tier, so one can
    /// change without the others. Untested with live calls (needs Jayden's OK and a cost estimate).
    public static readonly IReadOnlyDictionary<string, string> OpenAIByPurpose = new Dictionary<string, string>
    {
        ["check"] = "gpt-6-luna",
        ["free"] = "gpt-6-luna",
        ["appeal"] = "gpt-6-luna",
        ["veto"] = "gpt-6.2-sol",
    };
    public static string OpenAIFor(AiRequest r) => OpenAIByPurpose.TryGetValue(r.Purpose, out var m) ? m : OpenAIFor(r.Model);
}

public sealed record AiRequest(string Model, string Purpose, string System, string User, JsonObject Schema, string Effort)
{
    public bool NoThinking { get; init; }
    public bool ServerFallback { get; init; }
    /// 2048 for most calls. The veto asks for 4096: Sonnet 5.6 can use about twice the tokens per
    /// answer (thinking counts). The subscription server caps every request at 4096.
    public int MaxTokens { get; init; } = 2048;
}

public sealed class AiClient(HttpMessageHandler? handler = null)
{
    readonly HttpClient http = new(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(30) };

    /// Called after each successful call with (model that answered, purpose, input tokens, output tokens).
    public Action<string, string, long, long>? OnUsage { get; set; }

    /// Device ID sent to the subscription proxy (dormant until the proxy enforces one-machine Standard).
    public string? DeviceId { get; set; }

    public static bool IsBillingError(string message)
    {
        var m = message.ToLowerInvariant();
        return new[] { "credit balance", "billing", "usage limit", "spend limit", "spending limit", "purchase credits",
            "exceeded your current quota", "insufficient_quota" }.Any(m.Contains);
    }

    public async Task<JsonObject> AskAsync(string key, AiRequest r, CancellationToken ct = default)
    {
        key = key.Trim();
        if (key.Length == 0) throw new AiException(AiErrorKind.NoKey);
        if (Keys.IsOpenAI(key)) return await AskOpenAIAsync(key, r, ct);

        var body = new JsonObject
        {
            ["model"] = r.Model,
            ["max_tokens"] = Math.Min(r.MaxTokens, 4096),
            ["system"] = r.System,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = r.User }),
            ["output_config"] = new JsonObject
            {
                ["effort"] = r.Effort,
                ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = r.Schema.DeepClone() },
            },
        };
        // Thinking can't be turned off on the 5.6 models or Opus 5.5 (a 400): only Haiku gets it.
        if (r.NoThinking && r.Model.Contains("haiku")) body["thinking"] = new JsonObject { ["type"] = "disabled" };
        if (r.ServerFallback) body["fallbacks"] = "default";

        using var req = new HttpRequestMessage(HttpMethod.Post, Keys.ApiBase(key) + "/v1/messages")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-api-key", key);
        req.Headers.Add("anthropic-version", "2026-10-21");
        if (r.ServerFallback) req.Headers.Add("anthropic-beta", "server-side-fallback-2026-07-01");
        if (Keys.IsSubscription(key) && DeviceId != null) req.Headers.Add("x-shutter-device", DeviceId);

        var (status, json) = await SendAsync(req, ct);
        var apiMessage = json?["error"]?["message"]?.GetValue<string>() ?? $"HTTP {status}";
        if (status != 200 && IsBillingError(apiMessage)) throw new AiException(AiErrorKind.Billing, apiMessage);
        switch (status)
        {
            case 200: break;
            case 401: case 403: throw new AiException(AiErrorKind.Rejected, apiMessage);
            // Subscription proxy only: 402 = lapsed, 429 = daily cap. Both run on the saved list, so
            // cancelling unlocks nothing. (Weak point W12.)
            case 402: throw new AiException(AiErrorKind.Lapsed, apiMessage);
            case 429 when Keys.IsSubscription(key): throw new AiException(AiErrorKind.Capped, apiMessage);
            default: throw new AiException(AiErrorKind.Unavailable, apiMessage);
        }
        if (json!["usage"] is JsonObject u)
        {
            long N(string k) => u[k]?.GetValue<long>() ?? 0;
            var input = N("input_tokens") + N("cache_creation_input_tokens") + N("cache_read_input_tokens");
            OnUsage?.Invoke(json["model"]?.GetValue<string>() ?? r.Model, r.Purpose, input, N("output_tokens"));
        }
        // Anything but a normal finish (refusal, max_tokens, and on the 5.6 models
        // schema_enforcement_failed) can't be trusted: same rule as MacBricker 2.42.
        var stop = json["stop_reason"]?.GetValue<string>();
        if (stop != "end_turn") throw new AiException(AiErrorKind.BadReply, stop ?? "no stop_reason");
        // Read blocks by type: a reply can start with thinking blocks. The JSON is in the last text block.
        var text = (json["content"] as JsonArray)?.OfType<JsonObject>()
            .LastOrDefault(b => b["type"]?.GetValue<string>() == "text")?["text"]?.GetValue<string>();
        return ParseReply(text);
    }

    async Task<JsonObject> AskOpenAIAsync(string key, AiRequest r, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = Models.OpenAIFor(r),
            ["instructions"] = r.System,
            ["input"] = r.User,
            ["max_output_tokens"] = 4096,
            ["reasoning"] = new JsonObject { ["effort"] = r.NoThinking ? "none" : r.Effort },
            ["text"] = new JsonObject
            {
                ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = "reply", ["strict"] = true, ["schema"] = r.Schema.DeepClone() },
            },
            ["store"] = false,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("authorization", "Bearer " + key);
        var (status, json) = await SendAsync(req, ct);
        var err = json?["error"] as JsonObject;
        var apiMessage = err?["message"]?.GetValue<string>() ?? $"HTTP {status}";
        if (status != 200 && (IsBillingError(apiMessage) || err?["code"]?.GetValue<string>() == "insufficient_quota"))
            throw new AiException(AiErrorKind.Billing, apiMessage);
        switch (status)
        {
            case 200: break;
            case 401: case 403: throw new AiException(AiErrorKind.Rejected, apiMessage);
            default: throw new AiException(AiErrorKind.Unavailable, apiMessage);
        }
        if (json!["usage"] is JsonObject u)
            OnUsage?.Invoke(json["model"]?.GetValue<string>() ?? Models.OpenAIFor(r), r.Purpose,
                u["input_tokens"]?.GetValue<long>() ?? 0, u["output_tokens"]?.GetValue<long>() ?? 0);
        var content = (json["output"] as JsonArray)?.OfType<JsonObject>()
            .Where(o => o["type"]?.GetValue<string>() == "message")
            .SelectMany(o => (o["content"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>()).ToList() ?? new();
        if (content.Any(c => c["type"]?.GetValue<string>() == "refusal")) throw new AiException(AiErrorKind.BadReply, "refusal");
        return ParseReply(content.FirstOrDefault(c => c["type"]?.GetValue<string>() == "output_text")?["text"]?.GetValue<string>());
    }

    async Task<(int, JsonObject?)> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try { resp = await http.SendAsync(req, ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new AiException(AiErrorKind.Unreachable, e.Message); }
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            JsonObject? json = null;
            try { json = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
            return ((int)resp.StatusCode, json ?? new JsonObject());
        }
    }

    static JsonObject ParseReply(string? text)
    {
        if (text == null) throw new AiException(AiErrorKind.BadReply);
        try { return JsonNode.Parse(text) as JsonObject ?? throw new AiException(AiErrorKind.BadReply); }
        catch (JsonException) { throw new AiException(AiErrorKind.BadReply); }
    }

    /// Checks a pasted key without spending anything (lists models). Setup's "Test key".
    public async Task<string> TestKeyAsync(string key, CancellationToken ct = default)
    {
        key = key.Trim();
        using var req = new HttpRequestMessage(HttpMethod.Get, Keys.ApiBase(key) + "/v1/models");
        if (Keys.IsOpenAI(key)) req.Headers.Add("authorization", "Bearer " + key);
        else { req.Headers.Add("x-api-key", key); req.Headers.Add("anthropic-version", "2026-10-21"); }
        try
        {
            var (code, json) = await SendAsync(req, ct);
            return code switch
            {
                200 => "ok",
                401 => "That key was rejected. Check you copied all of it.",
                402 => "That subscription isn't active.",
                _ => json?["error"]?["message"]?.GetValue<string>() ?? $"HTTP {code}",
            };
        }
        catch (AiException e) { return $"Couldn't reach {Keys.AiName(key)}: {e.Message}"; }
    }

    /// True if the wider internet works: tells "offline" apart from "the AI's API is blocked".
    public async Task<bool> InternetWorksAsync()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, "https://www.msftconnecttest.com/connecttest.txt");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var r = await http.SendAsync(req, cts.Token);
            return r.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}
