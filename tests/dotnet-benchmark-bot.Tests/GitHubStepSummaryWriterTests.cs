namespace DotnetBenchmarkBot.Tests;

public class GitHubStepSummaryWriterTests
{
    [Fact]
    public async Task AppendAsync_CalledTwice_AppendsBothChunksInOrder()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        try
        {
            var writer = new GitHubStepSummaryWriter(path);

            await writer.AppendAsync("## First");
            await writer.AppendAsync("## Second\n");

            Assert.Equal("## First\n## Second\n", await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AppendAsync_NewFile_WritesUtf8WithoutByteOrderMark()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".md");
        try
        {
            var writer = new GitHubStepSummaryWriter(path);

            await writer.AppendAsync("é");

            Assert.Equal(new byte[] { 0xC3, 0xA9, 0x0A }, await File.ReadAllBytesAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Constructor_EmptyPath_Throws()
    {
        Assert.Throws<ArgumentException>(() => new GitHubStepSummaryWriter(" "));
    }
}
