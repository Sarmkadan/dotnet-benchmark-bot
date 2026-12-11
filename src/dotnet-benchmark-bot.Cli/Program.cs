namespace DotnetBenchmarkBot.Cli;

/// <summary>
/// Entry point for the <c>benchmark-bot</c> tool.
/// </summary>
internal static class Program
{
    private const int ExitUsageError = 2;
    private const int ExitCancelled = 130;

    private const string Usage = """
        Usage: benchmark-bot compare --baseline <dir> --candidate <dir> [options]

        Options:
          --baseline <dir>            Folder with the baseline *-report-full.json files (required)
          --candidate <dir>           Folder with the candidate *-report-full.json files (required)
          --pr <owner/repo#N>         Pull request to comment on (default: from the GitHub Actions environment)
          --mean-threshold <ratio>    Relative mean slowdown that counts as a regression (default 0.10)
          --alloc-threshold <ratio>   Relative allocation growth that counts as a regression (default 0.05)
          --noise-sigma <sigma>       Std-dev multiple a mean delta must exceed to be trusted (default 2)
          --max-regressions <n>       Regressions tolerated before the gate fails (default 0)
          --ignore <pattern>          Benchmark full name to skip; repeatable. A trailing '*' matches a prefix
          --title <text>              Optional heading above the report
          --no-comment                Print the report only, never post a comment
          -h, --help                  Show this help

        The Markdown report is written to stdout. A comment is posted only when GITHUB_TOKEN is set
        and a pull request is known (from --pr or the GitHub Actions environment).

        Exit codes: 0 = within the regression limit, 1 = regressions above the limit,
                    2 = usage error, 130 = cancelled.

        """;

    /// <summary>
    /// Runs the CLI and returns the process exit code.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>0 when the gate passes, 1 when regressions exceed the limit, 2 on a usage error, 130 when cancelled.</returns>
    internal static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "compare")
        {
            return await RunCompareAsync(args.Skip(1).ToList());
        }

        if (args.Length > 0 && args[0] is "-h" or "--help")
        {
            await Console.Out.WriteAsync(Usage);
            return 0;
        }

        if (args.Length > 0)
        {
            await Console.Error.WriteLineAsync($"error: unknown command '{args[0]}'.");
        }

        await Console.Error.WriteAsync(Usage);
        return ExitUsageError;
    }

    private static async Task<int> RunCompareAsync(IReadOnlyList<string> args)
    {
        if (args.Any(a => a is "-h" or "--help"))
        {
            await Console.Out.WriteAsync(Usage);
            return 0;
        }

        if (!CompareArguments.TryParse(args, out var options, out var error))
        {
            await Console.Error.WriteLineAsync($"error: {error}");
            await Console.Error.WriteAsync(Usage);
            return ExitUsageError;
        }

        using var cancellation = new CancellationTokenSource();

        // The first Ctrl+C requests a graceful stop; a second one lets the process terminate immediately.
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = !cancellation.IsCancellationRequested;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += onCancel;

        try
        {
            var environment = GitHubActionsContext.FromEnvironment();
            var pullRequest = options.PullRequest ?? environment.PullRequest;
            var token = options.NoComment ? null : environment.Token;

            using var httpClient = new HttpClient();
            var commenter = token is not null
                ? new GitHubPullRequestCommenter(httpClient, token)
                : null;

            var stepSummary = environment.StepSummaryPath is { } summaryPath
                ? new GitHubStepSummaryWriter(summaryPath)
                : null;

            var pipeline = new BenchmarkPipeline(
                new JsonBenchmarkReportParser(),
                new ThresholdRegressionDetector(),
                new MarkdownComparisonReportFormatter(),
                commenter,
                stepSummary);

            var thresholds = new RegressionThresholds
            {
                MeanRegressionRatio = options.MeanThreshold,
                AllocationRegressionRatio = options.AllocationThreshold,
                NoiseSigma = options.NoiseSigma,
            };

            var result = await pipeline.RunAsync(
                options.Baseline,
                options.Candidate,
                pullRequest,
                thresholds,
                new ReportFormatOptions { Title = options.Title },
                cancellation.Token);

            await Console.Out.WriteLineAsync(result.Markdown);

            if (result.CommentUrl is { } commentUrl)
            {
                await Console.Error.WriteLineAsync($"Comment posted: {commentUrl}");
            }

            var gate = new RegressionGate(new RegressionGateOptions
            {
                MaxAllowedRegressions = options.MaxRegressions,
                IgnoredBenchmarks = options.Ignore,
            });
            var gateResult = gate.Evaluate(result.Comparisons);

            await Console.Error.WriteLineAsync(gateResult.Reason);
            return gate.ToExitCode(gateResult);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            await Console.Error.WriteLineAsync("error: cancelled.");
            return ExitCancelled;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }
}
