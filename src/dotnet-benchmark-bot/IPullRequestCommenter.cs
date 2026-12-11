using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotnetBenchmarkBot;

/// <summary>
/// Identifies a pull request on a GitHub repository.
/// </summary>
public sealed record PullRequestRef
{
    /// <summary>
    /// Creates a validated reference to a pull request.
    /// </summary>
    /// <param name="owner">Repository owner (user or organization). Must be non-empty, must not contain <c>/</c>, and must not be <c>.</c> or <c>..</c>.</param>
    /// <param name="repository">Repository name. Must be non-empty, must not contain <c>/</c>, and must not be <c>.</c> or <c>..</c>.</param>
    /// <param name="number">Pull request number. Must be at least 1.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> or <paramref name="repository"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="owner"/> or <paramref name="repository"/> is empty, whitespace, contains <c>/</c>, or is <c>.</c> or <c>..</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> is less than 1.</exception>
    public PullRequestRef(string owner, string repository, int number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);

        if (owner.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException("Owner must not contain '/'.", nameof(owner));
        }

        if (owner is "." or "..")
        {
            throw new ArgumentException("Owner must not be '.' or '..'.", nameof(owner));
        }

        if (repository.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException("Repository must not contain '/'.", nameof(repository));
        }

        if (repository is "." or "..")
        {
            throw new ArgumentException("Repository must not be '.' or '..'.", nameof(repository));
        }

        Owner = owner;
        Repository = repository;
        Number = number;
    }

    /// <summary>
    /// Repository owner (user or organization).
    /// </summary>
    public string Owner { get; init; }

    /// <summary>
    /// Repository name.
    /// </summary>
    public string Repository { get; init; }

    /// <summary>
    /// Pull request number.
    /// </summary>
    public int Number { get; init; }
}

