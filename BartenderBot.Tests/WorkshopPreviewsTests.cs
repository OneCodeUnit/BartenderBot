using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace BartenderBot.Tests;

public class WorkshopPreviewsTests
{
    private const string Link = "https://steamcommunity.com/sharedfiles/filedetails/?id=";

    [Fact]
    public void ExtractsNumericIdsInMessageOrder()
    {
        var message = $"мод <{Link}2914375951&tscn=1794224098> [копия]({Link}2914375951) {Link}42.";
        Assert.Equal(new ulong[] { 2914375951, 2914375951, 42 }, WorkshopPreviews.FindIds(message));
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

    private sealed class SteamStub(string url, byte[]? payload = null) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public List<string> Forms { get; } = [];
        public static readonly byte[] Image = "GIF89a-example-data"u8.ToArray();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("api.steampowered.com", request.RequestUri!.Host);
                Forms.Add(await request.Content!.ReadAsStringAsync(token));
                return new(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new { response = new
                    {
                        publishedfiledetails = Forms.Last().Split('&').Skip(1).Reverse().Select(field => new { publishedfileid = field.Split('=')[1], result = 1, preview_url = url })
                    } })
                };
            }
            Assert.Equal(url, request.RequestUri!.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(payload ?? Image) };
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CleansUpTempFileAfterReply(bool fail)
    {
        using var service = new WorkshopPreviews(new HttpClient(new SteamStub("https://images.steamusercontent.com/ugc/example")));
        string? path = null;
        async Task Send(IReadOnlyList<(string Name, Stream Stream)> files, string? notice)
        {
            var attachment = Assert.Single(files);
            var stream = attachment.Stream;
            Assert.Equal("workshop-1-42.gif", attachment.Name);
            path = Assert.IsType<FileStream>(stream).Name;
            Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), Path.GetDirectoryName(path));
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            Assert.Equal(SteamStub.Image, copy.ToArray());
            if (fail) throw new IOException();
        }
        if (fail)
            await Assert.ThrowsAsync<IOException>(() => service.SendAsync(Link + "42", Send, TestContext.Current.CancellationToken));
        else
            await service.SendAsync(Link + "42", Send, TestContext.Current.CancellationToken);
        Assert.NotNull(path);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task KeepsReplyWithinCombinedUploadBudget()
    {
        var image = new byte[9 * 1024 * 1024];
        SteamStub.Image.CopyTo(image, 0);
        var stub = new SteamStub("https://images.steamusercontent.com/ugc/example", image);
        using var service = new WorkshopPreviews(new HttpClient(stub));
        var sent = false;
        await service.SendAsync($"{Link}1 {Link}2 {Link}3", (files, notice) =>
        {
            Assert.Equal(2, files.Count);
            Assert.Contains("1", notice);
            sent = true;
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
        Assert.True(sent);
    }

    [Fact]
    public async Task SkipsUntrustedPreviewHost()
    {
        var stub = new SteamStub("https://images.steamusercontent.com.example.org/preview");
        using var service = new WorkshopPreviews(new HttpClient(stub));
        await service.SendAsync(Link + "42", (_, _) => throw new InvalidOperationException(), TestContext.Current.CancellationToken);
        Assert.Equal(1, stub.Requests);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task RepliesOnceWithFirstTenPreviewsInOrder(int links)
    {
        var stub = new SteamStub("https://images.steamusercontent.com/ugc/example");
        using var service = new WorkshopPreviews(new HttpClient(stub));
        var ids = Enumerable.Range(1, links).Reverse().ToArray();
        var expected = ids.Take(10).ToArray();
        var replies = 0;
        await service.SendAsync(string.Join(" ", ids.Select(id => Link + id)), (files, notice) =>
        {
            replies++;
            Assert.Equal(expected.Select((id, i) => $"workshop-{i + 1}-{id}.gif"), files.Select(f => f.Name));
            Assert.All(files, file => Assert.True(file.Stream.CanRead));
            Assert.Equal(links > 10 ? "Показаны только первые 10 превью." : null, notice);
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);
        Assert.Equal(1, replies);
        Assert.Equal($"itemcount={expected.Length}&" + string.Join("&", expected.Select((id, i) => $"publishedfileids%5B{i}%5D={id}")), Assert.Single(stub.Forms));
    }
}
