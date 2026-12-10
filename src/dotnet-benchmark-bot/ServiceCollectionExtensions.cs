using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace DotnetBenchmarkBot;

/// <summary>
/// Extension methods that register the benchmark bot services with a dependency injection container.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the benchmark bot pipeline, its default stage implementations and <see cref="BenchmarkBotOptions"/>.
    /// </summary>
    /// <param name="services">The service collection to add the registrations to.</param>
    /// <param name="configure">Optional callback that customizes <see cref="BenchmarkBotOptions"/>. It is applied once, when the options are first resolved through <c>IOptions&lt;BenchmarkBotOptions&gt;</c>, not at registration.</param>
    /// <returns>The same <paramref name="services"/> instance, so calls can be chained.</returns>
    /// <remarks>
    /// The parser, detector and formatter are registered with <c>TryAdd</c>, so an earlier registration wins.
    /// The <see cref="BenchmarkPipeline"/> is built on first resolution. It uses an <see cref="IPullRequestCommenter"/> registered in the container when there is one;
    /// otherwise it creates a GitHub commenter only if <see cref="BenchmarkBotOptions.GitHubToken"/> is not empty at that point, so options set by any
    /// mechanism (callback, configuration section, <c>PostConfigure</c>) are honoured. The commenter's <see cref="HttpClient"/> is owned by the container and disposed with it.
    /// The options are validated when first resolved; an invalid configuration throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddDotnetBenchmarkBot(this IServiceCollection services, Action<BenchmarkBotOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var optionsBuilder = services.AddOptions<BenchmarkBotOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        optionsBuilder.Validate(o =>
        {
            o.Validate();
            return true;
        });

        services.TryAddSingleton<IBenchmarkReportParser, JsonBenchmarkReportParser>();
        services.TryAddSingleton<IRegressionDetector, ThresholdRegressionDetector>();
        services.TryAddSingleton<IComparisonReportFormatter, MarkdownComparisonReportFormatter>();
        services.TryAddSingleton<GitHubHttpClientHolder>(_ => new GitHubHttpClientHolder());
        services.TryAddSingleton<BenchmarkPipeline>(CreatePipeline);

        return services;
    }

    private static BenchmarkPipeline CreatePipeline(IServiceProvider provider) =>
        new(
            provider.GetRequiredService<IBenchmarkReportParser>(),
            provider.GetRequiredService<IRegressionDetector>(),
            provider.GetRequiredService<IComparisonReportFormatter>(),
            provider.GetService<IPullRequestCommenter>() ?? CreateGitHubCommenter(provider));

    private static IPullRequestCommenter? CreateGitHubCommenter(IServiceProvider provider)
    {
        var token = provider.GetRequiredService<IOptions<BenchmarkBotOptions>>().Value.GitHubToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        return new GitHubPullRequestCommenter(provider.GetRequiredService<GitHubHttpClientHolder>().Client, token);
    }

    /// <summary>
    /// Owns the single <see cref="HttpClient"/> used by the default GitHub commenter. The container disposes it with the provider.
    /// </summary>
    private sealed class GitHubHttpClientHolder : IDisposable
    {
        public HttpClient Client { get; } = new();

        public void Dispose() => Client.Dispose();
    }
}
