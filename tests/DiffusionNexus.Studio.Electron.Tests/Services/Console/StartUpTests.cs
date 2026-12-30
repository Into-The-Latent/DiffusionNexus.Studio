using System.Runtime.Versioning;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Electron.Tests.Support;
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
    private readonly DiffusionNexus.Studio.Electron.Tests.Support.ManualClock _clock = new(new DateTimeOffset(2026, 12, 23, 14, 0, 0, TimeSpan.Zero));

    // Ends a test that would hang. No test counts on it: how busy the PC is must not matter.
    private static readonly TimeSpan Guard = TimeSpan.FromMinutes(2);

    private LogFile _file = null!;
    private UncaughtErrors _uncaught = null!;
    private SdkLog _sdk = null!;
    private ServiceProvider _services = null!;

    public StartUpTests() => Build(new LogFileOptions { InBackground = false });

    private void Build(LogFileOptions options)
    {
        _file = new LogFile(_log.Log, _log.Secrets, _folder, TimeProvider.System, options);
        _uncaught = new UncaughtErrors(_log.For<UncaughtErrors>(), _file, _clock);
        _sdk = new SdkLog(_log, _log.Log);
        _services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(_log).AddSingleton(_log.Secrets).AddSingleton(_file).AddSingleton(_uncaught).AddSingleton(_sdk).AddSingleton(TimeProvider.System)
            .BuildServiceProvider();
    }

    public void Dispose()
    {
        _sdk.Dispose();
        _uncaught.Dispose();
        _file.Dispose();
        _file.Background?.Wait(Guard);
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string Written()
    {
        // The folder is there a moment before the file.
        if (!Directory.Exists(_folder) || Directory.GetFiles(_folder) is not [var file]) return "";

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(stream).ReadToEnd();
    }

    [Fact]
    public void BeginLog_StartsTheFile_AndSaysTheVersionAndTheFolder()
    {
        StartUp.BeginLog(_services, @"X:\data of somebody", ["/electronPort=8000", "/electronAuthToken=s3cr3t-token-016"]);
        _log.For<StartUpTests>().Info("Refused", "by s3cr3t-token-016");
        _file.Flush();

        var line = _log.Line("DiffusionNexus Studio * is starting");
        (line.Level, line.Source, line.Detail).Should().Be((LineLevel.Info, "StartUp", @"Data folder: X:\data of somebody"));
        line.Message.Should().Contain(AppVersion.Display);
        _log.NoMessageHolds("somebody");
        _log.Line("Refused").Detail.Should().Be("by ***", "Electron's token is on the command line");
        Written().Should().StartWith("===== DiffusionNexus Studio " + AppVersion.Display).And.Contain("is starting");
    }

    // The other tests find it open already (OwnSdkLog); the app does not.
    [Fact]
    public void BeginLog_SetsTheLogTheSdkWritesInto()
    {
        Serilog.Log.Logger = Serilog.Core.Logger.None;
        try
        {
            StartUp.BeginLog(_services, @"X:\data", []);
            Serilog.Log.Logger.Should().NotBeSameAs(Serilog.Core.Logger.None);

            Serilog.Log.Warning("Said by the SDK");
            _log.Log.Lines.Should().ContainSingle(l => l.Detail == "Said by the SDK").Which.Source.Should().Be("SDK");
        }
        finally
        {
            SdkLog.Open();
        }
    }

    // #133: the History tab then says "Nothing has been run yet.", and only the log can say why. In this class, because the SDK has one log for the whole process
    // and only these tests begin it.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task TheSdksHistory_ThatCannotBeRead_IsAWarningWithItsReason()
    {
        StartUp.BeginLog(_services, @"X:\data", []);
        var history = Path.Combine(_folder, "history of somebody");
        Directory.CreateDirectory(history);

        using (var denied = DeniedFolder.Create(history))
        {
            denied.Should().NotBeNull("without it this test proves nothing");
            (await new FileInstallHistory(new InstallHistoryOptions { Folder = history }).ListAsync()).Should().BeEmpty();
        }

        var line = _log.Log.Lines.Single(l => l.Detail?.Contains(history) == true);
        (line.Level, line.Source, line.Message).Should().Be((LineLevel.Warning, "FileInstallHistory", "The Installer SDK reported a warning."));
        line.Detail.Should().StartWith("Could not list the history folder").And.Contain("System.UnauthorizedAccessException: ");
        _log.NoMessageHolds("somebody");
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

        _log.Line("Reading the list: finished in * s").Level.Should().Be(LineLevel.Info);
        _log.Line("Tidying: failed after * s").Should().Match<LogLine>(l => l.Level == LineLevel.Error && l.Detail!.Contains(@"X:\secret name.png"));
        _log.Line("Bringing over: stopped after * s").Level.Should().Be(LineLevel.Info);
        _log.NoMessageHolds("secret");
    }

    // Both subscriptions, through .NET itself.
    [Fact]
    public async Task Listen_HearsWhatNobodyCaught_UntilItIsDisposed()
    {
        _uncaught.Listen();
        LetGoOfAFailedTask();

        // Its own error: .NET tells this listener of what other tests left behind, too.
        bool IsHeard() => _log.Log.Lines.Any(l => l.Message.StartsWith("Work in") && l.Detail!.Contains("made-up, nobody waits"));
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !IsHeard() && clock.Elapsed < Guard;)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(20);
        }

        IsHeard().Should().BeTrue();

        System.Runtime.ExceptionServices.ExceptionHandling.RaiseAppDomainUnhandledExceptionEvent(new InvalidOperationException("made-up, nobody caught"));
        _log.Log.Lines.Should().ContainSingle(l => l.Message.StartsWith("An error nobody caught")).Which.Detail.Should().Contain("made-up, nobody caught");

        _uncaught.Dispose();
        _log.Log.Clear();
        System.Runtime.ExceptionServices.ExceptionHandling.RaiseAppDomainUnhandledExceptionEvent(new InvalidOperationException("after the end"));
        _log.Messages.Should().NotContain(m => m.StartsWith("An error nobody caught"));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void LetGoOfAFailedTask() => _ = Task.FromException(new IOException("made-up, nobody waits"));
    }

    // A library that fails in a loop: one line, and a minute later how many there were.
    [Fact]
    public void TheSameErrorOfWorkNobodyWaitedFor_IsWrittenOnceAMinute_WithHowManyWereLeftOut()
    {
        void Fail(string message) => _uncaught.OnUnobserved(null, new UnobservedTaskExceptionEventArgs(new AggregateException(new IOException(message))));
        for (var i = 0; i < 13; i++) Fail("the bridge is gone");
        Fail("another reason");
        _uncaught.OnUnobserved(null, new UnobservedTaskExceptionEventArgs(new AggregateException(new InvalidOperationException("the bridge is gone"))));
        const string message = "Work in the background failed, and nobody waited for it.";
        _log.Messages.Should().Equal(message, message, message);

        _clock.Advance(TimeSpan.FromSeconds(59));
        Fail("the bridge is gone");
        _log.Messages.Should().HaveCount(3);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Fail("the bridge is gone");
        Fail("another reason");
        Fail("another reason");
        _log.Messages.Skip(3).Should().Equal(message + " Left out since the last line: 13 more like it.", message);

        _clock.Advance(TimeSpan.FromMinutes(1));
        Fail("the bridge is gone");
        _log.Messages.Last().Should().Be(message, "none was left out meanwhile");
    }

    // Errors with a number of their own in the text must not pile up in memory; each is still written.
    [Fact]
    public void ManyDifferentErrors_AreEachWritten()
    {
        for (var i = 0; i < 250; i++)
            _uncaught.OnUnobserved(null, new UnobservedTaskExceptionEventArgs(new AggregateException(new IOException($"request {i} failed"))));

        _log.Log.Warnings.Should().Be(250);
        _uncaught.Kept.Should().Be(100);
    }

    [Fact]
    public void WhenThereAreTooMany_TheOldestIsForgotten()
    {
        void Fail(int i)
        {
            _uncaught.OnUnobserved(null, new UnobservedTaskExceptionEventArgs(new AggregateException(new IOException($"request {i} failed"))));
            _clock.Advance(TimeSpan.FromMilliseconds(10));
        }

        // Number 57 first, and the others in no order either.
        foreach (var i in Enumerable.Range(0, 100).Select(i => (i * 37 + 57) % 100)) Fail(i);
        Fail(100);
        _log.Log.Warnings.Should().Be(101);

        foreach (var i in Enumerable.Range(0, 101).Where(i => i != 57)) Fail(i);
        _log.Log.Warnings.Should().Be(101, "all of these are known");
        Fail(57);
        _log.Log.Warnings.Should().Be(102, "that one was the oldest");
    }

    private sealed class Mute : Exception
    {
        public override string Message => throw new InvalidOperationException("made-up");
    }

    // It is asked on the finalizer thread: an error there would end Studio.
    [Fact]
    public void AnErrorThatCannotSayItsMessage_IsWrittenAllTheSame()
    {
        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new Mute()));

        _uncaught.Invoking(u => u.OnUnobserved(null, args)).Should().NotThrow();
        _uncaught.OnUnobserved(null, args);

        _log.Log.Warnings.Should().Be(1);
        _log.Log.Lines[0].Detail.Should().NotBeNullOrEmpty();
    }

    // Studio may be gone right after the handler: the file has the line before it returns.
    [Fact]
    public void AnErrorNobodyCaught_IsInTheFileAtOnce()
    {
        // Without a background only the handler itself can have written it.
        StartUp.BeginLog(_services, @"X:\data", []);

        _uncaught.OnUnhandled(null, new UnhandledExceptionEventArgs(new InvalidOperationException(@"broke at X:\secret name.png"), isTerminating: true));

        var written = Written();
        _log.Line("An error nobody caught ends Studio.").Level.Should().Be(LineLevel.Error);
        _log.NoMessageHolds("secret");
        written.Should().Contain("ERR [UncaughtErrors] An error nobody caught ends Studio.").And.Contain(@"    System.InvalidOperationException: broke at X:\secret name.png");
    }

    [Fact]
    public async Task WorkNobodyWaitedFor_IsAWarning_AndIsWrittenSoonWithoutHoldingAnybodyUp()
    {
        Build(new LogFileOptions { Interval = TimeSpan.FromHours(1) });
        StartUp.BeginLog(_services, @"X:\data", []);
        var args = new UnobservedTaskExceptionEventArgs(new AggregateException(new IOException(@"X:\secret name.png")));

        _uncaught.OnUnobserved(null, args);

        args.Observed.Should().BeFalse();

        // Not by the counts: .NET tells this listener of what other tests left behind, too.
        _log.Log.Lines.Single(l => l.Detail?.Contains("secret name") == true).Level.Should().Be(LineLevel.Warning, "nothing the user asked for failed");
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !Written().Contains("secret name") && clock.Elapsed < Guard;) await Task.Delay(20);
        Written().Should().Contain("WRN [UncaughtErrors] Work in the background failed, and nobody waited for it.").And.Contain(@"X:\secret name.png");
        _log.NoMessageHolds("secret");
    }
}
