// Copyright (c) 2026 Jayden Mistry. All rights reserved.

using System.Net;
using System.Text;
using Shutter.Core;
using Shutter.Core.Ai;
using Xunit;

namespace Shutter.Core.Tests;

public class TamperLogTests
{
    static (TamperLog Log, string Path, Func<string?> Anchor) Make()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".log");
        string? anchor = null;
        return (new TamperLog(p, () => anchor, a => anchor = a), p, () => anchor);
    }

    [Fact] public void ChainVerifies()
    {
        var (log, _, _) = Make();
        log.Record(TamperKinds.BlockerKilled, "pid 42");
        log.Record(TamperKinds.ServiceStopped, "");
        var (entries, problem) = log.Verify();
        Assert.Null(problem);
        Assert.Equal(2, entries.Count);
    }

    [Fact] public void EditIsCaught()
    {
        var (log, path, _) = Make();
        log.Record(TamperKinds.BlockerKilled, "pid 42");
        File.WriteAllText(path, File.ReadAllText(path).Replace("pid 42", "pid 43"));
        Assert.Equal("the tamper record was edited", log.Verify().Problem);
    }

    [Fact] public void DeleteAndRewindAreCaught()
    {
        var (log, path, _) = Make();
        log.Record(TamperKinds.BlockerKilled, "1");
        var first = File.ReadAllText(path);
        log.Record(TamperKinds.BlockerKilled, "2");
        File.WriteAllText(path, first);
        Assert.Equal("the tamper record was cut short or replaced", log.Verify().Problem);
        File.Delete(path);
        Assert.Equal("the tamper record was deleted", log.Verify().Problem);
        Assert.NotNull(log.CheckOnStart());
        Assert.Null(log.Verify().Problem); // restarted, with the tampering as its first line
        Assert.Equal(TamperKinds.RecordTampered, log.Verify().Entries[0].Kind);
    }
}

public class JsonTests
{
    [Fact] public void DatesMatchSwiftIso8601()
    {
        var v = new HardVeto { Night = "2026-12-07", Start = 1350, Reason = "x", Granted = DateTimeOffset.Parse("2026-12-07T23:00:00Z") };
        var s = Json.Serialize(v);
        Assert.Contains("\"granted\":\"2026-12-07T23:00:00Z\"", s);
        Assert.DoesNotContain("until", s);
        // A file written by the Mac app loads.
        var mac = "[{\"night\":\"2026-12-07\",\"start\":1350,\"reason\":\"Comp\",\"granted\":\"2026-12-06T12:00:00Z\"}]";
        Assert.Equal(1350, Json.Deserialize<List<HardVeto>>(mac)![0].Start);
        var cats = "[{\"key\":\"web:reddit.com\",\"name\":\"reddit.com\",\"category\":\"unproductive\",\"saved\":\"2026-12-01T10:00:00Z\"}]";
        Assert.Equal(Category.Unproductive, Json.Deserialize<List<SavedCategory>>(cats)![0].Category);
    }
}

sealed class Canned(HttpStatusCode code, string body) : HttpMessageHandler
{
    public HttpRequestMessage? Last;
    public string? LastBody;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
    {
        Last = r;
        LastBody = r.Content == null ? null : await r.Content.ReadAsStringAsync(ct);
        return new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}

public class AiClientTests
{
    const string Ok = """{"model":"claude-haiku-5-5","stop_reason":"end_turn","usage":{"input_tokens":100,"output_tokens":20},"content":[{"type":"thinking","thinking":""},{"type":"text","text":"{\"verdict\":\"unproductive\",\"reason\":\"Reddit\",\"category\":\"either\"}"}]}""";

    [Fact] public async Task ClassifyParsesAndRoutes()
    {
        var h = new Canned(HttpStatusCode.OK, Ok);
        var ai = new AiClient(h);
        string? usage = null;
        ai.OnUsage = (m, p, i, o) => usage = $"{m} {p} {i} {o}";
        var r = await Prompts.ClassifyAsync(ai, "sk-ant-x", new Activity { App = "Chrome", Exe = "chrome.exe", Url = "https://reddit.com" }, "", null, null, TimeZoneInfo.Utc);
        Assert.Equal(Verdict.Unproductive, r.Verdict);
        Assert.Equal("https://api.anthropic.com/v1/messages", h.Last!.RequestUri!.ToString());
        Assert.Equal("claude-haiku-5-5 check 100 20", usage);
        Assert.Contains("\"thinking\":{\"type\":\"disabled\"}", h.LastBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.PaymentRequired, AiErrorKind.Lapsed)]
    [InlineData(HttpStatusCode.TooManyRequests, AiErrorKind.Capped)]
    [InlineData(HttpStatusCode.Unauthorized, AiErrorKind.Rejected)]
    [InlineData(HttpStatusCode.ServiceUnavailable, AiErrorKind.Unavailable)]
    public async Task SubscriptionErrors(HttpStatusCode code, AiErrorKind kind)
    {
        var h = new Canned(code, """{"type":"error","error":{"type":"x","message":"nope"}}""");
        var ai = new AiClient(h) { DeviceId = "abc" };
        var e = await Assert.ThrowsAsync<AiException>(() => Prompts.ClassifyAsync(ai, "mbs_token", new Activity { App = "a", Exe = "a.exe" }, "", null, null, TimeZoneInfo.Utc));
        Assert.Equal(kind, e.Kind);
        Assert.StartsWith(Keys.SubscriptionApiBase, h.Last!.RequestUri!.ToString());
        Assert.Equal("abc", h.Last.Headers.GetValues("x-shutter-device").Single());
    }

