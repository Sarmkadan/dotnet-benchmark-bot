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

    /// <summary>
    /// Maximum length of the rendered report in characters, or <see langword="null"/> for no limit. Default 65000,
    /// below GitHub's 65,536-character comment limit. When the report is longer, benchmarks not in the
    /// <c>Regressed</c> verdict are dropped first, then regression rows, and a notice line states how many were omitted.
    /// Rows and the closing <c>&lt;/details&gt;</c> are never cut partway.
    /// </summary>
    public int? MaxLength { get; init; } = 65_000;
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
            var table = new StringBuilder();
            AppendTable(table, rows);

            if (options.MaxLength is null || builder.Length + table.Length <= options.MaxLength)
            {
                builder.Append(table);
                return builder.ToString();
            }
        }

        // Regressions stay visible above the fold; everything else goes into the collapsed block.
        var regressed = rows.Where(r => r.Verdict == RegressionVerdict.Regressed).Select(RenderRow).ToList();
        var others = rows.Where(r => r.Verdict != RegressionVerdict.Regressed).Select(RenderRow).ToList();

        return FormatSections(builder.ToString(), regressed, others, options.MaxLength);
    }

    // Keeps as many rows as fit in maxLength. Regressions are kept before any other row is considered, so an
    // improvement is never shown while a regression is hidden.
    private static string FormatSections(string header, IReadOnlyList<string> regressedRows, IReadOnlyList<string> otherRows, int? maxLength)
    {
        var shownRegressed = regressedRows.Count;
        var shownOthers = otherRows.Count;

        if (maxLength is int limit)
        {
            shownRegressed = LargestFitting(regressedRows.Count, count =>
                AssembleSections(header, regressedRows, otherRows, count, 0).Length <= limit);

            shownOthers = shownRegressed == regressedRows.Count
                ? LargestFitting(otherRows.Count, count =>
                    AssembleSections(header, regressedRows, otherRows, shownRegressed, count).Length <= limit)
                : 0;
        }

        return AssembleSections(header, regressedRows, otherRows, shownRegressed, shownOthers);
    }

    private static string AssembleSections(
        string header,
        IReadOnlyList<string> regressedRows,
        IReadOnlyList<string> otherRows,
        int shownRegressed,
        int shownOthers)
    {
        var builder = new StringBuilder(header);

        if (shownRegressed > 0)
        {
            builder.Append("### Regressions\n\n");
            AppendTableHeader(builder);
            for (var i = 0; i < shownRegressed; i++)
            {
                builder.Append(regressedRows[i]);
            }

            if (shownOthers > 0)
            {
                builder.Append('\n');
            }
        }

        if (shownOthers > 0)
        {
            var summary = regressedRows.Count > 0
                ? $"Show {shownOthers} other benchmarks"
                : $"Show {shownOthers} benchmarks";

            builder.Append("<details>\n<summary>").Append(summary).Append("</summary>\n\n");
            AppendTableHeader(builder);
            for (var i = 0; i < shownOthers; i++)
            {
                builder.Append(otherRows[i]);
            }

            builder.Append("\n</details>\n");
        }

        var omitted = regressedRows.Count + otherRows.Count - shownRegressed - shownOthers;
        if (omitted > 0)
        {
            if (shownRegressed > 0 || shownOthers > 0)
            {
                builder.Append('\n');
            }

            builder.Append(FormattableString.Invariant($"_{omitted} more benchmarks omitted to fit the comment size limit._\n"));
        }

        return builder.ToString();
    }

    // Returns the largest count in [0, max] for which fits holds, assuming fits is monotonic. Returns 0 if none fits.
    private static int LargestFitting(int max, Func<int, bool> fits)
    {
        var low = 0;
        var high = max;

        while (low < high)
        {
            var mid = low + ((high - low + 1) / 2);
            if (fits(mid))
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return low;
    }

    private static void AppendTable(StringBuilder sb, IEnumerable<BenchmarkComparison> rows)
    {
        AppendTableHeader(sb);

        foreach (var row in rows)
        {
            sb.Append(RenderRow(row));
        }
    }

    private static void AppendTableHeader(StringBuilder sb)
    {
        sb.Append("| Benchmark | Baseline | Candidate | Ratio | Alloc | Verdict |\n");
        sb.Append("| --- | ---: | ---: | ---: | ---: | --- |\n");
    }

    private static string RenderRow(BenchmarkComparison row)
    {
        var name = FormatName(row.FullName);
        var baseline = row.Baseline is null ? "-" : DurationFormatter.FormatNanoseconds(row.Baseline.MeanNanoseconds);
        var candidate = row.Candidate is null ? "-" : DurationFormatter.FormatNanoseconds(row.Candidate.MeanNanoseconds);
        var ratio = DurationFormatter.FormatRatio(row.MeanRatio);
        var alloc = ByteSizeFormatter.FormatDelta(row.Baseline?.AllocatedBytes, row.Candidate?.AllocatedBytes);

        return new StringBuilder()
            .Append("| ")
            .Append(name).Append(" | ")
            .Append(baseline).Append(" | ")
            .Append(candidate).Append(" | ")
            .Append(ratio).Append(" | ")
            .Append(alloc).Append(" | ")
            .Append(FormatVerdict(row.Verdict)).Append(" |\n")
            .ToString();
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
