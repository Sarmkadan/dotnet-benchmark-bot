using System.Text.Json;

namespace DotnetBenchmarkBot;

/// <summary>
/// Parses BenchmarkDotNet exporter output into <see cref="BenchmarkResult"/> instances.
/// </summary>
public interface IBenchmarkReportParser
{
    /// <summary>
    /// Parses a BenchmarkDotNet report (JSON exporter format, <c>*-report-full.json</c>).
    /// </summary>
    /// <param name="reportStream">Stream positioned at the beginning of the JSON document.</param>
    /// <param name="cancellationToken">Token to cancel the parse.</param>
    /// <returns>One measurement per <c>FullName</c>; when a name repeats, the first occurrence is kept.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reportStream"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="reportStream"/> is not readable.</exception>
    /// <exception cref="InvalidDataException">The report lacks a <c>Benchmarks</c> array, or a benchmark with statistics has a missing or non-numeric <c>FullName</c>, <c>Mean</c> or <c>StandardDeviation</c>.</exception>
    Task<IReadOnlyList<BenchmarkResult>> ParseAsync(Stream reportStream, CancellationToken cancellationToken = default);

    /// <summary>
    /// Parses every <c>*-report-full.json</c> file under a BenchmarkDotNet artifacts directory.
    /// </summary>
    /// <param name="artifactsDirectory">Path to the <c>BenchmarkDotNet.Artifacts/results</c> directory.</param>
    /// <param name="cancellationToken">Token to cancel the parse.</param>
    /// <returns>All benchmark measurements across all report files; when a name repeats, the first occurrence in file-name order is kept.</returns>
    /// <exception cref="ArgumentException"><paramref name="artifactsDirectory"/> is <c>null</c>, empty, or whitespace.</exception>
    /// <exception cref="DirectoryNotFoundException">The artifacts directory does not exist.</exception>
    /// <exception cref="FileNotFoundException">The directory exists but holds no <c>*-report-full.json</c> file directly in it. The message names the directory and the expected pattern, and hints at <c>--exporters json</c> and the <c>results</c> folder, including a <c>results</c> subfolder when it holds reports.</exception>
    /// <exception cref="InvalidDataException">A report file is malformed; the message names the file.</exception>
    Task<IReadOnlyList<BenchmarkResult>> ParseDirectoryAsync(string artifactsDirectory, CancellationToken cancellationToken = default);
}

/// <summary>
/// Default <see cref="IBenchmarkReportParser"/> for the BenchmarkDotNet JSON exporter.
/// </summary>
public sealed class JsonBenchmarkReportParser : IBenchmarkReportParser
{
    private const string ReportFilePattern = "*-report-full.json";

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="reportStream"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="reportStream"/> is not readable.</exception>
    /// <exception cref="InvalidDataException">The report is malformed. See <see cref="IBenchmarkReportParser.ParseAsync"/>.</exception>
    public Task<IReadOnlyList<BenchmarkResult>> ParseAsync(Stream reportStream, CancellationToken cancellationToken = default)
    {
        // Validate synchronously so bad arguments throw at the call site, not inside the returned Task.
        ArgumentNullException.ThrowIfNull(reportStream);
        if (!reportStream.CanRead)
        {
            throw new ArgumentException("Stream must be readable.", nameof(reportStream));
        }

        return ParseCoreAsync(reportStream, cancellationToken);
    }

    /// <summary>
    /// Parses a validated report stream. See <see cref="ParseAsync"/>.
    /// </summary>
    private async Task<IReadOnlyList<BenchmarkResult>> ParseCoreAsync(Stream reportStream, CancellationToken cancellationToken)
    {
        using var document = await JsonDocument.ParseAsync(reportStream, cancellationToken: cancellationToken);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("Benchmarks", out var benchmarks)
            || benchmarks.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Not a BenchmarkDotNet full report: missing 'Benchmarks' array");
        }

