using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>What is new for the installations, and bringing them up to date (#169).</summary>
public sealed partial class Installations
{
    private static readonly TimeSpan LookLimit = TimeSpan.FromMinutes(2), NewsAreGoodFor = TimeSpan.FromMinutes(10);

    // All of it under _gate.
    private readonly Dictionary<string, UpdateRun> _updates = [];

    // Of an earlier Studio, which was closed meanwhile: its git or pip goes on to its end.
    private readonly HashSet<string> _updatesLeft = [];
    private readonly Dictionary<string, UpdateFinding> _news = [];
    private readonly Dictionary<string, long> _newsAt = [];
    private readonly Dictionary<string, (Task<News> Answer, CancellationTokenSource Stop)> _newsAsked = [];

    public Task LookForUpdatesAsync()
    {
        List<Installation> due;
        lock (_gate)
        {
            due = [.. _current.Rows.Where(r => !r.IsMissing && r.State != ProgramState.Updating && InstallationUpdater.Knows(r.Installation.Kind)
                && !(_newsAt.TryGetValue(r.Installation.Id, out var at) && _clock.GetElapsedTime(at) < NewsAreGoodFor)).Select(r => r.Installation)];
        }

        return Task.WhenAll(due.Select(i => NewsAsync(i, isFetched: false)));
    }

    public async Task CheckForUpdatesAsync(string id)
    {
        if (Current.Rows.FirstOrDefault(r => r.Installation.Id == id) is not { State: not ProgramState.Updating, Installation: var installation } || !InstallationUpdater.Knows(installation.Kind)) return;

        Say("Looking for updates…");
        var news = await NewsAsync(installation, isFetched: false).ConfigureAwait(false);
        Say(news.Problem ?? news.Finding?.Summary ?? "It is up to date.");

        void Say(string what)
        {
            lock (_gate)
            {
                if (_updates.ContainsKey(id)) return;

                (_said[id], _saidAt[id]) = (what, _clock.GetTimestamp());
            }

            Publish();
        }
    }

    public async Task UpdateAsync(string id, string? agreed = null)
    {
        Installation? installation;
        var run = new UpdateRun(_clock.GetTimestamp());
        Task? look = null;
        lock (_gate)
        {
            installation = _current.Rows.FirstOrDefault(r => r.Installation.Id == id && r.CanUpdate)?.Installation;
            if (installation is null || _asked.ContainsKey(id) || !_updates.TryAdd(id, run)) return;

            _said.Remove(id);
            _failed.Remove(id);

            // Two gits in one folder are in each other's way.
            if (_newsAsked.TryGetValue(id, out var asked))
            {
                _ = asked.Stop.CancelAsync();
                look = asked.Answer;
            }
        }

        Publish();
        var detail = $"{installation.Name}\n{installation.Folder}";
        var (said, hasFailed) = ("", true);
        try
        {
            if (look is not null) await look.ConfigureAwait(false);
            await InTurnAsync(async () =>
            {
                await AskAsync(isWhole: true).ConfigureAwait(false);
                if (WhyNoUpdate(installation) is { } why) throw new UpdateProblemException(why);

                // What is there is of the program's last run.
                Directory.CreateDirectory(_outputs);
                File.Delete(FileOf(id));
            }).ConfigureAwait(false);

            _log.Info("The update of an installation began.", detail);
            said = await Task.Run(() => _updater.UpdateAsync(installation, agreed, FileOf(id), OnStep, run.Stop.Token)).ConfigureAwait(false);
            hasFailed = false;
            _log.Info("An installation was updated.", $"{detail}\n{said}");
        }
        catch (OperationCanceledException)
        {
            (said, hasFailed) = ("The update was stopped. It can be done again.", false);
            _log.Info("The update of an installation was stopped.", detail);
        }
        catch (Exception ex)
        {
            said = ex is UpdateProblemException ? ex.Message : $"It could not be updated: {ex.Message}";
            _log.Warning("An installation could not be updated.", $"{detail}\n{said}", ex);
        }

        lock (_gate)
        {
            _updates.Remove(id);
            _said[id] = said;
            if (hasFailed) _failed.Add(id);
        }

        await AfterUpdateAsync(installation).ConfigureAwait(false);

        void OnStep(string words)
        {
            lock (_gate) run.Step = words;
            _log.Info($"The update of an installation: {words}.", detail);
            Publish();
        }
    }

    private async Task AfterUpdateAsync(Installation installation)
    {
        // Its version.
        LookAtFolders([installation]);
        await LookAsync().ConfigureAwait(false);
        await NewsAsync(installation, isFetched: true).ConfigureAwait(false);
    }

    private async Task StopUpdateAsync(string id)
    {
        UpdateRun? run;
        lock (_gate)
        {
            if (_updates.TryGetValue(id, out run))
            {
                // Not by ending its programs: new code is never put in place by half.
                run.IsStopping = true;
                _ = run.Stop.CancelAsync();
            }
            else run = null;
        }

        Publish();
        if (run is null && await Task.Run(() => _programs.End(InstallationUpdater.JobOf(id))).ConfigureAwait(false)) await LookAsync().ConfigureAwait(false);
    }

    // It has to be as it was when nobody uses it: files that are open cannot be replaced, and a training would go on with half of the new code.
    private string? WhyNoUpdate(Installation installation)
    {
        if (_programs.IsRunning(InstallationUpdater.JobOf(installation.Id))) return "An update of it is still at work.";

        var folders = InstallationFolder.ProgramFolders(installation);
        var runs = _programs.RunningFrom(folders).Count > 0;
        bool hasOwnToolkit;
        lock (_gate)
        {
            runs |= _list.Any(i => IsSamePlace(i, installation) && (_mine.ContainsKey(i.Id) || _asked.ContainsKey(i.Id) || _restarting.Contains(i.Id)));
            if (_updates.Keys.Any(id => id != installation.Id && _list.FirstOrDefault(i => i.Id == id) is { } other && IsSamePlace(other, installation))) return "Something else in its folder is being updated.";

            hasOwnToolkit = _list.Any(i => i.Kind == InstallationKind.AiToolkit && _mine.ContainsKey(i.Id));
        }

        if (runs) return "A program runs from its folder, so nothing was updated. Close it first.";

        // Studio's own has the address: then it is not this one.
        return installation.Kind == InstallationKind.AiToolkit && !hasOwnToolkit && _pages.IsTaken(AiToolkitClient.Address)
            ? "An AI-Toolkit is running that was started outside Studio. It may be this one, so nothing was updated. Close it first." : null;
    }

    private static bool IsSamePlace(Installation a, Installation b) => FolderPaths.Same(a.Folder, b.Folder) || FolderPaths.IsInside(a.Folder, b.Folder) || FolderPaths.IsInside(b.Folder, a.Folder);

    // Under _gate. Also by another entry of the list, whose folder holds this one's.
    private bool IsUpdated(Installation installation) =>
        (_updates.Count > 0 || _updatesLeft.Count > 0) && _list.Any(i => (_updates.ContainsKey(i.Id) || _updatesLeft.Contains(i.Id)) && IsSamePlace(i, installation));

    private void LookForUpdateLeft(Installation installation)
    {
        if (!InstallationUpdater.Knows(installation.Kind)) return;

        var isThere = _programs.IsRunning(InstallationUpdater.JobOf(installation.Id));
        lock (_gate)
        {
            if (isThere && !_updates.ContainsKey(installation.Id)) _updatesLeft.Add(installation.Id);
            else if (_updatesLeft.Remove(installation.Id)) _ = Task.Run(() => AfterUpdateAsync(installation));
        }
    }

    private Task<News> NewsAsync(Installation installation, bool isFetched)
    {
        lock (_gate)
        {
            if (_newsAsked.TryGetValue(installation.Id, out var asked)) return asked.Answer;

            var stop = new CancellationTokenSource(LookLimit, _clock);
            var answer = Task.Run(() => AskForNewsAsync(installation, isFetched, stop));
            _newsAsked[installation.Id] = (answer, stop);
            _newsAt[installation.Id] = _clock.GetTimestamp();
            return answer;
        }
    }

    // Never throws: nobody waits for it when the page is opened. That there is no network is no fault either.
    private async Task<News> AskForNewsAsync(Installation installation, bool isFetched, CancellationTokenSource stop)
    {
        News news;
        try
        {
            news = new News(await _updater.LookAsync(installation, isFetched, stop.Token).ConfigureAwait(false), null);
        }
        catch (Exception ex)
        {
            var why = ex switch
            {
                OperationCanceledException => "It could not be told in two minutes what is new. Try again later.", UpdateProblemException => ex.Message, _ => $"It could not be told what is new: {ex.Message}"
            };
            news = new News(null, why);
            _log.Debug("Studio could not tell what is new for an installation.", $"{installation.Name}\n{installation.Folder}\n{why}");
        }

        lock (_gate)
        {
            _newsAsked.Remove(installation.Id);
            stop.Dispose();

            // What was known stays when nothing new could be learnt.
            if (news is { Problem: null, Finding: { } finding }) _news[installation.Id] = finding;
            else if (news.Problem is null) _news.Remove(installation.Id);
        }

        Publish();
        return news;
    }

    private sealed record News(UpdateFinding? Finding, string? Problem);

    private sealed class UpdateRun(long since)
    {
        public long Since => since;

        public CancellationTokenSource Stop { get; } = new();

        public string? Step { get; set; }

        public bool IsStopping { get; set; }
    }
}
