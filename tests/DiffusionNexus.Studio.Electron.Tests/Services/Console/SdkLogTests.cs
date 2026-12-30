using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Services.Console;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Serilog;
using Serilog.Core;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Console;

/// <summary>What the Installer SDK writes for itself, as lines of Studio's log (#133). With a logger of the test's own, never the process's.</summary>
public sealed class SdkLogTests : IDisposable
{
    private readonly TestLog _log = new();
    private readonly Logger _root;
    private readonly ILogger _sdk;

    public SdkLogTests()
    {
        _root = SdkLog.LoggerInto(new SdkLog(_log, _log.Log));
        _sdk = _root.ForContext(Constants.SourceContextPropertyName, "DiffusionNexus.Installer.SDK.Catalog.FileCatalog");
    }

    public void Dispose() => _root.Dispose();

    [Fact]
    public void ALine_IsFixedWords_AndWhatTheSdkSaidIsItsDetail()
    {
        _sdk.Error(new IOException("inner words"), "Catalog at {Path} is unreadable", @"X:\secret name");
        _sdk.Warning("Skipped {Name}", "secret name");

        _log.Log.Lines.Select(l => (l.Level, l.Source, l.Message)).Should().Equal(
            (LineLevel.Error, "FileCatalog", "The Installer SDK reported an error."), (LineLevel.Warning, "FileCatalog", "The Installer SDK reported a warning."));
        _log.Log.Lines.Select(l => l.Detail).Should().Equal(
            "Catalog at \"X:\\secret name\" is unreadable\nSystem.IO.IOException: inner words", "Skipped \"secret name\"");
    }

    [Fact]
    public void WhatIsNoWarning_IsLeftOut()
    {
        _sdk.Debug("Reading catalog");
        _sdk.Information("Catalog loaded");

        _log.Log.Lines.Should().BeEmpty();
    }

    [Fact]
    public void AKey_IsNotInTheDetail()
    {
        _log.Secrets.Register("my-plain-key");

        _sdk.Warning("Asked with {Key}", "my-plain-key");

        _log.Log.Lines.Single().Detail.Should().Be("Asked with \"***\"");
    }

    // The History tab looks again whenever the user comes back to the window.
    [Fact]
    public void TheSameWarningAgain_DoesNotCountUp_AndIsStillThere()
    {
        for (var i = 0; i < 3; i++) _sdk.Warning(new IOException("denied"), "Could not list {Folder}", @"X:\a");
        _sdk.Warning(new IOException("denied"), "Could not list {Folder}", @"X:\b");
        _sdk.Warning(new IOException("not ready"), "Could not list {Folder}", @"X:\a");

        _log.Log.Warnings.Should().Be(3, "another folder and another reason are news");
        _log.Log.Lines.Where(l => l.Level == LineLevel.Debug).Select(l => l.Message).Should().Equal(
            "The Installer SDK reported the same warning again.", "The Installer SDK reported the same warning again.");
        _log.Log.Lines.Where(l => l.Level == LineLevel.Debug).Should().OnlyContain(l => l.Detail!.Contains("denied"), "a new day's file may hold only these");
    }

    // Whoever clears the console and tries again looks for the reason.
    [Fact]
    public void AfterTheConsoleWasCleared_TheSameWarningIsAWarningAgain()
    {
        _sdk.Warning("Could not list");
        _log.Log.Clear();

        for (var i = 0; i < 2; i++) _sdk.Warning("Could not list");

        _log.Log.Lines.Select(l => l.Level).Should().Equal(LineLevel.Warning, LineLevel.Debug);
    }

    [Fact]
    public void AWarningWhoseExceptionCannotSayWhatItIs_IsStillThere()
    {
        _sdk.Warning(new Unprintable(), "Could not list");

        _log.Log.Lines.Single().Level.Should().Be(LineLevel.Warning);
    }

    private sealed class Unprintable : Exception
    {
        public override string Message => throw new InvalidOperationException();
    }

    [Fact]
    public void AnErrorAgain_IsAnErrorAgain()
    {
        for (var i = 0; i < 2; i++) _sdk.Error("Failed");

        _log.Log.Errors.Should().Be(2);
    }

    [Fact]
    public void WarningsThatAreRemembered_AreBounded()
    {
        var sdk = new SdkLog(_log, _log.Log);
        using var root = SdkLog.LoggerInto(sdk);

        for (var i = 0; i < 1000; i++) root.Warning("Number {Number}", i);

        sdk.Kept.Should().BeInRange(1, 200);
        _log.Log.Warnings.Should().Be(1000);
    }
}
