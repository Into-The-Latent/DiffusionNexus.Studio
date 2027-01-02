using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Catalog;
using DiffusionNexus.Studio.Engine.Machine;
using DiffusionNexus.Studio.Engine.Programs;
using Microsoft.Extensions.Logging;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Engine.Installing;

/// <summary>
/// Every try to install the engine, or a program of the user's (#190), as a run in the install history that Studio and the Easy Workload Installer share (#131). The history never throws, and a
/// run it cannot record does nothing: no installation depends on it.
/// </summary>
/// <param name="app">Studio, as the history's rows name it.</param>
internal sealed class EngineHistory(IInstallHistory history, InstallRunApp app, LogSecrets secrets, TimeProvider clock)
{
    /// <summary>What the run is called when the catalog could not say it.</summary>
    internal const string NoName = "Studio Engine";

    /// <param name="entry">Null: the catalog does not know the engine, or was not asked yet.</param>
    /// <param name="isModelOnly">The engine was complete before, and only its model is fetched again.</param>
    public EngineRecord Begin(EngineEntry? entry, string folder, bool isModelOnly, DateTimeOffset since)
    {
        var kind = isModelOnly ? InstallRunKind.ModelDownload : InstallRunKind.Install;
        return Begin(kind, entry?.Configuration, entry?.Catalog, folder, EngineFolder.Comfy(folder), since);
    }

    /// <summary>A program of the user's (#190).</summary>
    /// <param name="repository">Where in its folder the program itself is.</param>
    public EngineRecord Begin(ProgramEntry entry, string folder, string repository, DateTimeOffset since) =>
        Begin(InstallRunKind.Install, entry.Configuration, entry.Catalog, folder, repository, since);

    private EngineRecord Begin(InstallRunKind kind, InstallationConfiguration? configuration, string? catalog, string folder, string repository, DateTimeOffset since) =>
        new(kind, repository, secrets, clock, history.Begin(new InstallRunStart
        {
            App = app,
            Kind = kind,
            WorkloadName = configuration?.Name is { Length: > 0 } name ? name : NoName,
            WorkloadId = configuration?.Id,
            SoftwareType = configuration?.Repository.Type.ToString(),
            TargetFolder = folder,
            StartedAt = since,
            Catalog = catalog,
        }));
}

/// <summary>
/// One try in the history. Without an <see cref="End"/> the history shows it as "Did not finish" once Studio is gone. Everything in it goes through
/// <see cref="LogSecrets"/>: another app shows it, and the user may send it to somebody.
/// </summary>
internal sealed class EngineRecord(InstallRunKind kind, string repository, LogSecrets secrets, TimeProvider clock, IInstallRun run)
{
    private const string ReadyText = "Studio's engine is ready.";

    // The lines of a detail stand under their message.
    private static readonly string UnderIt = Environment.NewLine + "    ";

    private readonly List<InstallReportEntry> _rows = [];

    /// <summary>A line of the SDK or of a program it runs, as it comes.</summary>
    public void Add(SdkLogLevel level, string line)
    {
        var lines = EngineOutput.Lines(line);
        if (lines.Count > 0) run.AppendLog(clock.GetLocalNow(), level, secrets.Redact(string.Join(UnderIt, lines)));
    }

    public void Report(InstallReportEntry row)
    {
        row = row with { PlannedOperation = secrets.Redact(row.PlannedOperation), Comment = secrets.Redact(row.Comment) };
        lock (_rows) _rows.Add(row);
    }

    /// <summary>What Studio does itself, without the SDK.</summary>
    public void Report(int step, InstallReportOutcome outcome, string? comment) => Report(new InstallReportEntry
    {
        PlannedOperation = EngineInstaller.StepNames[step - 1],
        Category = step == 6 ? InstallReportCategory.Model : InstallReportCategory.Step,
        Outcome = outcome,
        Comment = comment ?? "",
    });

    public void Done(string text = ReadyText) => End(InstallationResult.Success(text));

    public void Stopped(string reason) => End(InstallationResult.Cancelled(reason));

    /// <summary>It went wrong, and the SDK has reported where.</summary>
    public void Failed(string reason) => End(InstallationResult.Failure(ForTheLog(reason)));

    /// <param name="step">The one this try was at; null: it had begun none.</param>
    public void Failed(int? step, string reason)
    {
        reason = ForTheLog(reason);
        if (step is { } at && !(at is >= 2 and <= 5 && IsToldBySdk()))
        {
            // Its own work was done, and then something else of it went wrong.
            lock (_rows) _rows.RemoveAll(r => r.PlannedOperation == EngineInstaller.StepNames[at - 1]);
            Report(at, InstallReportOutcome.Failed, reason);
        }

        End(InstallationResult.Failure(reason), hasBegun: step is not null);
    }

    // Whoever reads the history has the run's log at hand, perhaps days later or in the other app, and not Studio's Console of that time.
    private static string ForTheLog(string reason) => reason.Replace("he Console says", "he log says", StringComparison.Ordinal).Replace("he console shows", "he log shows", StringComparison.Ordinal);

    // What stopped the SDK is no warning in its report; a part that captions need may be one there.
    private bool IsToldBySdk()
    {
        lock (_rows) return _rows.Exists(r => r.Outcome == InstallReportOutcome.Failed && (!r.IsWarning || SdkSteps.IsFatal(r)));
    }

    private void End(InstallationResult result, bool hasBegun = true)
    {
        List<InstallReportEntry> rows;
        lock (_rows) rows = [.. _rows];

        // The heading and what it stands for are the SDK's words, so that both apps say the same about the same end.
        var verdict = InstallRunHeadline.For(kind, result, rows);
        run.Complete(new InstallRunEnd
        {
            Outcome = verdict.Outcome,
            Headline = verdict.Headline,
            Message = secrets.Redact(result.Message),
            OutcomeText = secrets.Redact($"{verdict.Headline}: {result.Message}"),
            EndedAt = clock.GetLocalNow(),

            // Before the first step it may be somebody else's: that is why Studio did not begin.
            RepositoryPath = hasBegun && Directory.Exists(repository) ? repository : null,
            Report = rows,
        });
    }

    /// <summary>A log whose lines go to <paramref name="log"/> and into the run's log as well, there with their details.</summary>
    public ILogger With(ILogger log) => new Both(log, this);

    private void Add(LogLevel level, LogNote note)
    {
        var text = string.Join('\n', new[] { note.Message, note.Detail, note.Exception?.ToString() }.Where(t => !string.IsNullOrWhiteSpace(t)));
        run.AppendLog(clock.GetLocalNow(), level switch
        {
            LogLevel.Critical or LogLevel.Error => SdkLogLevel.Error,
            LogLevel.Warning => SdkLogLevel.Warning,
            LogLevel.Information => SdkLogLevel.Info,
            _ => SdkLogLevel.Debug,
        }, secrets.Redact(text).ReplaceLineEndings(UnderIt));
    }

    private sealed class Both(ILogger log, EngineRecord record) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => log.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            log.Log(logLevel, eventId, state, exception, formatter);
            if (state is LogNote note) record.Add(logLevel, note);
        }
    }
}
