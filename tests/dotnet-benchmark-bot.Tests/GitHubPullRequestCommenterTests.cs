using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DotnetBenchmarkBot.Tests;

public class GitHubPullRequestCommenterTests
{
    private const string Marker = "<!-- m -->";

    [Fact]
    public async Task UpsertCommentAsync_NoExistingComments_PostsNewComment()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":99,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-99"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");
        const string markdown = Marker + "\n## Benchmarks\n";

        var uri = await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), markdown, Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Equal("/repos/o/r/issues/7/comments", handler.Requests[1].Path);
        Assert.Equal(markdown, ReadBodyProperty(handler.Requests[1].Body));
        Assert.Equal(new Uri("https://github.com/o/r/pull/7#issuecomment-99"), uri);
    }

    [Fact]
    public async Task UpsertCommentAsync_ExistingCommentWithMarker_PatchesThatComment()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """[{"id":11,"body":"<!-- m -->old","html_url":"https://github.com/o/r/pull/7#issuecomment-11"}]"""));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """{"id":11,"body":"<!-- m -->new","html_url":"https://github.com/o/r/pull/7#issuecomment-11"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");
        const string markdown = Marker + "\nnew results";

        var uri = await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), markdown, Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Patch, handler.Requests[1].Method);
        Assert.Equal("/repos/o/r/issues/comments/11", handler.Requests[1].Path);
        Assert.Equal(markdown, ReadBodyProperty(handler.Requests[1].Body));
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Post);
        Assert.Equal(new Uri("https://github.com/o/r/pull/7#issuecomment-11"), uri);
    }

    [Fact]
    public async Task UpsertCommentAsync_ExistingCommentsWithoutMarker_PostsNewComment()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """
            [
              {"id":5,"body":"looks good to me","html_url":"https://github.com/o/r/pull/7#issuecomment-5"},
              {"id":6,"body":null,"html_url":"https://github.com/o/r/pull/7#issuecomment-6"}
            ]
            """));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":12,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-12"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        var uri = await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Equal("/repos/o/r/issues/7/comments", handler.Requests[1].Path);
        Assert.DoesNotContain(handler.Requests, r => r.Method == HttpMethod.Patch);
        Assert.Equal(new Uri("https://github.com/o/r/pull/7#issuecomment-12"), uri);
    }

    [Fact]
    public async Task UpsertCommentAsync_SetsAuthorizationAcceptAndUserAgentHeaders()
    {
        var handler = new StubHandler();
        HttpRequestHeaders? captured = null;
        handler.Enqueue(req =>
        {
            captured = req.Headers;
            return JsonResponse(HttpStatusCode.OK, "[]");
        });
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":1,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-1"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.NotNull(captured);
        Assert.NotNull(captured.Authorization);
        Assert.Equal("Bearer", captured.Authorization.Scheme);
        Assert.Equal("tok", captured.Authorization.Parameter);
        Assert.Contains(captured.Accept, h => h.MediaType == "application/vnd.github+json");
        Assert.Contains("dotnet-benchmark-bot", captured.UserAgent.ToString());
    }

    [Fact]
    public async Task UpsertCommentAsync_ForbiddenOnList_ThrowsHttpRequestException()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Forbidden, """{"message":"Resource not accessible by integration"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker));

        Assert.Contains("403", ex.Message);
        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
    }

    [Fact]
    public async Task UpsertCommentAsync_BodyWithoutMarker_PostsBodyContainingMarker()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":2,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-2"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), "## Results", Marker);

        var posted = ReadBodyProperty(handler.Requests[1].Body);
        Assert.Equal(Marker + "\n## Results", posted);
        Assert.Contains(Marker, posted);
    }

    [Fact]
    public async Task UpsertCommentAsync_BaseAddressUnset_DefaultsToGitHubApi()
    {
        var handler = new StubHandler();
        Uri? requested = null;
        handler.Enqueue(req =>
        {
            requested = req.RequestUri;
            return JsonResponse(HttpStatusCode.OK, "[]");
        });
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":3,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-3"}"""));
        using var httpClient = new HttpClient(handler);
        Assert.Null(httpClient.BaseAddress);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        Assert.Equal(new Uri("https://api.github.com/"), httpClient.BaseAddress);

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.NotNull(requested);
        Assert.Equal("https", requested.Scheme);
        Assert.Equal("api.github.com", requested.Host);
        Assert.StartsWith("/repos/o/r/issues/7/comments", requested.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpsertCommentAsync_OwnerWithQueryAndFragmentChars_EscapesOwnerInPath()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":4,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-4"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("a?per_page=1#x", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("/repos/a%3Fper_page%3D1%23x/r/issues/7/comments?per_page=100&page=1", handler.Requests[0].Path);
        Assert.Equal("/repos/a%3Fper_page%3D1%23x/r/issues/7/comments", handler.Requests[1].Path);
    }

    [Fact]
    public async Task UpsertCommentAsync_RepositoryWithQueryChars_EscapesRepositoryAndStaysUnderRepos()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """[{"id":11,"body":"<!-- m -->old","html_url":"https://github.com/o/r/pull/7#issuecomment-11"}]"""));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """{"id":11,"body":"<!-- m -->new","html_url":"https://github.com/o/r/pull/7#issuecomment-11"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "repo?per_page=1", 7), Marker + "\nbody", Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("/repos/o/repo%3Fper_page%3D1/issues/7/comments?per_page=100&page=1", handler.Requests[0].Path);
        Assert.Equal("/repos/o/repo%3Fper_page%3D1/issues/comments/11", handler.Requests[1].Path);
        Assert.All(handler.Requests, r => Assert.StartsWith("/repos/", r.Path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpsertCommentAsync_MarkerOnSecondPage_PatchesCommentFromSecondPage()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, CommentsPage(100, firstId: 1000)));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[" + CommentJson(2001, Marker + "old") + "]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """{"id":2001,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-2001"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("/repos/o/r/issues/7/comments?per_page=100&page=1", handler.Requests[0].Path);
        Assert.Equal("/repos/o/r/issues/7/comments?per_page=100&page=2", handler.Requests[1].Path);
        Assert.Equal(HttpMethod.Patch, handler.Requests[2].Method);
        Assert.Equal("/repos/o/r/issues/comments/2001", handler.Requests[2].Path);
    }

    [Fact]
    public async Task UpsertCommentAsync_FullFirstPageAndEmptySecondPage_PostsNewComment()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, CommentsPage(100, firstId: 1000)));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":3001,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-3001"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("/repos/o/r/issues/7/comments?per_page=100&page=1", handler.Requests[0].Path);
        Assert.Equal("/repos/o/r/issues/7/comments?per_page=100&page=2", handler.Requests[1].Path);
        Assert.Equal(HttpMethod.Post, handler.Requests[2].Method);
        Assert.Equal("/repos/o/r/issues/7/comments", handler.Requests[2].Path);
    }

    [Fact]
    public async Task UpsertCommentAsync_PartialFirstPage_DoesNotRequestSecondPage()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, CommentsPage(99, firstId: 1000)));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":3002,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-3002"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("/repos/o/r/issues/7/comments?per_page=100&page=1", handler.Requests[0].Path);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.DoesNotContain(handler.Requests, r => r.Path.Contains("page=2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpsertCommentAsync_CommentWithNullBody_IsSkippedAndMarkerCommentStillPatched()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """
            [
              {"id":21,"body":null,"html_url":"https://github.com/o/r/pull/7#issuecomment-21"},
              {"id":22,"body":"<!-- m -->old","html_url":"https://github.com/o/r/pull/7#issuecomment-22"}
            ]
            """));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """{"id":22,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-22"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        var uri = await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Patch, handler.Requests[1].Method);
        Assert.Equal("/repos/o/r/issues/comments/22", handler.Requests[1].Path);
        Assert.Equal(new Uri("https://github.com/o/r/pull/7#issuecomment-22"), uri);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpsertCommentAsync_WritePayload_IsSingleBodyPropertyWithMarkerOnce(bool existingComment)
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, existingComment ? "[" + CommentJson(31, Marker + "old") + "]" : "[]"));
        handler.Enqueue(_ => JsonResponse(existingComment ? HttpStatusCode.OK : HttpStatusCode.Created, """{"id":31,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-31"}"""));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");
        var markdown = Marker + "\n## Results";

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), markdown, Marker);

        var write = handler.Requests[1];
        Assert.Equal(existingComment ? HttpMethod.Patch : HttpMethod.Post, write.Method);
        var payload = ReadOnlyBodyPayload(write.Body);
        Assert.Equal(markdown, payload);
        Assert.Equal(1, payload.Split(Marker, StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public async Task UpsertCommentAsync_ResponseWithoutBody_ThrowsInvalidOperationException()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "null"));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker));

        Assert.Contains("empty body", ex.Message, StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UpsertCommentAsync_PreCancelledToken_ThrowsBeforeSendingRequest()
    {
        var handler = new StubHandler();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker, cts.Token));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task UpsertCommentAsync_SharedClientAlreadyHasAuthorization_KeepsExistingAuthorization()
    {
        // Current behaviour: the constructor only sets Authorization when the shared client has none, so the token argument is ignored here.
        var handler = new StubHandler();
        HttpRequestHeaders? captured = null;
        handler.Enqueue(req =>
        {
            captured = req.Headers;
            return JsonResponse(HttpStatusCode.OK, "[]");
        });
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":5,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-5"}"""));
        using var httpClient = new HttpClient(handler);
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", "existing");
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok");

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.NotNull(captured);
        Assert.NotNull(captured.Authorization);
        Assert.Equal("Basic", captured.Authorization.Scheme);
        Assert.Equal("existing", captured.Authorization.Parameter);
    }

    [Fact]
    public async Task UpsertCommentAsync_ServiceUnavailableThenOk_RetriesAndSucceeds()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.ServiceUnavailable, """{"message":"Service Unavailable"}"""));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":41,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-41"}"""));
        var delays = new List<TimeSpan>();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(delays));

        var uri = await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.Equal(HttpMethod.Post, handler.Requests[2].Method);
        Assert.Equal(new Uri("https://github.com/o/r/pull/7#issuecomment-41"), uri);
        Assert.Equal(new[] { TimeSpan.FromSeconds(1) }, delays);
    }

    [Fact]
    public async Task UpsertCommentAsync_TooManyRequestsWithRetryAfter_HonoursRetryAfter()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => ResponseWithRetryAfter(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(7)));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":42,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-42"}"""));
        var delays = new List<TimeSpan>();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(delays));

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(7) }, delays);
    }

    [Fact]
    public async Task UpsertCommentAsync_RetryAfterLongerThanCap_DelayIsCappedAt60Seconds()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => ResponseWithRetryAfter(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(1)));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":43,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-43"}"""));
        var delays = new List<TimeSpan>();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(delays));

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(new[] { TimeSpan.FromSeconds(60) }, delays);
    }

    [Fact]
    public async Task UpsertCommentAsync_PlainForbidden_IsNotRetriedAndIncludesGitHubMessage()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Forbidden, """{"message":"Resource not accessible by integration"}"""));
        var delays = new List<TimeSpan>();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(delays));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker));

        Assert.Single(handler.Requests);
        Assert.Empty(delays);
        Assert.Contains("403", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Resource not accessible by integration", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("tok", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpsertCommentAsync_ForbiddenRateLimitExhausted_IsRetried()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ =>
        {
            var response = JsonResponse(HttpStatusCode.Forbidden, """{"message":"API rate limit exceeded"}""");
            response.Headers.Add("x-ratelimit-remaining", "0");
            return response;
        });
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, "[]"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.Created, """{"id":44,"body":"x","html_url":"https://github.com/o/r/pull/7#issuecomment-44"}"""));
        var delays = new List<TimeSpan>();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(delays));

        await commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(1) }, delays);
    }

    [Fact]
    public async Task UpsertCommentAsync_ServerErrorOnEveryAttempt_ThrowsAfterThreeAttemptsWithExponentialBackoff()
    {
        var handler = new StubHandler();
        for (var i = 0; i < 3; i++)
        {
            handler.Enqueue(_ => JsonResponse(HttpStatusCode.BadGateway, "<html>bad gateway</html>"));
        }

        var delays = new List<TimeSpan>();
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(delays));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker));

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, delays);
        Assert.Equal(HttpStatusCode.BadGateway, ex.StatusCode);
        Assert.Contains("502", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("bad gateway", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpsertCommentAsync_LongGitHubMessage_IsTruncatedInException()
    {
        var handler = new StubHandler();
        var longMessage = new string('x', 1000);
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.UnprocessableEntity, $"{{\"message\":\"{longMessage}\"}}"));
        using var httpClient = new HttpClient(handler);
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", RecordDelay(new List<TimeSpan>()));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker));

        Assert.Contains(new string('x', 500), ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 501), ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpsertCommentAsync_CancelledDuringBackoff_ThrowsOperationCanceledException()
    {
        var handler = new StubHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.ServiceUnavailable, "{}"));
        using var cts = new CancellationTokenSource();
        using var httpClient = new HttpClient(handler);
        // The backoff is "in progress" when the caller cancels; the real Task.Delay then observes the token.
        Func<TimeSpan, CancellationToken, Task> cancelDuringDelay = (delay, cancellationToken) =>
        {
            cts.Cancel();
            return Task.Delay(delay, cancellationToken);
        };
        var commenter = new GitHubPullRequestCommenter(httpClient, "tok", cancelDuringDelay);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            commenter.UpsertCommentAsync(new PullRequestRef("o", "r", 7), Marker + "\nbody", Marker, cts.Token));

        Assert.Single(handler.Requests);
    }

    private static Func<TimeSpan, CancellationToken, Task> RecordDelay(List<TimeSpan> delays) =>
        (delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        };

    private static HttpResponseMessage ResponseWithRetryAfter(HttpStatusCode status, TimeSpan retryAfter)
    {
        var response = JsonResponse(status, """{"message":"slow down"}""");
        response.Headers.RetryAfter = new RetryConditionHeaderValue(retryAfter);
        return response;
    }

    private static string CommentJson(int id, string body) =>
        $"{{\"id\":{id},\"body\":\"{body}\",\"html_url\":\"https://github.com/o/r/pull/7#issuecomment-{id}\"}}";

    private static string CommentsPage(int count, int firstId) =>
        "[" + string.Join(",", Enumerable.Range(firstId, count).Select(id => CommentJson(id, "looks good to me"))) + "]";

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string? ReadBodyProperty(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("body").GetString();
    }

    private static string ReadOnlyBodyPayload(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(new[] { "body" }, doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        return doc.RootElement.GetProperty("body").GetString()!;
    }
}

/// <summary>
/// Records every request and answers each one from a queue of responders, so tests run without network access.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responders = new();

    /// <summary>
    /// Requests seen so far, in order: method, path plus query, and body text (empty when there is no body).
    /// </summary>
    public List<(HttpMethod Method, string Path, string Body)> Requests { get; } = new();

    /// <summary>
    /// Queues the responder used for the next request.
    /// </summary>
    /// <param name="responder">Builds the response for one request.</param>
    public void Enqueue(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responders.Enqueue(responder);

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Like a real transport, a cancelled token stops the request before it is recorded or answered.
        cancellationToken.ThrowIfCancellationRequested();

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.PathAndQuery, body));

        if (_responders.Count == 0)
        {
            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        }

        return _responders.Dequeue()(request);
    }
}
