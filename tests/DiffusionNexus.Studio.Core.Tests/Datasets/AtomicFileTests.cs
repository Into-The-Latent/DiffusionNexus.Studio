using DiffusionNexus.Studio.Core.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets;

/// <summary>The whole-or-nothing write; durable for the downloads' list (#43), the default for the dataset files.</summary>
public sealed class AtomicFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-studio-atomic-{Guid.NewGuid():N}");

    public AtomicFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WriteAllText_WritesTheWholeText_AndLeavesNothingBeside(bool durable)
    {
        var path = Path.Combine(_dir, "list.json");
        File.WriteAllText(path, "old");

        AtomicFile.WriteAllText(path, "{\"jobs\":[\"ü\"]}", durable);

        File.ReadAllText(path).Should().Be("{\"jobs\":[\"ü\"]}");
        File.ReadAllBytes(path).Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, "no byte order mark, as before");
        Directory.GetFiles(_dir).Select(Path.GetFileName).Should().Equal("list.json");
    }

    [Fact]
    public void WriteAllText_Durable_WhenTheTargetIsHeld_KeepsTheOldFile()
    {
        var path = Path.Combine(_dir, "list.json");
        File.WriteAllText(path, "old");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var act = () => AtomicFile.WriteAllText(path, "new", durable: true);
            act.Should().Throw<Exception>().Where(ex => ex is IOException || ex is UnauthorizedAccessException);
        }

        File.ReadAllText(path).Should().Be("old");
        Directory.GetFiles(_dir).Select(Path.GetFileName).Should().Equal("list.json");
    }
}
