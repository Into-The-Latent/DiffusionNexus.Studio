using DiffusionNexus.Studio.Core.Logging;
using FluentAssertions;
using Microsoft.Extensions.Logging;

namespace DiffusionNexus.Studio.Tests.Support;

/// <summary>
/// The log as the app has it, in memory only, for the tests of what a feature writes (#99). One file for all test projects: the others link it.
/// </summary>
internal sealed class TestLog : ILoggerFactory
{
    private readonly StudioLogProvider _provider;

    public TestLog() => _provider = new StudioLogProvider(Log, Secrets, TimeProvider.System);

    public StudioLog Log { get; } = new();

    public LogSecrets Secrets { get; } = new();

    public ILogger<T> For<T>() => new Logger<T>(this);

    public ILogger CreateLogger(string categoryName) => _provider.CreateLogger(categoryName);

    public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

    public void Dispose()
    {
    }

    public IEnumerable<string> Messages => Log.Lines.Select(l => l.Message);

    /// <summary>The one line whose message matches the pattern ("The library: done in *").</summary>
    public LogLine Line(string pattern)
    {
        Messages.Should().ContainMatch(pattern);
        return Log.Lines.Where(l => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, l.Message)).Should().ContainSingle(pattern).Subject;
    }

    /// <summary>The rule of every line: SFW mode shows the message, so no name, path or foreign text is in one.</summary>
    public void NoMessageHolds(params string[] names)
    {
        Messages.Should().NotBeEmpty();
        foreach (var message in Messages)
            message.Should().NotContainAny(names).And.NotContain(@":\").And.NotContain("://");
    }
}
