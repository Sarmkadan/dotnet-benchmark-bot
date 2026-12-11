namespace DotnetBenchmarkBot.Tests;

public class BenchmarkBotOptionsTests
{
    [Fact]
    public void Defaults_Validate()
    {
        var options = new BenchmarkBotOptions();

        options.Validate();
    }

    [Fact]
    public void CollapseAfterRows_Zero_Throws()
    {
        var options = new BenchmarkBotOptions
        {
            Report = new ReportFormatOptions { CollapseAfterRows = 0 },
        };

        var ex = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("CollapseAfterRows", ex.Message);
    }

    [Fact]
    public void MaxLength_TooSmallForMarkerAndSummary_Throws()
    {
        var options = new BenchmarkBotOptions
        {
            Report = new ReportFormatOptions { MaxLength = 100 },
        };

        var ex = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("MaxLength", ex.Message);
    }

    [Fact]
    public void MaxLength_Null_Validates()
    {
        var options = new BenchmarkBotOptions
        {
            Report = new ReportFormatOptions { MaxLength = null },
        };

        options.Validate();
    }

    [Fact]
    public void PullRequest_Malformed_Throws()
    {
        var options = new BenchmarkBotOptions { PullRequest = "bad" };

        var ex = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("PullRequest", ex.Message);
    }

    [Theory]
    [InlineData("a#b/repo#1")]
    [InlineData("o/r#99999999999")]
    [InlineData("o/r#0")]
    [InlineData(" o/r#1")]
    [InlineData("o/r #1")]
    [InlineData("o/ r#1")]
    [InlineData("o/r#")]
    public void PullRequest_NotParseable_Throws(string pullRequest)
    {
        var options = new BenchmarkBotOptions { PullRequest = pullRequest };

        var ex = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("PullRequest", ex.Message);
    }

    [Fact]
    public void PullRequest_Valid_Validates()
    {
        var options = new BenchmarkBotOptions { PullRequest = "Sarmkadan/dotnet-benchmark-bot#42" };

        options.Validate();
        Assert.True(options.TryGetPullRequestRef(out var pullRequest));
        Assert.Equal(new PullRequestRef("Sarmkadan", "dotnet-benchmark-bot", 42), pullRequest);
    }

    [Fact]
    public void TryGetPullRequestRef_Null_ReturnsFalse()
    {
        var options = new BenchmarkBotOptions();

        Assert.False(options.TryGetPullRequestRef(out var pullRequest));
        Assert.Null(pullRequest);
    }
}
