using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DotnetBenchmarkBot.Tests;

public class ServiceCollectionExtensionsTests
{
    [Fact]
    public void AddDotnetBenchmarkBot_ResolvesDefaultStages()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot()
            .BuildServiceProvider(validateScopes: true);

        Assert.IsType<JsonBenchmarkReportParser>(provider.GetRequiredService<IBenchmarkReportParser>());
        Assert.IsType<ThresholdRegressionDetector>(provider.GetRequiredService<IRegressionDetector>());
        Assert.IsType<MarkdownComparisonReportFormatter>(provider.GetRequiredService<IComparisonReportFormatter>());
        Assert.IsType<BenchmarkPipeline>(provider.GetRequiredService<BenchmarkPipeline>());
    }

    [Fact]
    public void AddDotnetBenchmarkBot_RegistersStagesAsSingletons()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot()
            .BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<IRegressionDetector>(), provider.GetRequiredService<IRegressionDetector>());
        Assert.Same(provider.GetRequiredService<BenchmarkPipeline>(), provider.GetRequiredService<BenchmarkPipeline>());
    }

    [Fact]
    public void AddDotnetBenchmarkBot_WithoutToken_DoesNotRegisterCommenter()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot()
            .BuildServiceProvider();

        Assert.Null(provider.GetService<IPullRequestCommenter>());
    }

    [Fact]
    public void AddDotnetBenchmarkBot_WithToken_PipelineGetsGitHubCommenter()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot(o => o.GitHubToken = "test-token")
            .BuildServiceProvider();

        Assert.IsType<GitHubPullRequestCommenter>(CommenterOf(provider.GetRequiredService<BenchmarkPipeline>()));
    }

    [Fact]
    public void AddDotnetBenchmarkBot_TokenConfiguredAfterRegistration_PipelineGetsCommenter()
    {
        var services = new ServiceCollection().AddDotnetBenchmarkBot();
        services.Configure<BenchmarkBotOptions>(o => o.GitHubToken = "test-token");

        using var provider = services.BuildServiceProvider();

        Assert.IsType<GitHubPullRequestCommenter>(CommenterOf(provider.GetRequiredService<BenchmarkPipeline>()));
    }

    [Fact]
    public void AddDotnetBenchmarkBot_WithoutTokenConfiguredAfterRegistration_PipelineHasNoCommenter()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot()
            .BuildServiceProvider();

        Assert.Null(CommenterOf(provider.GetRequiredService<BenchmarkPipeline>()));
    }

    [Fact]
    public void AddDotnetBenchmarkBot_ConfigureCallback_RunsExactlyOnce()
    {
        var calls = 0;
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot(o =>
            {
                calls++;
                o.GitHubToken = "test-token";
            })
            .BuildServiceProvider();

        _ = provider.GetRequiredService<BenchmarkPipeline>();
        _ = provider.GetRequiredService<IOptions<BenchmarkBotOptions>>().Value;
        _ = provider.GetRequiredService<IOptions<BenchmarkBotOptions>>().Value;

        Assert.Equal(1, calls);
    }

    [Fact]
    public void AddDotnetBenchmarkBot_CustomCommenterRegisteredBefore_IsUsedByPipeline()
    {
        var custom = new RecordingCommenter();
        using var provider = new ServiceCollection()
            .AddSingleton<IPullRequestCommenter>(custom)
            .AddDotnetBenchmarkBot(o => o.GitHubToken = "test-token")
            .BuildServiceProvider();

        Assert.Same(custom, CommenterOf(provider.GetRequiredService<BenchmarkPipeline>()));
    }

    private static IPullRequestCommenter? CommenterOf(BenchmarkPipeline pipeline) =>
        (IPullRequestCommenter?)typeof(BenchmarkPipeline)
            .GetField("_commenter", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(pipeline);

    private sealed class RecordingCommenter : IPullRequestCommenter
    {
        public Task<Uri> UpsertCommentAsync(PullRequestRef pullRequest, string body, string marker, CancellationToken cancellationToken = default) =>
            Task.FromResult(new Uri("https://example.test/comment/1"));
    }

    [Fact]
    public void AddDotnetBenchmarkBot_AppliesConfigureCallback()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot(o => o.BaselineDirectory = "custom/baseline")
            .BuildServiceProvider();

        Assert.Equal("custom/baseline", provider.GetRequiredService<IOptions<BenchmarkBotOptions>>().Value.BaselineDirectory);
    }

    [Fact]
    public void AddDotnetBenchmarkBot_InvalidOptions_ThrowOnResolve()
    {
        using var provider = new ServiceCollection()
            .AddDotnetBenchmarkBot(o => o.Report = new ReportFormatOptions { CollapseAfterRows = 0 })
            .BuildServiceProvider();

        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IOptions<BenchmarkBotOptions>>().Value);
    }

    [Fact]
    public void AddDotnetBenchmarkBot_NullServices_Throws()
    {
        IServiceCollection? services = null;

        Assert.Throws<ArgumentNullException>(() => services!.AddDotnetBenchmarkBot());
    }
}
