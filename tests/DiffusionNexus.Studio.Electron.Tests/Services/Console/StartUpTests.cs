using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Console;

/// <summary>What Program.cs does for the log (#99), on a log file in a temp folder.</summary>
public sealed class StartUpTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"dn-studio-start-{Guid.NewGuid():N}");
    private readonly TestLog _log = new();
    private readonly LogFile _file;
    private readonly UncaughtErrors _uncaught;
    private readonly ServiceProvider _services;

    public StartUpTests()
    {
        _file = new LogFile(_log.Log, _folder, TimeProvider.System);
        _uncaught = new UncaughtErrors(_log.For<UncaughtErrors>(), _file);
        _services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(_log).AddSingleton(_file).AddSingleton(_uncaught).AddSingleton(TimeProvider.System)
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        _uncaught.Dispose();
        _file.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string Written()
    {
        using var stream = new FileStream(Directory.GetFiles(_folder).Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(stream).ReadToEnd();
    }

    [Fact]
    public void BeginLog_StartsTheFile_AndSaysTheVersionAndTheFolder()
    {
        StartUp.BeginLog(_services, @"X:\data of somebody");
        _file.Flush();

        var line = _log.Line("DiffusionNexus Studio * is starting");
        (line.Level, line.Source, line.Detail).Should().Be((LineLevel.Info, "StartUp", @"Data folder: X:\data of somebody"));
        line.Message.Should().Contain(AppVersion.Display);
        _log.NoMessageHolds("somebody");
        Written().Should().StartWith("===== DiffusionNexus Studio " + AppVersion.Display).And.Contain("is starting");
    }

    [Fact]
    public async Task APartOfTheStart_SaysHowItEnded()
    {
        var began = false;
        var running = new TaskCompletionSource();
        var part = StartUp.RunAsync(_services, "Reading the list", () => { began = true; return running.Task; });
        began.Should().BeTrue("it begins on the caller's thread, as it did before it was logged");
        _log.Line("Reading the list: started").Level.Should().Be(LineLevel.Debug);
        running.SetResult();
        await part;
        await StartUp.RunAsync(_services, "Tidying", () => throw new IOException(@"X:\secret name.png"));
        await StartUp.RunAsync(_services, "Bringing over", () => Task.FromCanceled(new CancellationToken(true)));

        _log.Line("Reading the list: done in * s").Level.Should().Be(LineLevel.Info);
        _log.Line("Tidying: failed after * s").Should().Match<LogLine>(l => l.Level == LineLevel.Error && l.Detail!.Contains(@"X:\secret name.png"));
        _log.Line("Bringing over: stopped after * s").Level.Should().Be(LineLevel.Info);
        _log.NoMessageHolds("secret");
    }

    // Studio may be gone right after the handler: the file has the line before it returns.
    [Fact]
    public void AnErrorNobodyCaught_IsInTheFileAtOnce()
    {
        StartUp.BeginLog(_services, @"X:\data");

        // So much waits that the background alone would not be done when the handler returns.
        for (var i = 0; i < 60_000; i++) _log.Log.Add(DateTimeOffset.UtcNow, LineLevel.Info, "Before", "x", "detail");

        _uncaught.OnUnhandled(null, new UnhandledExceptionEventArgs(new InvalidOperationException(@"broke at X:\secret name.png"), isTerminating: true));

        // Read first: every other check gives the background time.
        var written = Written();
        _log.Line("An error nobody caught ends Studio.").Level.Should().Be(LineLevel.Error);
        _log.NoMessageHolds("secret");
        written.Should().Contain("ERR [UncaughtErrors] An error nobody caught ends Studio.").And.Contain(@"    System.InvalidOperationException: broke at X:\secret name.png");
    }

    [Fact]
    public void AnErrorOfWorkNobodyWaitedFor_IsWrittenAndChangesNothingElse()
    {
        StartUp.BeginLog(_services, @"X:\data");
        for (var i = 0; i < 60_000; i++) _log.Log.Add(DateTimeOffset.UtcNow, LineLevel.Info, "Before", "x", "detail");
        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new IOException(@"X:\secret name.png")));

        _uncaught.OnUnobserved(null, args);

        var written = Written();
        args.Observed.Should().BeFalse();
        written.Should().Contain("ERR [UncaughtErrors] Work in the background failed, and nobody waited for it.").And.Contain(@"X:\secret name.png");
        _log.NoMessageHolds("secret");
    }
}
