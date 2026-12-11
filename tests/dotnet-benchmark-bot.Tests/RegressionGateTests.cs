namespace DotnetBenchmarkBot.Tests;

public class RegressionGateTests
{
    private static BenchmarkComparison C(string fullName, RegressionVerdict verdict)
        => new(fullName, null, null, 1.0, null, verdict);

    private static List<BenchmarkComparison> Regressions(params string[] names)
        => names.Select(n => C(n, RegressionVerdict.Regressed)).ToList();

    [Fact]
    public void Evaluate_NoComparisons_PassesWithNoRegressionsReason()
    {
        var result = new RegressionGate().Evaluate(new List<BenchmarkComparison>());

        Assert.True(result.Passed);
        Assert.Empty(result.Regressions);
        Assert.Equal("no regressions detected", result.Reason);
    }

    [Theory]
    [InlineData(RegressionVerdict.Improved)]
    [InlineData(RegressionVerdict.Added)]
    [InlineData(RegressionVerdict.Removed)]
    [InlineData(RegressionVerdict.Unchanged)]
    public void Evaluate_NoRegressedVerdicts_Passes(RegressionVerdict verdict)
    {
        var comparisons = new List<BenchmarkComparison> { C("Bench.A", verdict), C("Bench.B", verdict) };

        var result = new RegressionGate().Evaluate(comparisons);

        Assert.True(result.Passed);
        Assert.Empty(result.Regressions);
        Assert.Equal("no regressions detected", result.Reason);
    }

    [Fact]
    public void Evaluate_OneRegressionWithDefaultOptions_Fails()
    {
        var gate = new RegressionGate();

        var result = gate.Evaluate(Regressions("Bench.A"));

        Assert.False(result.Passed);
        Assert.Single(result.Regressions);
        Assert.Equal("1 regression(s) exceed the allowed maximum of 0", result.Reason);
        Assert.Equal(1, gate.ToExitCode(result));
    }

    [Fact]
    public void Evaluate_TwoRegressionsWithMaxAllowedTwo_Passes()
    {
        var gate = new RegressionGate(new RegressionGateOptions { MaxAllowedRegressions = 2 });

        var result = gate.Evaluate(Regressions("Bench.A", "Bench.B"));

        Assert.True(result.Passed);
        Assert.Equal(2, result.Regressions.Count);
        Assert.Equal("2 regression(s) within the allowed maximum of 2", result.Reason);
    }

    [Fact]
    public void Evaluate_ThreeRegressionsWithMaxAllowedTwo_Fails()
    {
        var gate = new RegressionGate(new RegressionGateOptions { MaxAllowedRegressions = 2 });

        var result = gate.Evaluate(Regressions("Bench.A", "Bench.B", "Bench.C"));

        Assert.False(result.Passed);
        Assert.Equal(3, result.Regressions.Count);
        Assert.Equal("3 regression(s) exceed the allowed maximum of 2", result.Reason);
    }

    [Fact]
    public void Evaluate_FailOnRegressionFalse_PassesButStillReturnsRegressions()
    {
        var gate = new RegressionGate(new RegressionGateOptions { FailOnRegression = false });

        var result = gate.Evaluate(Regressions("Bench.A", "Bench.B"));

        Assert.True(result.Passed);
        Assert.Equal(2, result.Regressions.Count);
        Assert.Equal("regression gate disabled", result.Reason);
        Assert.Equal(0, gate.ToExitCode(result));
    }

    [Fact]
    public void Evaluate_ExactIgnoreEntry_SkipsOnlyThatName()
    {
        var options = new RegressionGateOptions { IgnoredBenchmarks = new List<string> { "Bench.A" } };

        var result = new RegressionGate(options).Evaluate(Regressions("Bench.A", "Bench.B"));

        Assert.False(result.Passed);
        var regression = Assert.Single(result.Regressions);
        Assert.Equal("Bench.B", regression.FullName);
    }

    [Fact]
    public void Evaluate_PrefixIgnoreEntry_SkipsAllMatchingNamesOnly()
    {
        var options = new RegressionGateOptions { IgnoredBenchmarks = new List<string> { "MyBench.Parse*" } };

        var result = new RegressionGate(options).Evaluate(
            Regressions("MyBench.ParseFast", "MyBench.ParseSlow", "Other.MyBench.Parse", "MyBench.Format"));

        Assert.False(result.Passed);
        Assert.Equal(
            new[] { "Other.MyBench.Parse", "MyBench.Format" },
            result.Regressions.Select(r => r.FullName).ToArray());
    }

    [Fact]
    public void Evaluate_IgnoreMatching_IsCaseSensitive()
    {
        var options = new RegressionGateOptions { IgnoredBenchmarks = new List<string> { "MyBench.Parse", "MyBench.Format*" } };

        var result = new RegressionGate(options).Evaluate(
            Regressions("mybench.parse", "mybench.format.x", "MyBench.Parse"));

        Assert.False(result.Passed);
        Assert.Equal(
            new[] { "mybench.parse", "mybench.format.x" },
            result.Regressions.Select(r => r.FullName).ToArray());
    }

    [Fact]
    public void Evaluate_NullIgnoreEntry_IsTolerated()
    {
        var options = new RegressionGateOptions { IgnoredBenchmarks = new List<string> { null!, "Bench.A" } };

        var result = new RegressionGate(options).Evaluate(Regressions("Bench.A", "Bench.B"));

        Assert.False(result.Passed);
        var regression = Assert.Single(result.Regressions);
        Assert.Equal("Bench.B", regression.FullName);
    }

    [Fact]
    public void Evaluate_BareWildcardIgnoreEntry_IgnoresEverything()
    {
        var options = new RegressionGateOptions { IgnoredBenchmarks = new List<string> { "*" } };

        var result = new RegressionGate(options).Evaluate(Regressions("Bench.A", "Other.B", ""));

        Assert.True(result.Passed);
        Assert.Empty(result.Regressions);
        Assert.Equal("no regressions detected", result.Reason);
    }

    [Fact]
    public void Evaluate_NullOptions_UsesDefaults()
    {
        var gate = new RegressionGate(null);

        var passing = gate.Evaluate(new List<BenchmarkComparison>());
        var failing = gate.Evaluate(Regressions("Bench.A"));

        Assert.True(passing.Passed);
        Assert.False(failing.Passed);
        Assert.Equal("1 regression(s) exceed the allowed maximum of 0", failing.Reason);
    }

    [Fact]
    public void Evaluate_NullComparisons_ThrowsArgumentNullException()
    {
        var gate = new RegressionGate();

        Assert.Throws<ArgumentNullException>(() => gate.Evaluate(null!));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void ToExitCode_MapsPassedToZeroAndFailedToOne(bool passed, int expectedExitCode)
    {
        var result = new RegressionGateResult(passed, Array.Empty<BenchmarkComparison>(), "reason");

        Assert.Equal(expectedExitCode, new RegressionGate().ToExitCode(result));
    }
}
