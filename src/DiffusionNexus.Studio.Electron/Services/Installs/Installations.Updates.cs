using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Core.Installations.Updating;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Training;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>What is new for the installations, and bringing them up to date (#169).</summary>
public sealed partial class Installations
{
    // Whoever asks for it himself may have a slow line: without an answer there is no update.
    private static readonly TimeSpan LookLimit = TimeSpan.FromMinutes(2), AskedLimit = TimeSpan.FromMinutes(30), NewsAreGoodFor = TimeSpan.FromMinutes(10), LookedFor = TimeSpan.FromMinutes(1);

    // All of it under _gate.
    private readonly Dictionary<string, UpdateRun> _updates = [];

    // Of an earlier Studio, which was closed meanwhile: its git or pip goes on to its end.
    private readonly HashSet<string> _updatesLeft = [];
    private readonly Dictionary<string, UpdateFinding> _news = [];
    private readonly Dictionary<string, long> _newsAt = [];
    private readonly Dictionary<string, NewsLook> _newsAsked = [];

    // What "Check for updates" has answered. It is no news about the program itself, so it goes again and leaves that as it was.
    private readonly Dictionary<string, (string What, long At)> _looked = [];

    public Task LookForUpdatesAsync()
    {
        List<Installation> due;
        lock (_gate)
        {
            due = [.. _current.Rows.Where(r => r.IsInstalled && !r.IsMissing && r.State != ProgramState.Updating && InstallationUpdater.Knows(r.Installation.Kind) && !IsUpdated(r.Installation)
                && !(_newsAt.TryGetValue(r.Installation.Id, out var at) && _clock.GetElapsedTime(at) < NewsAreGoodFor)).Select(r => r.Installation)];
        }

        return Task.WhenAll(due.Select(i => NewsAsync(i, isFetched: false)));
    }

    public async Task CheckForUpdatesAsync(string id)
    {
        if (Current.Rows.FirstOrDefault(r => r.Installation.Id == id) is not { IsInstalled: true, State: not ProgramState.Updating, Installation: var installation } || !InstallationUpdater.Knows(installation.Kind)) return;

        Say("Looking for updates…");
        var news = await NewsAsync(installation, isFetched: false, isAskedFor: true).ConfigureAwait(false);
        Say(news.Problem ?? news.Finding?.Summary ?? "It is up to date.");

        void Say(string what)
        {
            lock (_gate)
            {
                if (_updates.ContainsKey(id)) return;

                _looked[id] = (what, _clock.GetTimestamp());
            }

            Publish();
            LookLater();
        }
    }

    public async Task UpdateAsync(string id, string? agreed = null)
    {
        Installation? installation;
        var run = new UpdateRun(_clock.GetTimestamp());
        Task looks;
        lock (_gate)
        {
            installation = _current.Rows.FirstOrDefault(r => r.Installation.Id == id && r.CanUpdate)?.Installation;
            if (installation is null || _asked.ContainsKey(id) || !_updates.TryAdd(id, run)) return;

            _said.Remove(id);
            _looked.Remove(id);
            _failed.Remove(id);

            // Two gits in one folder are in each other's way, also those of two entries of the list.
            var asked = LooksAt(installation).ToList();
            foreach (var look in asked) _ = look.Stop.CancelAsync();
            looks = Task.WhenAll(asked.Select(l => l.Answer));
        }

        Publish();
        var detail = $"{installation.Name}\n{installation.Folder}";
        var (said, hasFailed) = ("", true);
        try
        {
            await looks.ConfigureAwait(false);
            await InTurnAsync(async () =>
            {
                await AskAsync(isWhole: true).ConfigureAwait(false);
                if (WhyNoUpdate(installation) is { } why) throw new UpdateProblemException(why);

                // What is there is of the program's last run.
                Directory.CreateDirectory(_outputs);
                TakeAway(FileOf(id));
            }).ConfigureAwait(false);

            _log.Info("The update of an installation began.", detail);
            said = await Task.Run(() => _updater.UpdateAsync(installation, agreed, FileOf(id), OnStep, run.Stop.Token)).ConfigureAwait(false);
            hasFailed = false;
            _log.Info("An installation was updated.", $"{detail}\n{said}");
        }
        catch (OperationCanceledException)
        {
            (said, hasFailed) = (await Task.Run(() => UpdateState.IsUnfinished(installation)).ConfigureAwait(false) ? "The update was stopped in the middle. It may not start before it is updated again." : "The update was stopped. It can be done again.", false);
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
        // Its version, and that of another entry of the same place.
        List<Installation> there;
        lock (_gate) there = [.. _list.Where(i => i.Id != installation.Id && InstallationUpdater.Knows(i.Kind) && IsSamePlace(i, installation)).Prepend(installation)];
        LookAtFolders(there);
        await LookAsync().ConfigureAwait(false);
        await Task.WhenAll(there.Select(i => NewsAsync(i, isFetched: true))).ConfigureAwait(false);
    }

    private async Task StopUpdateAsync(string id)
    {
        UpdateRun? run;
        Installation? installation;
        lock (_gate)
        {
            installation = _list.FirstOrDefault(i => i.Id == id);
            if (_updates.TryGetValue(id, out run))
            {
                // Not by ending its programs: new code is never put in place by half.
                run.IsStopping = true;
                _ = run.Stop.CancelAsync();
            }
            else run = null;
        }

        Publish();
        if (run is not null || installation is null) return;

        // One of an earlier Studio. The same holds for it: in a few seconds the code is there, and then nobody goes on with the rest anyway.
        if (await Task.Run(() => !UpdateState.IsPlacingCode(installation) && _programs.End(InstallationUpdater.JobOf(id))).ConfigureAwait(false)) await LookAsync().ConfigureAwait(false);
    }

    // It has to be as it was when nobody uses it: files that are open cannot be replaced, and a training would go on with half of the new code.
    private string? WhyNoUpdate(Installation installation)
    {
        if (_programs.IsRunning(InstallationUpdater.JobOf(installation.Id))) return "An update of it is still at work.";

        // The Python whose packages would be changed may lie outside its folder, and run there.
        IReadOnlyList<string> folders = [.. InstallationFolder.ProgramFolders(installation), .. UpdateState.PythonFolder(installation) is { } python ? new[] { python } : []];
        var runs = _programs.RunningFrom(folders).Count > 0;
        bool hasOwnToolkit;
        lock (_gate)
        {
            runs |= _list.Any(i => IsSamePlace(i, installation) && (_mine.ContainsKey(i.Id) || _asked.ContainsKey(i.Id) || _restarting.Contains(i.Id)));
            if (_list.Any(i => i.Id != installation.Id && (_updates.ContainsKey(i.Id) || _updatesLeft.Contains(i.Id)) && IsSamePlace(i, installation))) return "Something else in its folder is being updated.";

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

    // Under _gate.
    private IEnumerable<NewsLook> LooksAt(Installation installation) => _newsAsked.Values.Where(l => IsSamePlace(l.Installation, installation));

    private Task<News> NewsAsync(Installation installation, bool isFetched, bool isAskedFor = false)
    {
        lock (_gate)
        {
            if (_newsAsked.TryGetValue(installation.Id, out var asked))
            {
                if (!isAskedFor) return asked.Answer;

                asked.Limit = AskedLimit;
                if (asked.HasBegun) asked.Stop.CancelAfter(asked.Limit);
                return asked.Answer;
            }

            if (IsUpdated(installation)) return Task.FromResult(new News(null, "It is being updated right now."));

            // One after the other where two entries lead to one place.
            var before = LooksAt(installation).Select(l => l.Answer).ToList();
            var look = new NewsLook(installation, new CancellationTokenSource(Timeout.InfiniteTimeSpan, _clock)) { Limit = isAskedFor ? AskedLimit : LookLimit };
            look.Answer = Task.Run(async () =>
            {
                await Task.WhenAll(before).ConfigureAwait(false);
                lock (_gate)
                {
                    look.HasBegun = true;
                    look.Stop.CancelAfter(look.Limit);
                }

                return await AskForNewsAsync(installation, isFetched, look.Stop).ConfigureAwait(false);
            });
            _newsAsked[installation.Id] = look;
            _newsAt[installation.Id] = _clock.GetTimestamp();
            return look.Answer;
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
            bool isUpdated;
            lock (_gate) isUpdated = IsUpdated(installation);
            var why = ex switch
            {
                OperationCanceledException when isUpdated => "It is being updated right now.",
                OperationCanceledException => "It took too long to ask what is new. Try again later.", UpdateProblemException => ex.Message, _ => $"It could not be told what is new: {ex.Message}"
            };
            news = new News(null, why);
            _log.Debug("Studio could not tell what is new for an installation.", $"{installation.Name}\n{installation.Folder}\n{why}\n{(ex as UpdateProblemException)?.Words}".TrimEnd());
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

    private sealed class NewsLook(Installation installation, CancellationTokenSource stop)
    {
        public Installation Installation => installation;

        public CancellationTokenSource Stop => stop;

        public Task<News> Answer { get; set; } = null!;

        public TimeSpan Limit { get; set; }

        public bool HasBegun { get; set; }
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
