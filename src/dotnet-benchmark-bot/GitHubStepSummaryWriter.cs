using System.Text;

namespace DotnetBenchmarkBot;

/// <summary>
/// Appends Markdown to a GitHub Actions job summary file, which needs no token and so works on forked pull requests.
/// </summary>
/// <remarks>
/// The file is the one named by <c>GITHUB_STEP_SUMMARY</c>, exposed as <see cref="GitHubActionsContext.StepSummaryPath"/>.
/// Other steps append to the same file, so each call only adds to its end.
/// </remarks>
public sealed class GitHubStepSummaryWriter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GitHubStepSummaryWriter"/> class.
    /// </summary>
    /// <param name="path">Path to the summary file. The file is created when it does not exist.</param>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
    public GitHubStepSummaryWriter(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Path = path;
    }

    /// <summary>
    /// Gets the summary file that <see cref="AppendAsync"/> appends to.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Appends <paramref name="markdown"/> to the end of the summary file as UTF-8 without a byte order mark.
    /// </summary>
    /// <param name="markdown">Markdown to append. A newline is added when it does not already end with one, so the next writer starts on its own line.</param>
    /// <param name="cancellationToken">Token to cancel the write.</param>
    /// <returns>A task that completes when the text has been written and flushed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="markdown"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The file cannot be opened or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file is read-only or the caller lacks permission to write it.</exception>
    public Task AppendAsync(string markdown, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        var text = markdown.EndsWith('\n') ? markdown : markdown + "\n";
        return File.AppendAllTextAsync(Path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
    }
}