    // 21 Dec 2026: veto on Sonnet 5.6 with room to think; Haiku stays on 5.5.
    [Fact] public async Task VetoUsesSonnet56With4096Tokens()
    {
        var h = new Canned(HttpStatusCode.OK, """{"model":"claude-sonnet-5-6","stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1},"content":[{"type":"thinking","thinking":""},{"type":"text","text":"{\"approved\":false,\"block\":\"none\",\"reason\":\"x\",\"reply\":\"No.\",\"minutes\":0,\"scope\":\"\"}"}]}""");
        var c = new Config { PinnedTimeZone = Schedule.FixedZone(0), Ranges = { new BlockRange(22 * 60, 6 * 60, new[] { 1, 2, 3, 4, 5, 6, 7 }) } };
        var (veto, reply) = await Prompts.RequestVetoAsync(new AiClient(h), "sk-ant-x", "competition", c, new List<HardVeto>(), DateTimeOffset.Parse("2026-12-07T10:00:00Z"), false);
        Assert.Null(veto);
        Assert.Equal("No.", reply);
        Assert.Contains("\"model\":\"claude-sonnet-5-6\"", h.LastBody);
        Assert.Contains("\"max_tokens\":4096", h.LastBody);
        Assert.Contains("\"effort\":\"high\"", h.LastBody);
        Assert.DoesNotContain("disabled", h.LastBody);
        Assert.Equal("claude-opus-5-6", Models.Opus);
        Assert.Equal("claude-haiku-5-5", Models.Haiku);
    }

    [Theory]
    [InlineData("schema_enforcement_failed")]
    [InlineData("max_tokens")]
    [InlineData("refusal")]
    public async Task OnlyANormalFinishIsTrusted(string stop)
    {
        var h = new Canned(HttpStatusCode.OK, Ok.Replace("end_turn", stop));
        var e = await Assert.ThrowsAsync<AiException>(() => new AiClient(h).AskAsync("sk-ant-x", new AiRequest(Models.Sonnet, "veto", "s", "u", new(), "high")));
        Assert.Equal(AiErrorKind.BadReply, e.Kind);
    }

    [Fact] public async Task ThinkingIsOnlyTurnedOffForHaiku()
    {
        var h = new Canned(HttpStatusCode.OK, Ok);
        await new AiClient(h).AskAsync("sk-ant-x", new AiRequest(Models.Sonnet, "x", "s", "u", new(), "low") { NoThinking = true });
        Assert.DoesNotContain("disabled", h.LastBody);
        Assert.Contains("\"max_tokens\":2048", h.LastBody);
    }

    [Fact] public void PricesCover56() => Assert.Equal(2.0, Rules.Cost("claude-sonnet-5-6", 1_000_000, 0), 3);

    [Fact] public async Task BillingIsSpotted()
    {
        var h = new Canned(HttpStatusCode.BadRequest, """{"error":{"message":"Your credit balance is too low"}}""");
        var e = await Assert.ThrowsAsync<AiException>(() => new AiClient(h).AskAsync("sk-ant-x",
            new AiRequest("claude-haiku-5-5", "check", "s", "u", new(), "low")));
        Assert.Equal(AiErrorKind.Billing, e.Kind);
    }

    [Fact] public async Task OpenAIKeyGoesToResponses()
    {
        var h = new Canned(HttpStatusCode.OK, """{"model":"gpt-6-luna","usage":{"input_tokens":5,"output_tokens":5},"output":[{"type":"message","content":[{"type":"output_text","text":"{\"a\":1}"}]}]}""");
        var o = await new AiClient(h).AskAsync("sk-proj-x", new AiRequest(Models.Haiku, "check", "s", "u", new(), "low") { NoThinking = true });
        Assert.Equal(1, o["a"]!.GetValue<int>());
        Assert.Equal("https://api.openai.com/v1/responses", h.Last!.RequestUri!.ToString());
        Assert.Contains("\"effort\":\"none\"", h.LastBody);
        Assert.Contains("gpt-6-luna", h.LastBody);
    }

    [Fact] public async Task VetoLimitsAreCode()
    {
        var c = new Config { PinnedTimeZone = Schedule.FixedZone(0), Ranges = { new BlockRange(23 * 60, 7 * 60) } };
        var now = DateTimeOffset.Parse("2026-12-07T12:00:00Z");
        var past = Enumerable.Range(0, 3).Select(i => new HardVeto { Night = "x", Granted = now.AddDays(-i - 1) }).ToList();
        var (v, reply) = await Prompts.RequestVetoAsync(new AiClient(new Canned(HttpStatusCode.InternalServerError, "")), "sk-ant-x", "please", c, past, now, false);
        Assert.Null(v);
        Assert.StartsWith("That's all 3 sleep block vetoes", reply); // no API call was needed
    }
}

public class UpdateTests
{
    [Fact] public void OnlyOurMsiWithAHash()
    {
        var good = new WindowsRelease { Version = "0.2", Url = "https://macbricker.co.uk/downloads/WindowsShutter-0.2.msi", Sha256 = new string('a', 64) };
        Assert.True(Updates.Valid(good));
        Assert.False(Updates.Valid(new WindowsRelease { Url = "https://evil.example/x.msi", Sha256 = new string('a', 64) }));
        Assert.False(Updates.Valid(new WindowsRelease { Url = good.Url, Sha256 = "short" }));
    }

    [Fact] public void SubscriptionLinksAreChecked()
    {
        Assert.True(SubscriptionOptions.SafeLink("https://buy.stripe.com/abc"));
        Assert.False(SubscriptionOptions.SafeLink("http://buy.stripe.com/abc"));
        Assert.False(SubscriptionOptions.SafeLink("https://buy.stripe.com.evil.io/abc"));
        Assert.False(new SubscriptionOptions().Enabled); // dormant by default
    }
}
