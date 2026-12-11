using System.Globalization;

namespace DotnetBenchmarkBot.Tests;

public class BenchmarkComparisonSummaryTests
{
    private static BenchmarkComparison C(string fullName, RegressionVerdict verdict, double meanRatio = 1.0)
        => new(fullName, null, null, meanRatio, null, verdict);

    [Fact]
    public void FromComparisons_MixedVerdicts_CountsEachVerdictAndTotal()
    {
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.A", RegressionVerdict.Regressed),
            C("Bench.B", RegressionVerdict.Regressed),
            C("Bench.C", RegressionVerdict.Improved),
            C("Bench.D", RegressionVerdict.Unchanged),
            C("Bench.E", RegressionVerdict.Unchanged),
            C("Bench.F", RegressionVerdict.Unchanged),
            C("Bench.G", RegressionVerdict.Added),
            C("Bench.H", RegressionVerdict.Removed),
            C("Bench.I", RegressionVerdict.Removed),
            C("Bench.J", RegressionVerdict.Removed),
        };

        var summary = BenchmarkComparisonSummary.FromComparisons(comparisons);

        Assert.Equal(comparisons.Count, summary.Total);
        Assert.Equal(2, summary.Regressed);
        Assert.Equal(1, summary.Improved);
        Assert.Equal(3, summary.Unchanged);
        Assert.Equal(1, summary.Added);
        Assert.Equal(3, summary.Removed);
        Assert.True(summary.HasRegressions);
    }

    [Fact]
    public void FromComparisons_EmptyInput_ReturnsAllZeros()
    {
        var summary = BenchmarkComparisonSummary.FromComparisons(new List<BenchmarkComparison>());

        Assert.Equal(new BenchmarkComparisonSummary(0, 0, 0, 0, 0, 0), summary);
        Assert.False(summary.HasRegressions);
    }

    [Fact]
    public void FromComparisons_NullInput_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => BenchmarkComparisonSummary.FromComparisons(null!));
    }

    [Fact]
    public void FromComparisons_UndefinedVerdict_ThrowsArgumentOutOfRangeException()
    {
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.A", RegressionVerdict.Improved),
            C("Bench.B", (RegressionVerdict)99),
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => BenchmarkComparisonSummary.FromComparisons(comparisons));
    }

    [Fact]
    public void ToSummaryLine_MatchesReadmeSample()
    {
        var summary = new BenchmarkComparisonSummary(Total: 3, Regressed: 1, Improved: 1, Unchanged: 1, Added: 0, Removed: 0);

        var line = summary.ToSummaryLine();

        Assert.Equal(
            "**Benchmarks:** 3 total, 1 regressed :red_circle:, 1 improved :green_circle:, 1 unchanged, 0 added, 0 removed",
            line);
    }

    [Fact]
    public void ToSummaryLine_ZeroRegressedAndImproved_OmitsEmoji()
    {
        var summary = new BenchmarkComparisonSummary(Total: 4, Regressed: 0, Improved: 0, Unchanged: 4, Added: 0, Removed: 0);

        var line = summary.ToSummaryLine();

        Assert.Equal(
            "**Benchmarks:** 4 total, 0 regressed, 0 improved, 4 unchanged, 0 added, 0 removed",
            line);
        Assert.DoesNotContain(":red_circle:", line, StringComparison.Ordinal);
        Assert.DoesNotContain(":green_circle:", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    public void ToSummaryLine_IsIdenticalAcrossCultures(string cultureName)
    {
        var summary = new BenchmarkComparisonSummary(Total: 12345, Regressed: 1234, Improved: 5678, Unchanged: 1000, Added: 2, Removed: 3);
        var expected = "**Benchmarks:** 12345 total, 1234 regressed :red_circle:, 5678 improved :green_circle:, 1000 unchanged, 2 added, 3 removed";

        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);

            Assert.Equal(expected, summary.ToSummaryLine());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void WorstRegression_NoRegressedEntries_ReturnsNull()
    {
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.A", RegressionVerdict.Improved, 0.5),
            C("Bench.B", RegressionVerdict.Unchanged, 1.0),
            C("Bench.C", RegressionVerdict.Added, 3.0),
            C("Bench.D", RegressionVerdict.Removed, 4.0),
        };

        Assert.Null(BenchmarkComparisonSummary.WorstRegression(comparisons));
    }

    [Fact]
    public void WorstRegression_EmptyInput_ReturnsNull()
    {
        Assert.Null(BenchmarkComparisonSummary.WorstRegression(new List<BenchmarkComparison>()));
    }

    [Fact]
    public void WorstRegression_PicksHighestMeanRatio_IgnoringNonRegressed()
    {
        var mid = C("Bench.Mid", RegressionVerdict.Regressed, 1.8);
        var worst = C("Bench.Worst", RegressionVerdict.Regressed, 2.5);
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.Low", RegressionVerdict.Regressed, 1.2),
            mid,
            worst,
            C("Bench.Faster", RegressionVerdict.Improved, 9.0),
        };

        Assert.Same(worst, BenchmarkComparisonSummary.WorstRegression(comparisons));
        Assert.NotSame(mid, BenchmarkComparisonSummary.WorstRegression(comparisons));
    }

    [Fact]
    public void WorstRegression_SkipsNaNRatios()
    {
        var finite = C("Bench.Finite", RegressionVerdict.Regressed, 1.1);
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.AllocOnly", RegressionVerdict.Regressed, double.NaN),
            finite,
        };

        Assert.Same(finite, BenchmarkComparisonSummary.WorstRegression(comparisons));
    }

    [Fact]
    public void WorstRegression_OnlyNaNRatios_ReturnsNull()
    {
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.AllocOnly", RegressionVerdict.Regressed, double.NaN),
        };

        Assert.Null(BenchmarkComparisonSummary.WorstRegression(comparisons));
    }

    [Fact]
    public void WorstRegression_PrefersPositiveInfinityOverFiniteRatios()
    {
        var infinite = C("Bench.Infinite", RegressionVerdict.Regressed, double.PositiveInfinity);
        var comparisons = new List<BenchmarkComparison>
        {
            C("Bench.Large", RegressionVerdict.Regressed, 1000.0),
            infinite,
            C("Bench.Small", RegressionVerdict.Regressed, 2.0),
        };

        Assert.Same(infinite, BenchmarkComparisonSummary.WorstRegression(comparisons));
    }

    [Fact]
    public void WorstRegression_Ties_ReturnsFirstOccurrence()
    {
        var first = C("Bench.First", RegressionVerdict.Regressed, 2.0);
        var comparisons = new List<BenchmarkComparison>
        {
            first,
            C("Bench.Second", RegressionVerdict.Regressed, 2.0),
        };

        Assert.Same(first, BenchmarkComparisonSummary.WorstRegression(comparisons));
    }

    [Fact]
    public void WorstRegression_NullInput_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => BenchmarkComparisonSummary.WorstRegression(null!));
    }
}
