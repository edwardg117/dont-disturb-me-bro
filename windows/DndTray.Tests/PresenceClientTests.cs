using System.Net;
using DndTray.Teams;

namespace DndTray.Tests;

public class PresenceClientTests
{
    [Fact]
    public void Ok_with_availability_is_read()
    {
        var r = PresenceClient.Parse(HttpStatusCode.OK, """{"id":"x","availability":"Busy","activity":"InACall"}""");
        Assert.Equal(new PresenceResult(PresenceOutcome.Ok, "Busy"), r);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("""{"activity":"Available"}""")]
    [InlineData("""{"availability":null}""")]
    [InlineData("""{"availability":42}""")]
    [InlineData("""["Busy"]""")]
    public void Ok_with_bad_body_is_error(string body)
    {
        Assert.Equal(PresenceOutcome.Error, PresenceClient.Parse(HttpStatusCode.OK, body).Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public void Http_failure_is_error(HttpStatusCode code)
    {
        Assert.Equal(PresenceOutcome.Error, PresenceClient.Parse(code, """{"availability":"Busy"}""").Outcome);
    }

    [Fact]
    public async Task Fetch_sends_bearer_token_to_me_presence()
    {
        HttpRequestMessage? seen = null;
        using var http = new HttpClient(new FakeHandler(req =>
        {
            seen = req;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"availability":"DoNotDisturb"}""") };
        }));

        var r = await PresenceClient.FetchAsync(http, "tok", CancellationToken.None);

        Assert.Equal(new PresenceResult(PresenceOutcome.Ok, "DoNotDisturb"), r);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/presence", seen!.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Get, seen.Method);
        Assert.Equal("Bearer", seen.Headers.Authorization!.Scheme);
        Assert.Equal("tok", seen.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task Fetch_network_failure_is_error()
    {
        using var http = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("no network")));
        var r = await PresenceClient.FetchAsync(http, "tok", CancellationToken.None);
        Assert.Equal(PresenceOutcome.Error, r.Outcome);
    }

    [Fact]
    public async Task Fetch_timeout_is_error()
    {
        using var http = new HttpClient(new HangingHandler()) { Timeout = TimeSpan.FromMilliseconds(50) };
        var r = await PresenceClient.FetchAsync(http, "tok", CancellationToken.None);
        Assert.Equal(PresenceOutcome.Error, r.Outcome);
    }

    [Fact]
    public async Task Fetch_cancelled_by_caller_throws()
    {
        using var http = new HttpClient(new HangingHandler());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PresenceClient.FetchAsync(http, "tok", cts.Token));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("id", "")]
    [InlineData("", "tenant")]
    [InlineData(" ", " ")]
    public async Task Empty_ids_are_not_configured(string clientId, string tenantId)
    {
        var client = new PresenceClient(clientId, tenantId);
        Assert.Equal(PresenceOutcome.NotConfigured, (await client.GetAsync(CancellationToken.None)).Outcome);
        Assert.False(await client.SignInInteractiveAsync());
    }

    [Fact]
    public async Task New_sign_in_cancels_an_abandoned_one_and_starts_fresh()
    {
        var client = new PresenceClient("", "");
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The first attempt stands for a browser sign-in the user walked away from: it waits until cancelled.
        var first = client.RunSignInAsync(async ct =>
        {
            firstStarted.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        });
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var secondRan = false;
        var second = await client.RunSignInAsync(_ => { secondRan = true; return Task.CompletedTask; })
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(secondRan);
        Assert.True(second);
        Assert.False(await first.WaitAsync(TimeSpan.FromSeconds(5))); // cancelled, reported as not signed in
    }

    [Fact]
    public async Task Sign_in_failure_returns_false()
    {
        var client = new PresenceClient("", "");
        Assert.False(await client.RunSignInAsync(_ => throw new InvalidOperationException("boom")));
        Assert.True(await client.RunSignInAsync(_ => Task.CompletedTask)); // and the next one still runs
    }

    [Fact]
    public void Settings_are_read_from_file()
    {
        var path = TempFile("""{ "ClientId": "c-id", "TenantId": "t-id", "Other": 1 }""");
        Assert.Equal(("c-id", "t-id"), PresenceClient.LoadIds(path));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "ClientId": 5 }""")]
    [InlineData("""[]""")]
    [InlineData("""{}""")]
    public void Bad_settings_give_empty_ids(string content)
    {
        Assert.Equal(("", ""), PresenceClient.LoadIds(TempFile(content)));
    }

    [Fact]
    public void Missing_settings_give_empty_ids()
    {
        Assert.Equal(("", ""), PresenceClient.LoadIds(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json")));
    }

    private static string TempFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, content);
        return path;
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        }
    }
}
