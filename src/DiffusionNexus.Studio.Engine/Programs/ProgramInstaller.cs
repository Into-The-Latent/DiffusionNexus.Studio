using System.Globalization;
using System.Text.RegularExpressions;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Engine.Installing;
using DiffusionNexus.Studio.Engine.Machine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Studio.Engine.Programs;

/// <param name="takeNewPath">Hears that a setup program of Windows' may have run.</param>
internal sealed partial class ProgramInstaller(
    IProgramSdk sdk, InstallTurn turn, EngineHistory history, TimeProvider clock, Action? takeNewPath = null, ILogger<ProgramInstaller>? logger = null) : IProgramInstaller
{
    internal const string TakenText = "There is something in its folder by now. Studio installs only into an empty one.";
    internal const string NoFolderText = "Its folder could not be made. The console shows why.";
    internal const string UnknownText = "This Studio does not know the program any more. Take this one off the list and choose another.";
    internal const string StoppedText = "The installation was stopped.";
    internal const string HeldText = "Another program uses a file in its folder. Nothing was deleted; the Console says which file.";

    private readonly Action _takeNewPath = takeNewPath ?? FreshPath.Take;
    private readonly ILogger _log = logger ?? NullLogger<ProgramInstaller>.Instance;

    // ---------- one run ----------

    public async Task<ProgramEnd> RunAsync(ProgramOrder order, ProgramReports reports, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(reports);

        IDisposable mine;
        try
        {
            mine = await turn.TakeAsync(order.Name, reports.WaitsFor, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new ProgramEnd(reports.IsAppEnding() ? ProgramOutcome.Cut : ProgramOutcome.Stopped, null, []);
        }

        using (mine) return await Task.Run(() => RunAloneAsync(order, reports, ct), CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<ProgramEnd> RunAloneAsync(ProgramOrder order, ProgramReports reports, CancellationToken ct)
    {
        var all = _log.Step("Installing a program", LogText.List([order.Name, order.Folder]), clock, LogLevel.Information);
        EngineRecord? record = null;
        try
        {
            if ((await sdk.ProgramsAsync(ct).ConfigureAwait(false)).FirstOrDefault(p => p.Configuration.Id == order.ProgramId) is not { } entry) return Failed(UnknownText, "the catalog has no such entry");
            if (File.Exists(order.Folder) || EngineFolder.HoldsSomething(order.Folder)) return Failed(TakenText, "its folder holds something");

            if (MakeFolder(order.Folder, reports) is { } problem) return Failed(NoFolderText, "its folder could not be made", problem);

            var repository = Path.Combine(order.Folder, entry.Kind.Repository);
            record = history.Begin(entry, order.Folder, repository, clock.GetLocalNow());
            var words = "";
            List<InstallReportEntry> rows = [];
            var result = await sdk.InstallProgramAsync(entry, order.Folder, order.IsForProcessor, Follow, Keep, Print, ct).ConfigureAwait(false);
            _takeNewPath();

            ct.ThrowIfCancellationRequested();
            if (!result.IsSuccess)
            {
                Print(SdkLogLevel.Error, result.Message);
                return Failed($"{(words.Length > 0 ? words : "The installation")} did not work. The console shows why.", $"at “{words}”", result.Message);
            }

            // The SDK calls it a success also when a part is missing that it takes for unimportant.
            var look = InstallationFolder.Look(order.Folder);
            if (look.Kind != entry.Kind.Kind || !look.CanStart)
                return Failed($"The installation came to its end, but {entry.Kind.Name} is not complete. The console shows what was said.", "there is nothing to start in its folder");

            List<string> missing;
            lock (rows) missing = [.. rows.Where(r => r.Outcome == InstallReportOutcome.Failed).Select(ProgramSteps.MissingOf).Distinct(StringComparer.Ordinal)];
            if (missing.Count > 0) _log.Warning($"{LogText.Count(missing.Count, "part", "parts")} of a new program could not be installed", LogText.List(missing));
            all.Done(detail: LogText.List([order.Name, order.Folder, entry.Catalog]));
            record.Done($"{entry.Kind.Name} is ready.");
            return new ProgramEnd(ProgramOutcome.Done, null, missing);

            void Follow(InstallationProgress progress)
            {
                // It says once more that it is through with all of them.
                if (progress.StepIndex >= progress.TotalSteps) return;

                _takeNewPath();
                var step = new ProgramStep(ProgramSteps.Of(progress.CurrentStep, entry.Kind.Name), progress.StepIndex + 1, progress.TotalSteps);
                words = step.Words;
                var line = $"Step {Number(step.Number)} of {Number(step.Of)}: {step.Words}";
                _log.Info($"Installing a program: {char.ToLowerInvariant(line[0])}{line[1..]}");
                Print(SdkLogLevel.Info, $"=== {clock.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}  {line}");
                reports.Step(step);
            }

            void Keep(InstallReportEntry row)
            {
                lock (rows) rows.Add(row);
                record!.Report(row);
            }

            void Print(SdkLogLevel level, string line)
            {
                reports.Line(line);
                record!.Add(level, line);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // No end in the history then: it would say that the user stopped it. It finds out by itself that Studio is gone.
            var isCut = reports.IsAppEnding();
            all.Stopped(isCut ? "Studio is closing" : null, order.Name);
            if (!isCut) record?.Stopped(StoppedText);
            return new ProgramEnd(isCut ? ProgramOutcome.Cut : ProgramOutcome.Stopped, null, []);
        }
        catch (Exception ex)
        {
            return Failed("The installation ended with an error. The Console says which.", null, exception: ex);
        }

        ProgramEnd Failed(string reason, string? result, string? why = null, Exception? exception = null)
        {
            reports.Line(reason);
            all.Failed(exception, LogText.List([order.Name, order.Folder, .. why is null ? Array.Empty<string>() : [why]]), result);
            record?.Failed(reason);
            return new ProgramEnd(ProgramOutcome.Failed, reason, []);
        }
    }

    /// <summary>Makes it and tells what Windows knows it by, before anything is in it.</summary>
    /// <returns>What went wrong; null: nothing.</returns>
    private static string? MakeFolder(string folder, ProgramReports reports)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            reports.Line(ex.Message);
            return ex.Message;
        }

        try
        {
            reports.Made(FileIdentity.OfFolder(folder));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nobody has noted whose it is, so nobody could ever take it away.
            TryDeleteEmpty(folder);
            reports.Line(ex.Message);
            return ex.Message;
        }
    }

    private static void TryDeleteEmpty(string folder)
    {
        try
        {
            Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An empty folder harms nobody.
        }
    }

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    // ---------- what it left ----------

    public Task<ProgramLeftover?> LookAsync(string folder, FileIdentity identity, DateTimeOffset end, CancellationToken ct = default) => Task.Run(() =>
    {
        if (Left(folder, identity) is not { } there) return null;

        long bytes = 0;
        var newer = 0;
        List<string> names = [];
        foreach (var file in EngineFolder.Files(there))
        {
            ct.ThrowIfCancellationRequested();
            bytes += EngineFolder.Bytes(file);

            // A file that was copied keeps its date; when it came here is another one.
            if (file.LastWriteTimeUtc <= end.UtcDateTime && file.CreationTimeUtc <= end.UtcDateTime) continue;

            newer++;
            if (names.Count < 5) names.Add(Path.GetRelativePath(there, file.FullName));
        }

        return new ProgramLeftover(there, bytes, newer, names);
    }, ct);

    public Task<string?> RemoveAsync(string folder, FileIdentity identity) => Task.Run(async () =>
    {
        if (Left(folder, identity) is not { } there) return null;

        var step = _log.Step("Removing an installation that did not come to its end", there, clock);
        var away = there;
        if (!IsAway(there))
        {
            away = AwayOf(folder);
            try
            {
                // First its name: Windows refuses that while a program has a file in it open or works in it, and then nothing is deleted at all.
                Directory.Move(there, away);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var held = EngineFolder.Held(there);
                step.Failed(detail: LogText.List(held.Count > 0 ? held : [there, ex.Message]), result: "another program uses a file of it");
                return HeldText;
            }
        }

        foreach (var kind in Enum.GetValues<InstallationKind>().Select(ProgramKind.Of).OfType<ProgramKind>())
            await sdk.ForgetSafeDirectoryAsync(Path.Combine(folder, kind.Repository), CancellationToken.None).ConfigureAwait(false);

        var kept = EngineFolder.Delete(away);
        if (kept.Count == 0)
        {
            step.Done(detail: folder);
            return null;
        }

        step.Failed(detail: LogText.List(kept), result: $"{LogText.Count(kept.Count, "file", "files")} stayed");
        return $"Windows kept a part of it. Try it again in a moment, or delete the folder yourself: {away}";
    });

    /// <summary>Where it is: at its place, or beside it under the name a removal gave it that was cut off. Null: nowhere.</summary>
    private static string? Left(string folder, FileIdentity identity)
    {
        if (!Path.IsPathFullyQualified(folder) || Path.GetPathRoot(folder) == folder) return null;
        if (Directory.Exists(folder) && FileIdentity.OfFolder(folder) == identity) return folder;

        try
        {
            return Path.GetDirectoryName(folder) is { } place && Directory.Exists(place)
                ? Directory.EnumerateDirectories(place, $"{Path.GetFileName(folder)}.deleting-*").FirstOrDefault(d => IsAway(d) && FileIdentity.OfFolder(d) == identity)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string AwayOf(string folder)
    {
        for (var number = 1; ; number++)
        {
            var away = $"{folder}.deleting-{Number(number)}";
            if (!Path.Exists(away)) return away;
        }
    }

    private static bool IsAway(string folder) => AwayEnd().IsMatch(folder);

    [GeneratedRegex(@"\.deleting-[0-9]+$")]
    private static partial Regex AwayEnd();
}