/// <summary>
/// Posts or updates a benchmark comparison comment on a pull request.
/// </summary>
public interface IPullRequestCommenter
{
    /// <summary>
    /// Creates a comment, or updates the existing bot comment when one containing <paramref name="marker"/> is found.
    /// </summary>
    /// <param name="pullRequest">Target pull request.</param>
    /// <param name="body">Markdown body produced by <see cref="IComparisonReportFormatter"/>.</param>
    /// <param name="marker">Hidden marker used to locate a previous comment from this bot.</param>
    /// <param name="cancellationToken">Token to cancel the request.</param>
    /// <returns>The URL of the created or updated comment.</returns>
    Task<Uri> UpsertCommentAsync(PullRequestRef pullRequest, string body, string marker, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IPullRequestCommenter"/> backed by the GitHub REST API (issues comments endpoint).
/// </summary>
public sealed class GitHubPullRequestCommenter : IPullRequestCommenter
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan s_maxRetryAfter = TimeSpan.FromSeconds(60);
    private static readonly Func<TimeSpan, CancellationToken, Task> s_defaultDelay = (delay, cancellationToken) => Task.Delay(delay, cancellationToken);

    private const int MaxAttempts = 3;
    private const int MaxErrorMessageLength = 500;

    private readonly HttpClient _httpClient;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = s_defaultDelay;

    /// <summary>
    /// Creates a commenter that authenticates with a GitHub token (typically <c>GITHUB_TOKEN</c>).
    /// </summary>
    /// <param name="httpClient">Client used for API calls. Base address defaults to <c>https://api.github.com</c> when unset.</param>
    /// <param name="token">Personal access token or Actions token with <c>pull-requests: write</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="httpClient"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="token"/> is <see langword="null"/>, empty, or whitespace.</exception>
    public GitHubPullRequestCommenter(HttpClient httpClient, string token)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        _httpClient = httpClient;
        _httpClient.BaseAddress ??= new Uri("https://api.github.com/");

        var headers = _httpClient.DefaultRequestHeaders;
        if (!headers.Contains("Accept"))
        {
            headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        }

        if (!headers.Contains("X-GitHub-Api-Version"))
        {
            headers.Add("X-GitHub-Api-Version", "2022-11-28");
        }

        if (!headers.Contains("User-Agent"))
        {
            var version = typeof(GitHubPullRequestCommenter).Assembly.GetName().Version?.ToString() ?? "0.0.0";
            headers.UserAgent.Add(new ProductInfoHeaderValue("dotnet-benchmark-bot", version));
        }

        if (headers.Authorization is null)
        {
            headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    /// <summary>
    /// Creates a commenter whose retry backoff is performed by <paramref name="delay"/> instead of <see cref="Task.Delay(TimeSpan, CancellationToken)"/>.
    /// </summary>
    /// <param name="httpClient">Client used for API calls. See the public constructor.</param>
    /// <param name="token">Personal access token or Actions token. See the public constructor.</param>
    /// <param name="delay">Waits for the given backoff before a retry. Receives the caller's cancellation token.</param>
    internal GitHubPullRequestCommenter(HttpClient httpClient, string token, Func<TimeSpan, CancellationToken, Task> delay)
        : this(httpClient, token)
    {
        ArgumentNullException.ThrowIfNull(delay);

        _delay = delay;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="pullRequest"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="body"/> or <paramref name="marker"/> is <see langword="null"/>, empty, or whitespace.</exception>
    public Task<Uri> UpsertCommentAsync(PullRequestRef pullRequest, string body, string marker, CancellationToken cancellationToken = default)
    {
        // Validate synchronously so bad arguments throw at the call site rather than inside the returned task.
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        ArgumentException.ThrowIfNullOrWhiteSpace(marker);

        return UpsertCoreAsync(pullRequest, body, marker, cancellationToken);
    }

    private async Task<Uri> UpsertCoreAsync(PullRequestRef pullRequest, string body, string marker, CancellationToken cancellationToken)
    {
        // Keep the marker in the body so the next run can find this comment again.
        var payloadBody = body.Contains(marker, StringComparison.Ordinal) ? body : marker + "\n" + body;

        var existing = await FindExistingCommentAsync(pullRequest, marker, cancellationToken);
        var comment = existing is null
            ? await SendAsync<IssueComment>(HttpMethod.Post, $"{RepositoryPath(pullRequest)}/issues/{pullRequest.Number}/comments", payloadBody, cancellationToken)
            : await SendAsync<IssueComment>(HttpMethod.Patch, $"{RepositoryPath(pullRequest)}/issues/comments/{existing.Id}", payloadBody, cancellationToken);

        return new Uri(comment.HtmlUrl);
    }

    /// <summary>
    /// Builds the <c>repos/{owner}/{repository}</c> request path with both segments percent-encoded,
    /// so characters such as <c>?</c>, <c>#</c> or <c>%</c> cannot change the endpoint or query string.
    /// </summary>
    private static string RepositoryPath(PullRequestRef pullRequest) =>
        $"repos/{Uri.EscapeDataString(pullRequest.Owner)}/{Uri.EscapeDataString(pullRequest.Repository)}";

    private async Task<IssueComment?> FindExistingCommentAsync(PullRequestRef pullRequest, string marker, CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var commentsUrl = $"{RepositoryPath(pullRequest)}/issues/{pullRequest.Number}/comments";

        for (var page = 1; ; page++)
        {
            var comments = await SendAsync<List<IssueComment>>(HttpMethod.Get, $"{commentsUrl}?per_page={pageSize}&page={page}", null, cancellationToken);

            var match = comments.FirstOrDefault(c => (c.Body ?? string.Empty).Contains(marker, StringComparison.Ordinal));
            if (match is not null)
            {
                return match;
            }

            if (comments.Count < pageSize)
            {
                return null;
            }
        }
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, string? body, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            // A sent request cannot be reused, so every attempt builds a new request and content.
            using var request = new HttpRequestMessage(method, url);
            if (body is not null)
            {
                request.Content = JsonContent.Create(new { body }, options: s_json);
            }

            using var response = await SendOnceAsync(method, url, request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return await ReadResultAsync<T>(method, url, response, cancellationToken);
            }

            if (attempt < MaxAttempts && IsRetryable(response))
            {
                await _delay(RetryDelay(response, attempt), cancellationToken);
                continue;
            }

            throw await CreateFailureAsync(method, url, response, cancellationToken);
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string url, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw WrapFailure(method, url, ex);
        }
    }

    private async Task<T> ReadResultAsync<T>(HttpMethod method, string url, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var result = await response.Content.ReadFromJsonAsync<T>(s_json, cancellationToken);
            return result ?? throw new InvalidOperationException($"GitHub API returned an empty body for {method} {url}.");
        }
        catch (HttpRequestException ex)
        {
            throw WrapFailure(method, url, ex);
        }
    }

    /// <summary>
    /// Returns true for 429 and 5xx, and for 403 when the response says it is a rate limit (Retry-After or <c>x-ratelimit-remaining: 0</c>).
    /// </summary>
    private static bool IsRetryable(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
        {
            return true;
        }

        return response.StatusCode == HttpStatusCode.Forbidden
            && (response.Headers.RetryAfter is not null || IsRateLimitExhausted(response));
    }

    private static bool IsRateLimitExhausted(HttpResponseMessage response) =>
        response.Headers.TryGetValues("x-ratelimit-remaining", out var values) && values.Any(v => v.Trim() == "0");

    /// <summary>
    /// Honours <c>Retry-After</c> (seconds or HTTP date), capped at 60 seconds. Without it, backs off 1 s, then 2 s.
    /// </summary>
    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
        {
            return TimeSpan.FromSeconds(1 << (attempt - 1));
        }

        var wait = retryAfter.Delta ?? (retryAfter.Date - DateTimeOffset.UtcNow) ?? TimeSpan.Zero;
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait > s_maxRetryAfter ? s_maxRetryAfter : wait;
    }

    private static async Task<HttpRequestException> CreateFailureAsync(HttpMethod method, string url, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var gitHubMessage = await ReadGitHubMessageAsync(response, cancellationToken);
        var detail = gitHubMessage is null ? "." : $": {gitHubMessage}";

        return new HttpRequestException($"GitHub API request {method} {url} failed with status {(int)response.StatusCode}{detail}", null, response.StatusCode);
    }

    /// <summary>
    /// Reads the <c>message</c> field of GitHub's JSON error body, truncated to 500 characters. Returns null for any other body.
    /// </summary>
    private static async Task<string?> ReadGitHubMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("message", out var element)
                && element.ValueKind == JsonValueKind.String)
            {
                var message = element.GetString()?.Trim();
                if (!string.IsNullOrEmpty(message))
                {
                    return message.Length > MaxErrorMessageLength ? message[..MaxErrorMessageLength] : message;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON (for example an HTML page from a proxy); the status code alone is reported.
        }

        return null;
    }

    private static HttpRequestException WrapFailure(HttpMethod method, string url, HttpRequestException ex) =>
        new($"GitHub API request {method} {url} failed with status {(int?)ex.StatusCode}: {ex.Message}", ex, ex.StatusCode);

    private sealed record IssueComment(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("body")] string Body,
        [property: JsonPropertyName("html_url")] string HtmlUrl);
}
