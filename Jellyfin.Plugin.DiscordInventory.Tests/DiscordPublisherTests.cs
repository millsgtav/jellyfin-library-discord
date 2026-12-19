using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.DiscordInventory.Tests;

public sealed class DiscordPublisherTests : IDisposable
{
    private const string Webhook = "https://discord.com/api/webhooks/123/test-token";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "discord-inventory-tests-" + Guid.NewGuid());
    private static readonly IProgress<double> Progress = new InlineProgress();

    [Fact]
    public async Task ReusesPostsAfterRestartAndDeletesSurplus()
    {
        var handler = new FakeHandler((request, index) => index switch
        {
            0 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            1 => Json(HttpStatusCode.OK, """{"id":"102"}"""),
            2 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            3 => new(HttpStatusCode.NoContent),
            _ => throw new InvalidOperationException("Unexpected request.")
        });
        using var http = new HttpClient(handler);
        await new DiscordPublisher(http, Webhook, _directory).PublishAsync(["one", "two"], Progress, default);
        await new DiscordPublisher(http, Webhook, _directory).PublishAsync(["new one"], Progress, default);
        Assert.Equal(["POST", "POST", "PATCH", "DELETE"], handler.Requests.Select(request => request.Method));
        Assert.EndsWith("/messages/102", handler.Requests[^1].Path);
        var ids = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_directory, "*.json"))));
        Assert.NotNull(ids);
        Assert.Equal(["101"], ids);
    }

    [Fact]
    public async Task ManuallyDeletedPostIsRecreatedButMissingWebhookFails()
    {
        var handler = new FakeHandler((_, index) => index switch
        {
            0 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            1 => Json(HttpStatusCode.NotFound, """{"code":10008}"""),
            2 => Json(HttpStatusCode.OK, """{"id":"102"}"""),
            _ => Json(HttpStatusCode.NotFound, """{"code":10015}""")
        });
        using var http = new HttpClient(handler);
        var publisher = new DiscordPublisher(http, Webhook, _directory);
        await publisher.PublishAsync(["one"], Progress, default);
        await publisher.PublishAsync(["two"], Progress, default);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(["three"], Progress, default));
        Assert.Contains("404", error.Message);
        Assert.Equal(["POST", "PATCH", "POST", "PATCH"], handler.Requests.Select(request => request.Method));
    }

    [Fact]
    public async Task SavesAcceptedIdsBeforeLaterFailureAndDoesNotDuplicateOnRetry()
    {
        var handler = new FakeHandler((_, index) => index switch
        {
            0 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            1 => new(HttpStatusCode.InternalServerError),
            2 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            _ => Json(HttpStatusCode.OK, """{"id":"102"}""")
        });
        using var http = new HttpClient(handler);
        var publisher = new DiscordPublisher(http, Webhook, _directory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(["one", "two"], Progress, default));
        await new DiscordPublisher(http, Webhook, _directory).PublishAsync(["one", "two"], Progress, default);
        Assert.Equal(["POST", "POST", "PATCH", "POST"], handler.Requests.Select(request => request.Method));
    }

    [Fact]
    public async Task RespectsRateLimitAndDisablesAllMentions()
    {
        var handler = new FakeHandler((_, index) => index == 0
            ? Json((HttpStatusCode)429, """{"retry_after":0}""")
            : Json(HttpStatusCode.OK, """{"id":"101"}"""));
        using var http = new HttpClient(handler);
        await new DiscordPublisher(http, Webhook, _directory).PublishAsync(["@everyone"], Progress, default);
        Assert.Equal(2, handler.Requests.Count);
        using var body = JsonDocument.Parse(handler.Requests[^1].Body!);
        Assert.Empty(body.RootElement.GetProperty("allowed_mentions").GetProperty("parse").EnumerateArray());
        Assert.EndsWith("?wait=true", handler.Requests[^1].Path);
    }

    [Fact]
    public async Task CorruptStateFailsInsteadOfCreatingDuplicatePosts()
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, """{"id":"101"}"""));
        using var http = new HttpClient(handler);
        var publisher = new DiscordPublisher(http, Webhook, _directory);
        await publisher.PublishAsync(["one"], Progress, default);
        await File.WriteAllTextAsync(Assert.Single(Directory.GetFiles(_directory, "*.json")), "null");
        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(["one"], Progress, default));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("http://discord.com/api/webhooks/123/token")]
    [InlineData("https://example.com/api/webhooks/123/token")]
    [InlineData("https://discord.com/api/webhooks/123/token?redirect=1")]
    [InlineData("https://discord.com/api/webhooks/123/token\n")]
    public void RejectsNonDiscordOrMalformedWebhooks(string url) =>
        Assert.Throws<InvalidOperationException>(() => DiscordWebhookClient.ValidateUrl(url));

    [Fact]
    public async Task TransportErrorDoesNotLeakCredentialOrRetryAmbiguousPost()
    {
        var handler = new FakeHandler((_, _) => throw new HttpRequestException(Webhook));
        using var http = new HttpClient(handler);
        var client = new DiscordWebhookClient(http, Webhook);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.CreateAsync("one", default));
        Assert.DoesNotContain("test-token", error.ToString());
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task CancelsWithoutSendingAndRejectsOversizeInventoryBeforeSending()
    {
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, """{"id":"101"}"""));
        using var http = new HttpClient(handler);
        var publisher = new DiscordPublisher(http, Webhook, _directory);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            publisher.PublishAsync(["one"], Progress, cancellation.Token));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            publisher.PublishAsync([new string('x', 2001)], Progress, default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task MissingSurplusMessageIsRemovedFromState()
    {
        var handler = new FakeHandler((_, index) => index switch
        {
            0 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            1 => Json(HttpStatusCode.OK, """{"id":"102"}"""),
            2 => Json(HttpStatusCode.OK, """{"id":"101"}"""),
            _ => Json(HttpStatusCode.NotFound, """{"code":10008}""")
        });
        using var http = new HttpClient(handler);
        var publisher = new DiscordPublisher(http, Webhook, _directory);
        await publisher.PublishAsync(["one", "two"], Progress, default);
        await publisher.PublishAsync(["one"], Progress, default);
        Assert.Equal("""["101"]""", await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_directory, "*.json"))));
    }

    [Fact]
    public async Task ExcessiveRateLimitFailsWithoutRetrying()
    {
        var handler = new FakeHandler((_, _) => Json((HttpStatusCode)429, """{"retry_after":3600}"""));
        using var http = new HttpClient(handler);
        var client = new DiscordWebhookClient(http, Webhook);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.CreateAsync("one", default));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ChangingWebhookDoesNotEditOrDeleteOtherWebhooksPosts()
    {
        var handler = new FakeHandler((_, index) => Json(HttpStatusCode.OK, index == 0 ? """{"id":"101"}""" : """{"id":"102"}"""));
        using var http = new HttpClient(handler);
        await new DiscordPublisher(http, Webhook, _directory).PublishAsync(["one"], Progress, default);
        await new DiscordPublisher(http, "https://discord.com/api/webhooks/456/another-token", _directory)
            .PublishAsync(["two"], Progress, default);
        Assert.All(handler.Requests, request => Assert.Equal("POST", request.Method));
        Assert.Equal(2, Directory.GetFiles(_directory, "*.json").Length);
    }

    [Fact]
    public async Task PostIdIsSavedEvenWhenCancellationArrivesAfterAcceptance()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeHandler((_, _) => Json(HttpStatusCode.OK, """{"id":"101"}"""));
        using var http = new HttpClient(handler);
        var progress = new CallbackProgress(_ => cancellation.Cancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DiscordPublisher(http, Webhook, _directory).PublishAsync(["one", "two"], progress, cancellation.Token));
        Assert.Single(handler.Requests);
        Assert.Equal("""["101"]""", await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(_directory, "*.json"))));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class InlineProgress : IProgress<double>
    {
        public void Report(double value) { }
    }

    private sealed class CallbackProgress(Action<double> callback) : IProgress<double>
    {
        public void Report(double value) => callback(value);
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index = Requests.Count;
            Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery,
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return respond(request, index);
        }
    }
}
