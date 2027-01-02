using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BartenderBot.Tests;

internal sealed class ChatHttpStub(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    : HttpMessageHandler
{
    internal int Calls => calls;
    private int calls;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Interlocked.Increment(ref calls);
        return send(request, token);
    }

    internal OllamaClient Connect(ChatOptions options) =>
        new(new HttpClient(this) { MaxResponseContentBufferSize = 128 * 1024 }, options, NullLogger<OllamaClient>.Instance);

    internal static HttpResponseMessage Answer(string text = "Слушаю.") => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new
        {
            done = true, done_reason = "stop", prompt_eval_count = 123, total_duration = 42_000_000,
            message = new { role = "assistant", content = text, thinking = "никогда не публиковать" }
        })
    };
}

public class OllamaTests
{
    [Fact]
    public async Task SendsOnlyConfiguredChatFieldsAndUsesOnlyAssistantContent()
    {
        using var fixture = new ChatFixture();
        fixture.Values["OLLAMA_MODEL"] = "local-model:test";
        fixture.Values["OLLAMA_BASE_URL"] = "http://local.invalid:1234";
        var config = fixture.Options;
        var stub = new ChatHttpStub(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("http://local.invalid:1234/api/chat", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            var body = await request.Content!.ReadAsStringAsync(token);
            Assert.DoesNotContain("fake-discord-secret", body);
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            Assert.Equal(5, root.EnumerateObject().Count());
            Assert.Equal("local-model:test", root.GetProperty("model").GetString());
            Assert.False(root.GetProperty("think").GetBoolean());
            Assert.False(root.GetProperty("stream").GetBoolean());
            var messages = root.GetProperty("messages");
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Equal(config.Prompt, messages[0].GetProperty("content").GetString());
            Assert.Equal("Привет", messages[1].GetProperty("content").GetString());
            var options = root.GetProperty("options");
            Assert.Equal(512, options.GetProperty("num_predict").GetInt32());
            Assert.Equal(0.5, options.GetProperty("temperature").GetDouble());
            Assert.Equal(0.9, options.GetProperty("top_p").GetDouble());
            Assert.Equal(1.1, options.GetProperty("repeat_penalty").GetDouble());
            return ChatHttpStub.Answer("  Привет! ");
        });
        using var client = stub.Connect(config);
        var reply = await client.GenerateAsync([new("system", config.Prompt), new("user", "Привет")], CancellationToken.None);
        Assert.Equal(new ChatResult("Привет!", true), reply);
    }

    [Theory]
    [InlineData(503, ChatReplies.Busy)]
    [InlineData(404, ChatReplies.Unavailable)]
    [InlineData(500, ChatReplies.Unavailable)]
    [InlineData(302, ChatReplies.Unavailable)]
    public async Task HttpFailureIsLocalAndNeverRetried(int code, string expected)
    {
        using var fixture = new ChatFixture();
        var stub = new ChatHttpStub((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)code)
            { Content = new StringContent("sensitive details") }));
        using var client = stub.Connect(fixture.Options);
        Assert.Equal(new ChatResult(expected), await client.GenerateAsync([], CancellationToken.None));
        Assert.Equal(1, stub.Calls);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("{}")]
    [InlineData("""{"error":"private data"}""")]
    [InlineData("""{"done":false,"done_reason":"stop","message":{"role":"assistant","content":"часть"}}""")]
    [InlineData("""{"done":true,"done_reason":"length","message":{"role":"assistant","content":"обрыв"}}""")]
    [InlineData("""{"done":true,"done_reason":"stop","message":{"role":"user","content":"текст"}}""")]
    [InlineData("""{"done":true,"done_reason":"stop","message":{"role":"assistant","content":"  "}}""")]
    [InlineData("""{"done":true,"done_reason":"stop","message":{"role":"assistant","content":"<think>секрет"}}""")]
    public async Task RejectsUnusableResponses(string json)
    {
        using var fixture = new ChatFixture();
        using var client = new ChatHttpStub((_, _) => Task.FromResult(new HttpResponseMessage
            { Content = new StringContent(json) })).Connect(fixture.Options);
        Assert.Equal(new ChatResult(ChatReplies.Invalid), await client.GenerateAsync([], CancellationToken.None));
    }

    [Fact]
    public async Task TimeoutIsDifferentFromHostShutdown()
    {
        using var fixture = new ChatFixture();
        using var client = new ChatHttpStub((_, _) => throw new TaskCanceledException()).Connect(fixture.Options);
        Assert.Equal(new ChatResult(ChatReplies.Timeout), await client.GenerateAsync([], CancellationToken.None));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GenerateAsync([], stop.Token));
    }

    [Fact]
    public async Task ResponseSizeIsBounded()
    {
        using var fixture = new ChatFixture();
        using var client = new ChatHttpStub((_, _) =>
            Task.FromResult(ChatHttpStub.Answer(new string('x', 150000)))).Connect(fixture.Options);
        Assert.False((await client.GenerateAsync([], CancellationToken.None)).Generated);
        using var http = OllamaClient.CreateHttpClient();
        Assert.Equal(128 * 1024, http.MaxResponseContentBufferSize);
    }
}