        var results = new List<BenchmarkResult>();
        var seenFullNames = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < benchmarks.GetArrayLength(); index++)
        {
            var benchmark = benchmarks[index];

            // A failed benchmark has no statistics; there is nothing to compare.
            if (!benchmark.TryGetProperty("Statistics", out var statistics) || statistics.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var fullName = ReadFullName(benchmark, index);
            var mean = ReadNumber(statistics, "Mean", index, fullName);
            var standardDeviation = ReadNumber(statistics, "StandardDeviation", index, fullName);

            // The first occurrence wins; later duplicates of the same benchmark are ignored.
            if (seenFullNames.Add(fullName))
            {
                results.Add(new BenchmarkResult(fullName, mean, standardDeviation, ReadAllocatedBytes(benchmark)));
            }
        }

        return results;
    }

    /// <summary>
    /// Reads the <c>FullName</c> of a benchmark element.
    /// </summary>
    /// <param name="benchmark">A single element of the <c>Benchmarks</c> array.</param>
    /// <param name="index">Position of the element in the <c>Benchmarks</c> array, used in error messages.</param>
    /// <returns>The benchmark's full name; may be empty if the report contains an empty string.</returns>
    /// <exception cref="InvalidDataException"><c>FullName</c> is missing, <c>null</c>, or not a string.</exception>
    private static string ReadFullName(JsonElement benchmark, int index)
    {
        if (benchmark.TryGetProperty("FullName", out var fullName) && fullName.ValueKind == JsonValueKind.String)
        {
            return fullName.GetString()!;
        }

        throw new InvalidDataException($"Benchmarks[{index}]: 'FullName' is missing, null, or not a string");
    }

    /// <summary>
    /// Reads a numeric property from a benchmark's <c>Statistics</c> object.
    /// </summary>
    /// <param name="statistics">The <c>Statistics</c> object of a benchmark element.</param>
    /// <param name="propertyName">Name of the numeric property to read.</param>
    /// <param name="index">Position of the benchmark in the <c>Benchmarks</c> array, used in error messages.</param>
    /// <param name="fullName">Full name of the benchmark, used in error messages.</param>
    /// <returns>The property value as a double, in the unit BenchmarkDotNet exports it (nanoseconds for time values).</returns>
    /// <exception cref="InvalidDataException">The property is missing, or is not a number representable as a double.</exception>
    private static double ReadNumber(JsonElement statistics, string propertyName, int index, string fullName)
    {
        if (statistics.TryGetProperty(propertyName, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number))
        {
            return number;
        }

        throw new InvalidDataException($"Benchmarks[{index}] ('{fullName}'): '{propertyName}' is missing or not a number");
    }

    /// <summary>
    /// Reads <c>Memory.BytesAllocatedPerOperation</c> from a benchmark element, or <c>null</c> when absent.
    /// </summary>
    /// <param name="benchmark">A single element of the <c>Benchmarks</c> array.</param>
    /// <returns>Allocated bytes per operation, or <c>null</c> if the report does not contain it.</returns>
    private static long? ReadAllocatedBytes(JsonElement benchmark)
    {
        if (!benchmark.TryGetProperty("Memory", out var memory) || memory.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!memory.TryGetProperty("BytesAllocatedPerOperation", out var bytes) || bytes.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return bytes.GetInt64();
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException"><paramref name="artifactsDirectory"/> is <c>null</c>, empty, or whitespace.</exception>
    /// <exception cref="DirectoryNotFoundException">The artifacts directory does not exist.</exception>
    /// <exception cref="FileNotFoundException">The directory holds no <c>*-report-full.json</c> file. See <see cref="IBenchmarkReportParser.ParseDirectoryAsync"/>.</exception>
    /// <exception cref="InvalidDataException">A report file is malformed; the message names the file.</exception>
    public Task<IReadOnlyList<BenchmarkResult>> ParseDirectoryAsync(string artifactsDirectory, CancellationToken cancellationToken = default)
    {
        // Validate synchronously so bad arguments throw at the call site, not inside the returned Task.
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactsDirectory);

        return ParseDirectoryCoreAsync(artifactsDirectory, cancellationToken);
    }

    /// <summary>
    /// Parses a validated artifacts directory. See <see cref="ParseDirectoryAsync"/>.
    /// </summary>
    private async Task<IReadOnlyList<BenchmarkResult>> ParseDirectoryCoreAsync(string artifactsDirectory, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(artifactsDirectory))
        {
            throw new DirectoryNotFoundException($"Benchmark artifacts directory not found: '{artifactsDirectory}'");
        }

        var reportFiles = Directory.EnumerateFiles(artifactsDirectory, ReportFilePattern, SearchOption.TopDirectoryOnly)
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToList();

        if (reportFiles.Count == 0)
        {
            throw new FileNotFoundException(BuildNoReportsMessage(artifactsDirectory), artifactsDirectory);
        }

        var results = new List<BenchmarkResult>();
        var seenFullNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var reportFile in reportFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using var stream = new FileStream(reportFile, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
            IReadOnlyList<BenchmarkResult> parsed;
            try
            {
                parsed = await ParseCoreAsync(stream, cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidDataException($"Report '{Path.GetFileName(reportFile)}': {ex.Message}", ex);
            }

            foreach (var result in parsed)
            {
                // The first occurrence wins; later duplicates of the same benchmark are ignored.
                if (seenFullNames.Add(result.FullName))
                {
                    results.Add(result);
                }
            }
        }

        return results;
    }

    /// <summary>
    /// Builds the error message for a directory that holds no report files.
    /// </summary>
    /// <param name="artifactsDirectory">The directory that was searched.</param>
    /// <returns>A message naming the directory and pattern, with a hint about the parent artifacts folder when a <c>results</c> subfolder holds reports.</returns>
    private static string BuildNoReportsMessage(string artifactsDirectory)
    {
        var message = $"No '{ReportFilePattern}' files found in '{artifactsDirectory}'. " +
            "Run the benchmarks with '--exporters json' and pass the 'results' folder that BenchmarkDotNet writes under '--artifacts', not the folder above it.";

        var resultsDirectory = Path.Combine(artifactsDirectory, "results");
        if (Directory.Exists(resultsDirectory)
            && Directory.EnumerateFiles(resultsDirectory, ReportFilePattern, SearchOption.TopDirectoryOnly).Any())
        {
            message += $" Report files were found in '{resultsDirectory}', so the path passed is probably the parent artifacts folder; use '{resultsDirectory}' instead.";
        }

        return message;
    }
}
