using DotnetBenchmarkBot.Cli;

namespace DotnetBenchmarkBot.Tests;

public class CompareArgumentsTests
{
    private static bool Parse(string[] args, out CompareOptions? options, out string? error) =>
        CompareArguments.TryParse(args, out options, out error);

    [Fact]
    public void TryParse_AllOptions_ParsesEveryValue()
    {
        var args = new[]
        {
            "--baseline", "artifacts/baseline/results",
            "--candidate", "artifacts/pr/results",
            "--pr", "Sarmkadan/dotnet-benchmark-bot#42",
            "--mean-threshold", "0.2",
            "--alloc-threshold=0.01",
            "--noise-sigma", "3",
            "--max-regressions=2",
            "--ignore", "Bench.Parse*",
            "--ignore=Bench.Serialize",
            "--title", "Benchmark comparison",
            "--no-comment",
        };

        Assert.True(Parse(args, out var options, out var error));
        Assert.Null(error);
        Assert.NotNull(options);
        Assert.Equal("artifacts/baseline/results", options.Baseline);
        Assert.Equal("artifacts/pr/results", options.Candidate);
        Assert.Equal(new PullRequestRef("Sarmkadan", "dotnet-benchmark-bot", 42), options.PullRequest);
        Assert.Equal(0.2, options.MeanThreshold);
        Assert.Equal(0.01, options.AllocationThreshold);
        Assert.Equal(3.0, options.NoiseSigma);
        Assert.Equal(2, options.MaxRegressions);
        Assert.Equal(new[] { "Bench.Parse*", "Bench.Serialize" }, options.Ignore);
        Assert.Equal("Benchmark comparison", options.Title);
        Assert.True(options.NoComment);
    }

    [Fact]
    public void TryParse_OnlyRequiredOptions_UsesDefaults()
    {
        var defaults = new RegressionThresholds();

        Assert.True(Parse(new[] { "--baseline", "a", "--candidate", "b" }, out var options, out _));
        Assert.NotNull(options);
        Assert.Null(options.PullRequest);
        Assert.Equal(defaults.MeanRegressionRatio, options.MeanThreshold);
        Assert.Equal(defaults.AllocationRegressionRatio, options.AllocationThreshold);
        Assert.Equal(defaults.NoiseSigma, options.NoiseSigma);
        Assert.Equal(0, options.MaxRegressions);
        Assert.Empty(options.Ignore);
        Assert.False(options.NoComment);
        Assert.Null(options.Title);
    }

    [Fact]
    public void TryParse_MissingBaseline_ReturnsErrorNamingTheOption()
    {
        var ok = Parse(new[] { "--candidate", "b" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("missing required option '--baseline'.", error);
    }

    [Fact]
    public void TryParse_MissingCandidate_ReturnsErrorNamingTheOption()
    {
        var ok = Parse(new[] { "--baseline", "a" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("missing required option '--candidate'.", error);
    }

    [Theory]
    [InlineData("--mean-threshold", "abc")]
    [InlineData("--mean-threshold", "-0.1")]
    [InlineData("--mean-threshold", "NaN")]
    [InlineData("--mean-threshold", "Infinity")]
    [InlineData("--alloc-threshold", "x")]
    [InlineData("--noise-sigma", "-1")]
    [InlineData("--max-regressions", "1.5")]
    [InlineData("--max-regressions", "-1")]
    [InlineData("--max-regressions", "many")]
    public void TryParse_InvalidNumber_ReturnsErrorNamingTheOption(string option, string value)
    {
        var ok = Parse(new[] { "--baseline", "a", "--candidate", "b", option, value }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.NotNull(error);
        Assert.Contains($"'{option}'", error);
        Assert.Contains(value, error);
    }

    [Fact]
    public void TryParse_RepeatedIgnore_CollectsEveryValueInOrder()
    {
        var args = new[]
        {
            "--baseline", "a", "--candidate", "b",
            "--ignore", "One",
            "--ignore", "Two*",
            "--ignore=Three",
        };

        Assert.True(Parse(args, out var options, out _));
        Assert.NotNull(options);
        Assert.Equal(new[] { "One", "Two*", "Three" }, options.Ignore);
    }

    [Fact]
    public void TryParse_RepeatedSingleValueOption_ReturnsError()
    {
        var ok = Parse(new[] { "--baseline", "a", "--candidate", "b", "--baseline", "c" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("'--baseline' was given more than once.", error);
    }

    [Fact]
    public void TryParse_InvalidPullRequest_ReturnsError()
    {
        var ok = Parse(new[] { "--baseline", "a", "--candidate", "b", "--pr", "not-a-pr" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("'--pr' must be in 'owner/repo#N' form (was 'not-a-pr').", error);
    }

    [Theory]
    [InlineData("--baseline")]
    [InlineData("--title")]
    public void TryParse_ValueOptionAtEnd_ReturnsRequiresAValue(string option)
    {
        var args = new[] { "--candidate", "b", option };

        var ok = Parse(args, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal($"'{option}' requires a value.", error);
    }

    [Fact]
    public void TryParse_ValueOptionFollowedByAnotherOption_ReturnsRequiresAValue()
    {
        var ok = Parse(new[] { "--baseline", "--candidate", "b" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("'--baseline' requires a value.", error);
    }

    [Fact]
    public void TryParse_UnknownOption_ReturnsError()
    {
        var ok = Parse(new[] { "--baseline", "a", "--candidate", "b", "--bogus" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("unknown option '--bogus'.", error);
    }

    [Fact]
    public void TryParse_PositionalArgument_ReturnsError()
    {
        var ok = Parse(new[] { "stray", "--baseline", "a", "--candidate", "b" }, out var options, out var error);

        Assert.False(ok);
        Assert.Null(options);
        Assert.Equal("unexpected argument 'stray'.", error);
    }
}
