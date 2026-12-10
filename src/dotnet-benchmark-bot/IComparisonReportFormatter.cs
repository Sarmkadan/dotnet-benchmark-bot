using System.Text;

namespace DotnetBenchmarkBot;

/// <summary>
/// Renders a set of <see cref="BenchmarkComparison"/> results into a human-readable report.
/// </summary>
public interface IComparisonReportFormatter
{
    /// <summary>
    /// Formats the comparisons as a report body suitable for the target medium.
    /// </summary>
    /// <param name="comparisons">Comparisons produced by <see cref="IRegressionDetector.Compare"/>.</param>
    /// <param name="options">Rendering options; <see langword="null"/> uses defaults.</param>
    /// <returns>The rendered report.</returns>
    string Format(IReadOnlyList<BenchmarkComparison> comparisons, ReportFormatOptions? options = null);
}

/// <summary>
/// Options controlling how a comparison report is rendered.
/// </summary>
public sealed class ReportFormatOptions
{
    /// <summary>Hide benchmarks whose verdict is <see cref="RegressionVerdict.Unchanged"/>. Default <see langword="true"/>.</summary>
    public bool HideUnchanged { get; init; } = true;

    /// <summary>Maximum number of rows before the table is collapsed into a <c>&lt;details&gt;</c> block. Default 25.</summary>
    public int CollapseAfterRows { get; init; } = 25;

    /// <summary>Optional title rendered as the first heading.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Hidden marker embedded in the output so an existing comment can be located and updated
    /// instead of posting a duplicate. Default <c>&lt;!-- dotnet-benchmark-bot --&gt;</c>.
    /// </summary>
    public string Marker { get; init; } = "<!-- dotnet-benchmark-bot -->";
}

/// <summary>
/// Formats comparisons as GitHub-flavored Markdown with a summary line and a results table.
/// </summary>
public sealed class MarkdownComparisonReportFormatter : IComparisonReportFormatter
{
    /// <inheritdoc />
    public string Format(IReadOnlyList<BenchmarkComparison> comparisons, ReportFormatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(comparisons);
        options ??= new ReportFormatOptions();

        var builder = new StringBuilder();

        builder.Append(options.Marker).Append('\n');

        if (!string.IsNullOrWhiteSpace(options.Title))
        {
            builder.Append("## ").Append(options.Title.Replace("<", "&lt;", StringComparison.Ordinal)).Append("\n\n");
        }

        builder.Append(BenchmarkComparisonSummary.FromComparisons(comparisons).ToSummaryLine()).Append("\n\n");

        var rows = comparisons
            .Where(c => !(options.HideUnchanged && c.Verdict == RegressionVerdict.Unchanged))
            .ToList();

        if (rows.Count == 0)
        {
            builder.Append("_No measurable changes._\n");
            return builder.ToString();
        }

        if (rows.Count <= options.CollapseAfterRows)
        {
            AppendTable(builder, rows);
            return builder.ToString();
        }

        // Regressions stay visible above the fold; everything else goes into the collapsed block.
        var regressed = rows.Where(r => r.Verdict == RegressionVerdict.Regressed).ToList();
        var others = rows.Where(r => r.Verdict != RegressionVerdict.Regressed).ToList();

        if (regressed.Count > 0)
        {
            builder.Append("### Regressions\n\n");
            AppendTable(builder, regressed);

            if (others.Count > 0)
            {
                builder.Append('\n');
            }
        }

        if (others.Count > 0)
        {
            var summary = regressed.Count > 0
                ? $"Show {others.Count} other benchmarks"
                : $"Show {others.Count} benchmarks";

            builder.Append("<details>\n<summary>").Append(summary).Append("</summary>\n\n");
            AppendTable(builder, others);
            builder.Append("\n</details>\n");
        }

        return builder.ToString();
    }

    private static void AppendTable(StringBuilder sb, IEnumerable<BenchmarkComparison> rows)
    {
        sb.Append("| Benchmark | Baseline | Candidate | Ratio | Alloc | Verdict |\n");
        sb.Append("| --- | ---: | ---: | ---: | ---: | --- |\n");

        foreach (var row in rows)
        {
            var name = FormatName(row.FullName);
            var baseline = row.Baseline is null ? "-" : DurationFormatter.FormatNanoseconds(row.Baseline.MeanNanoseconds);
            var candidate = row.Candidate is null ? "-" : DurationFormatter.FormatNanoseconds(row.Candidate.MeanNanoseconds);
            var ratio = DurationFormatter.FormatRatio(row.MeanRatio);
            var alloc = ByteSizeFormatter.FormatDelta(row.Baseline?.AllocatedBytes, row.Candidate?.AllocatedBytes);

            sb.Append("| ")
                .Append(name).Append(" | ")
                .Append(baseline).Append(" | ")
                .Append(candidate).Append(" | ")
                .Append(ratio).Append(" | ")
                .Append(alloc).Append(" | ")
                .Append(FormatVerdict(row.Verdict)).Append(" |\n");
        }
    }

    // Wraps the name in a code span that a backtick inside the name cannot close early, and that
    // cannot break the table row: line breaks become spaces and pipes are escaped.
    private static string FormatName(string fullName)
    {
        var name = fullName
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace("|", "\\|", StringComparison.Ordinal);

        // The fence must be longer than any backtick run in the content.
        var fence = new string('`', LongestBacktickRun(name) + 1);

        // CommonMark strips one space from each side when both are present, so pad when the content
        // starts or ends with a backtick or a space; the stripped padding then restores the content.
        var needsPadding = name.Length > 0 && (IsPaddingChar(name[0]) || IsPaddingChar(name[^1]));
        var padding = needsPadding ? " " : string.Empty;

        return fence + padding + name + padding + fence;
    }

    private static bool IsPaddingChar(char ch) => ch is '`' or ' ';

    private static int LongestBacktickRun(string text)
    {
        var longest = 0;
        var current = 0;
        foreach (var ch in text)
        {
            current = ch == '`' ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }

    private static string FormatVerdict(RegressionVerdict verdict) => verdict switch
    {
        RegressionVerdict.Regressed => $":red_circle: {verdict}",
        RegressionVerdict.Improved => $":green_circle: {verdict}",
        RegressionVerdict.Added => $":new: {verdict}",
        RegressionVerdict.Removed => $":wastebasket: {verdict}",
        RegressionVerdict.Unchanged => $":white_circle: {verdict}",
        _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, "Unknown regression verdict."),
    };
}
