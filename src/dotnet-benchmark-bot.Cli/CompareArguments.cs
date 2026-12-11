using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DotnetBenchmarkBot.Cli;

/// <summary>
/// Parsed options for the <c>compare</c> command. Ratios are relative (0.10 means 10%).
/// </summary>
internal sealed record CompareOptions
{
    public required string Baseline { get; init; }

    public required string Candidate { get; init; }

    /// <summary>Pull request from <c>--pr</c>, or <c>null</c> to fall back to the GitHub Actions environment.</summary>
    public PullRequestRef? PullRequest { get; init; }

    public double MeanThreshold { get; init; }

    public double AllocationThreshold { get; init; }

    public double NoiseSigma { get; init; }

    public int MaxRegressions { get; init; }

    public IReadOnlyList<string> Ignore { get; init; } = Array.Empty<string>();

    public bool NoComment { get; init; }

    public string? Title { get; init; }
}

/// <summary>
/// Hand-rolled parser for the <c>compare</c> command line. Accepts <c>--name value</c> and <c>--name=value</c>.
/// </summary>
internal static class CompareArguments
{
    private const string BaselineOption = "--baseline";
    private const string CandidateOption = "--candidate";
    private const string PullRequestOption = "--pr";
    private const string MeanThresholdOption = "--mean-threshold";
    private const string AllocationThresholdOption = "--alloc-threshold";
    private const string NoiseSigmaOption = "--noise-sigma";
    private const string MaxRegressionsOption = "--max-regressions";
    private const string IgnoreOption = "--ignore";
    private const string TitleOption = "--title";
    private const string NoCommentOption = "--no-comment";

    private static readonly HashSet<string> s_valueOptions = new(StringComparer.Ordinal)
    {
        BaselineOption, CandidateOption, PullRequestOption, MeanThresholdOption, AllocationThresholdOption,
        NoiseSigmaOption, MaxRegressionsOption, IgnoreOption, TitleOption,
    };

    /// <summary>
    /// Parses <paramref name="args"/> (the words after <c>compare</c>).
    /// </summary>
    /// <param name="args">Command-line words, without the command name.</param>
    /// <param name="options">The parsed options when the method returns <see langword="true"/>.</param>
    /// <param name="error">A one-line description of the first problem when the method returns <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when every option is valid and both directories are present.</returns>
    public static bool TryParse(
        IReadOnlyList<string> args,
        [NotNullWhen(true)] out CompareOptions? options,
        [NotNullWhen(false)] out string? error)
    {
        options = null;
        error = null;

        var defaults = new RegressionThresholds();
        var gateDefaults = new RegressionGateOptions();

        string? baseline = null;
        string? candidate = null;
        string? title = null;
        PullRequestRef? pullRequest = null;
        var mean = defaults.MeanRegressionRatio;
        var allocation = defaults.AllocationRegressionRatio ?? 0.0;
        var sigma = defaults.NoiseSigma;
        var maxRegressions = gateDefaults.MaxAllowedRegressions;
        var noComment = false;
        var ignore = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < args.Count; i++)
        {
            var word = args[i];
            if (!word.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"unexpected argument '{word}'.";
                return false;
            }

            string name = word;
            string? value = null;
            var equalsIndex = word.IndexOf('=', StringComparison.Ordinal);
            if (equalsIndex >= 0)
            {
                name = word[..equalsIndex];
                value = word[(equalsIndex + 1)..];
            }

            if (name == NoCommentOption)
            {
                if (value is not null)
                {
                    error = $"'{NoCommentOption}' does not take a value.";
                    return false;
                }

                if (!seen.Add(name))
                {
                    error = $"'{name}' was given more than once.";
                    return false;
                }

                noComment = true;
                continue;
            }

            if (!s_valueOptions.Contains(name))
            {
                error = $"unknown option '{name}'.";
                return false;
            }

            // --ignore is the only option that may repeat.
            if (!seen.Add(name) && name != IgnoreOption)
            {
                error = $"'{name}' was given more than once.";
                return false;
            }

            if (value is null)
            {
                if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error = $"'{name}' requires a value.";
                    return false;
                }

                value = args[++i];
            }

            if (value.Length == 0)
            {
                error = $"'{name}' requires a non-empty value.";
                return false;
            }

            switch (name)
            {
                case BaselineOption:
                    baseline = value;
                    break;

                case CandidateOption:
                    candidate = value;
                    break;

                case PullRequestOption:
                    if (!GitHubActionsContext.TryParsePullRequestRef(value, out pullRequest))
                    {
                        error = $"'{PullRequestOption}' must be in 'owner/repo#N' form (was '{value}').";
                        return false;
                    }

                    break;

                case MeanThresholdOption:
                    if (!TryParseNonNegativeDouble(value, out mean))
                    {
                        error = $"'{name}' must be a non-negative number (was '{value}').";
                        return false;
                    }

                    break;

                case AllocationThresholdOption:
                    if (!TryParseNonNegativeDouble(value, out allocation))
                    {
                        error = $"'{name}' must be a non-negative number (was '{value}').";
                        return false;
                    }

                    break;

                case NoiseSigmaOption:
                    if (!TryParseNonNegativeDouble(value, out sigma))
                    {
                        error = $"'{name}' must be a non-negative number (was '{value}').";
                        return false;
                    }

                    break;

                case MaxRegressionsOption:
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out maxRegressions) || maxRegressions < 0)
                    {
                        error = $"'{name}' must be a whole number of 0 or more (was '{value}').";
                        return false;
                    }

                    break;

                case IgnoreOption:
                    ignore.Add(value);
                    break;

                case TitleOption:
                    title = value;
                    break;
            }
        }

        if (baseline is null)
        {
            error = $"missing required option '{BaselineOption}'.";
            return false;
        }

        if (candidate is null)
        {
            error = $"missing required option '{CandidateOption}'.";
            return false;
        }

        options = new CompareOptions
        {
            Baseline = baseline,
            Candidate = candidate,
            PullRequest = pullRequest,
            MeanThreshold = mean,
            AllocationThreshold = allocation,
            NoiseSigma = sigma,
            MaxRegressions = maxRegressions,
            Ignore = ignore,
            NoComment = noComment,
            Title = title,
        };
        return true;
    }

    private static bool TryParseNonNegativeDouble(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value)
        && value >= 0;
}
