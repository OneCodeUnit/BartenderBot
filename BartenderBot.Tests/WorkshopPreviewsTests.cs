using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace BartenderBot.Tests;

public class WorkshopPreviewsTests
{
    private const string Link = "https://steamcommunity.com/sharedfiles/filedetails/?id=";

    [Fact]
    public void ExtractsDistinctNumericIdsFromMessage()
    {
        var message = $"мод <{Link}2914375951&tscn=1794224098> [копия]({Link}2914375951) {Link}42.";
        Assert.Equal(new ulong[] { 2914375951, 42 }, WorkshopPreviews.FindIds(message));
    }

    [Theory]
    [InlineData("обычное сообщение")]
    [InlineData(Link + "../123")]
    [InlineData(Link + "123%2F456")]
    [InlineData(Link + "0")]
    [InlineData(Link + "123abc")]
    [InlineData(Link + "18446744073709551616")]
    [InlineData("https://example.org/?next=" + Link + "123")]
    public void IgnoresUnrelatedOrInvalidLinks(string message) =>
        Assert.Empty(WorkshopPreviews.FindIds(message));

    private sealed class SteamStub(string url) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public static readonly byte[] Image = "GIF89a-example-data"u8.ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("api.steampowered.com", request.RequestUri!.Host);
                Assert.Equal("itemcount=1&publishedfileids%5B0%5D=42", await request.Content!.ReadAsStringAsync(token));
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { response = new
                    {
                        publishedfiledetails = new[] { new { result = 1, preview_url = url } }
                    } })
                };
            }
            Assert.Equal(url, request.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(Image) };
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CleansUpTempFileAfterReply(bool fail)
    {
        using var service = new WorkshopPreviews(new HttpClient(new SteamStub("https://images.steamusercontent.com/ugc/example")));
        string? path = null;
        async Task Send(string name, Stream stream)
        {
            Assert.Equal("workshop-42.gif", name);
            path = Assert.IsType<FileStream>(stream).Name;
            Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), Path.GetDirectoryName(path));
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            Assert.Equal(SteamStub.Image, copy.ToArray());
            if (fail) throw new IOException();
        }
        if (fail)
            await Assert.ThrowsAsync<IOException>(() => service.SendAsync(42, Send, TestContext.Current.CancellationToken));
        else
            await service.SendAsync(42, Send, TestContext.Current.CancellationToken);
        Assert.NotNull(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task SkipsUntrustedPreviewHost()
    {
        var stub = new SteamStub("https://images.steamusercontent.com.example.org/preview");
        using var service = new WorkshopPreviews(new HttpClient(stub));
        await service.SendAsync(42, (_, _) => throw new InvalidOperationException(), TestContext.Current.CancellationToken);
        Assert.Equal(1, stub.Requests);
    }
}
