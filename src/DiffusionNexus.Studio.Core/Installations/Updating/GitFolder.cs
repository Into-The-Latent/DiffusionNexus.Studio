using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>An installation's own git. It throws nothing of the user's away: where his changes are in the way, git refuses and that is said.</summary>
internal sealed partial class GitFolder(string folder, IUpdateTools tools)
{
    // It asks nobody for a password: there is no window to ask in. Its messages are read, so they come in English.
    private static readonly Dictionary<string, string?> Variables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GIT_TERMINAL_PROMPT"] = "0", ["GCM_INTERACTIVE"] = "Never", ["GIT_LFS_SKIP_SMUDGE"] = "1", ["LC_ALL"] = "C.UTF-8", ["GIT_DIR"] = null, ["GIT_WORK_TREE"] = null, ["GIT_INDEX_FILE"] = null
    };

    // What is being moved, in git's own folder: written before, and gone when all of it is in place or as it was.
    internal const string MoveMark = "diffusion-nexus-code-pending.json";

    private const string NotInPlace = "The new code could not be put in place, so everything is as it was. Close what uses its folder, then try again.";

    // What git leaves in its own folder while the user is in the middle of something.
    private static readonly string[] Unfinished = ["MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "rebase-merge", "rebase-apply"];

    public string Folder => folder;

    /// <summary>The first of these folders that came with git.</summary>
    /// <exception cref="UpdateProblemException">None did.</exception>
    public static GitFolder Of(IEnumerable<string?> folders, IUpdateTools tools) =>
        RootOf(folders) is { } folder
            ? new GitFolder(folder, tools)
            : throw new UpdateProblemException("It did not come with git, so Studio cannot update it.");

    public static string? RootOf(IEnumerable<string?> folders) => folders.OfType<string>().FirstOrDefault(f => Path.Combine(f, ".git") is var git && (Directory.Exists(git) || File.Exists(git)));

    /// <summary>Git's own folder, where no file is the user's. It may lie elsewhere, and a file in its place says where.</summary>
    public static string OwnFolderOf(string root)
    {
        var git = Path.Combine(root, ".git");
        const string Says = "gitdir:";
        return LineOf(git) is { } line && line.StartsWith(Says, StringComparison.Ordinal) ? Path.GetFullPath(line[Says.Length..].Trim(), root) : git;
    }

    /// <summary>New code is being put in place, or that was ended in the middle.</summary>
    public static bool IsMoving(string root) => File.Exists(Path.Combine(OwnFolderOf(root), MoveMark));

    public string OwnFolder { get; } = OwnFolderOf(folder);

    // Of a second working copy: where the branches of all of them are.
    private string CommonFolder => LineOf(Path.Combine(OwnFolder, "commondir")) is { Length: > 0 } common ? Path.GetFullPath(common, OwnFolder) : OwnFolder;

    private string Mark => Path.Combine(OwnFolder, MoveMark);

    private static string? LineOf(string file)
    {
        try { return File.Exists(file) ? File.ReadLines(file).FirstOrDefault()?.Trim() : null; }
        catch (Exception ex) when (AtomicFile.IsIo(ex)) { return null; }
    }

    /// <summary>What its makers have published by now. Only "origin": another address the user has added says nothing about what is newest.</summary>
    /// <param name="isShown">Whether the console shows it.</param>
    public async Task FetchAsync(bool isShown, CancellationToken cancellationToken)
    {
        // A branch that is gone may be in the way of a new one. And nothing of git's goes on behind it: its locks could not be told from those of the fetch.
        string[] arguments = ["-c", "gc.auto=0", "-c", "maintenance.auto=false", "fetch", "origin", "--tags", "--force", "--prune"];
        var since = DateTime.UtcNow - TimeSpan.FromSeconds(2);
        ToolAnswer answer;
        try
        {
            answer = await FetchOnceAsync().ConfigureAwait(false);

            // Git does not always say that it was a lock.
            if (!answer.IsGood && TakeLocksAway(IsOld) > 0) answer = await FetchOnceAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TakeLocksAway(l => l.LastWriteTimeUtc >= since);
            throw;
        }

        if (!answer.IsGood) throw new UpdateProblemException(IsLocked(answer) || Locks().Count > 0 ? GitAtWork : "The newest code could not be fetched. Is the internet there?") { Words = WordsOf(answer) };

        Task<ToolAnswer> FetchOnceAsync() => isShown ? RunAsync(arguments, cancellationToken) : AskAsync(cancellationToken, arguments);
    }

    /// <summary>The branch it follows; of one that is on none, the usual one of its makers.</summary>
    public async Task<string> BranchAsync(CancellationToken cancellationToken)
    {
        if (await TextAsync(cancellationToken, "symbolic-ref", "--short", "-q", "HEAD").ConfigureAwait(false) is { } own)
            return await HasAsync(own, cancellationToken).ConfigureAwait(false) ? own : throw new UpdateProblemException("Its makers do not have the branch it is on, so Studio cannot tell what is new.");

        const string Origin = "origin/";
        if (await TextAsync(cancellationToken, "symbolic-ref", "--short", "-q", "refs/remotes/origin/HEAD").ConfigureAwait(false) is { } head && head.StartsWith(Origin, StringComparison.Ordinal)
            && await HasAsync(head[Origin.Length..], cancellationToken).ConfigureAwait(false)) return head[Origin.Length..];

        foreach (var usual in new[] { "main", "master" })
        {
            if (await HasAsync(usual, cancellationToken).ConfigureAwait(false)) return usual;
        }

        // A copy of one release alone knows no branch.
        foreach (var usual in new[] { "main", "master" })
        {
            if ((await AskAsync(cancellationToken, "fetch", "origin", $"+refs/heads/{usual}:refs/remotes/origin/{usual}").ConfigureAwait(false)).IsGood) return usual;
        }

        throw new UpdateProblemException("Studio cannot tell which branch of it is the newest.");
    }

    public async Task<int> BehindAsync(string branch, CancellationToken cancellationToken) =>
        int.TryParse(await TextAsync(cancellationToken, "rev-list", "--count", $"HEAD..refs/remotes/origin/{branch}").ConfigureAwait(false), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count
            : throw new UpdateProblemException("Git could not tell how much is new.");

    /// <summary>Forward to what was fetched. Seconds, on this PC alone, and never ended in the middle: half the files would be new.</summary>
    public async Task ForwardAsync(string branch)
    {
        var target = $"refs/remotes/origin/{branch}";
        if (await TextAsync(CancellationToken.None, "symbolic-ref", "--short", "-q", "HEAD").ConfigureAwait(false) is not null)
        {
            await MoveAsync(target, "merge", "--ff-only", "--no-autostash", "--no-overwrite-ignore", target).ConfigureAwait(false);
            return;
        }

        // On no branch: the user's own one of that name may be older than what is there now. So never to it first, or a second step that is refused leaves the older code.
        if (await CommitAsync($"refs/heads/{branch}").ConfigureAwait(false) is not null && !(await AskAsync(CancellationToken.None, "merge-base", "--is-ancestor", $"refs/heads/{branch}", target).ConfigureAwait(false)).IsGood) throw HasItsOwn();

        await CheckItsHistoryAsync(CancellationToken.None).ConfigureAwait(false);
        await MoveAsync(target, "checkout", "--no-overwrite-ignore", "-B", branch, target).ConfigureAwait(false);
    }

    public Task CheckoutAsync(string tag) => MoveAsync($"refs/tags/{tag}", "-c", "advice.detachedHead=false", "checkout", "--no-overwrite-ignore", $"refs/tags/{tag}");

    /// <summary>It has commits nobody has published: to go to another place would leave them behind.</summary>
    public async Task CheckItsHistoryAsync(CancellationToken cancellationToken)
    {
        if (await AskAsync(cancellationToken, "for-each-ref", "--count=1", "--contains", "HEAD", "refs/remotes/origin", "refs/tags").ConfigureAwait(false) is { IsGood: true } answer && answer.Output.Trim().Length == 0) throw HasItsOwn();
    }

    // ---------- new code, all of it or nothing ----------

    /// <summary>What is going to change. Files the user has changed are not in it: git refuses then.</summary>
    /// <param name="Missing">Of the files that change, those the user has deleted.</param>
    private sealed record Move(string From, string To, IReadOnlyList<string> Replaced, IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Missing)
    {
        public IReadOnlyList<string> All => [.. Replaced, .. Added, .. Removed];

        /// <summary>The files that are there when it is done, or when it is taken back.</summary>
        public IReadOnlyList<string> Present(bool isNew) => isNew ? [.. Replaced, .. Added] : [.. Replaced.Concat(Removed).Except(Missing)];

        // "Nodes.py" that becomes "nodes.py" is one file for Windows.
        public IReadOnlyList<string> Absent(bool isNew) => isNew ? Without(Removed, Added) : [.. Without(Added, Removed), .. Missing];

        private static IReadOnlyList<string> Without(IReadOnlyList<string> files, IReadOnlyList<string> others) => [.. files.Except(others, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Git ends in the middle in two ways (a file that is held, a full drive). "merge" leaves the files it has written already and says that nothing has moved; "checkout" goes on, leaves the old file where
    /// it is and says that all is well. The next update would take either for changes of the user's, for ever. So Studio knows before which files are his, and looks at the others itself.
    /// </summary>
    private async Task MoveAsync(string target, params string[] how)
    {
        if (await CommitAsync("HEAD").ConfigureAwait(false) is not { } from || await CommitAsync(target).ConfigureAwait(false) is not { } to) throw new UpdateProblemException("Git could not tell where its code stands. Nothing was changed.");
        if (Unfinished.Any(u => Path.Exists(Path.Combine(OwnFolder, u)))) throw new UpdateProblemException("A merge or rebase of your own is not finished in this copy, so nothing was changed. Finish it or take it back first.");

        var move = from == to ? null : await PlanAsync(from, to).ConfigureAwait(false);
        if (move is not null)
        {
            tools.Step("Putting the new code in place");
            CheckThatNothingIsHeld(move);
            try { AtomicFile.WriteAllText(Mark, JsonSerializer.Serialize(move), durable: true); }
            catch (Exception ex) when (AtomicFile.IsIo(ex)) { throw new UpdateProblemException("Studio could not write into its git folder, so nothing was changed.", ex); }
        }

        ToolAnswer? answer = null;
        Exception? fault = null;
        try { answer = await RunAsync(how, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) { fault = ex; }

        // By where it is, never by the exit code alone: a hook that fails after it, or a fault of Studio's own, changes nothing about the code.
        var isNew = move is null ? answer?.IsGood == true : await CommitAsync("HEAD").ConfigureAwait(false) == to;
        if (move is not null)
        {
            if (!(isNew && await IsWholeAsync(move).ConfigureAwait(false)) && !await SettleAsync(move, isNew).ConfigureAwait(false)) throw HalfNew(fault);

            Forget();
        }

        if (isNew) return;
        if (fault is UpdateProblemException) throw fault;
        throw fault is null ? Judged(answer!) : new UpdateProblemException("The new code could not be put in place, so everything is as it was. Try again in a moment.", fault);
    }

    /// <summary>Brings to its end, or takes back, what a move that was ended in the middle has left: whichever git says. Before anything else of an update.</summary>
    public async Task MendAsync()
    {
        TakeLocksAway(IsOld);
        if (!File.Exists(Mark)) return;

        try
        {
            // Of the git that was ended: nobody else would take it away. Without the record it may be of an editor that waits for the user's words.
            var @lock = new FileInfo(Path.Combine(OwnFolder, "index.lock"));
            if (@lock.Exists && IsOld(@lock)) @lock.Delete();

            if (JsonSerializer.Deserialize<Move>(await File.ReadAllTextAsync(Mark).ConfigureAwait(false)) is { } move && await CommitAsync("HEAD").ConfigureAwait(false) is var head && (head == move.From || head == move.To)
                && !await SettleAsync(move, isNew: head == move.To).ConfigureAwait(false)) throw HalfNew(null);
        }
        catch (JsonException)
        {
            // It was ended while it was written: nothing had been moved yet.
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            throw HalfNew(ex);
        }

        Forget();
    }

    private async Task<Move> PlanAsync(string from, string to)
    {
        var mine = await FilesAsync("diff", "--name-only", "--no-renames", "-z", "HEAD").ConfigureAwait(false);
        var staged = await FilesAsync("diff", "--name-only", "--no-renames", "-z", "--cached", "HEAD").ConfigureAwait(false);

        // What is a repository of its own inside it is not git's to change here.
        var all = await FilesAsync("diff", "--name-status", "--no-renames", "--ignore-submodules=all", "-z", from, to).ConfigureAwait(false);
        if (mine is null || staged is null || all is null) throw new UpdateProblemException("Git could not tell which files are new. Nothing was changed.");

        // "M", "main.py", "A", "new.py", …
        var changes = all.Chunk(2).Where(c => c.Length == 2).ToList();
        var gone = mine.Except(staged).Where(f => !Path.Exists(PathOf(f))).ToHashSet();
        var others = mine.Except(gone).ToHashSet();

        // What git was told not to look at is in none of its lists, and a change in it is the user's all the same.
        if (await FilesAsync("ls-files", "-v", "-z").ConfigureAwait(false) is not { } kept) throw new UpdateProblemException("Git could not tell which files are new. Nothing was changed.");
        var unseen = kept.Where(k => k.Length > 2 && (k[0] == 'S' || char.IsAsciiLetterLower(k[0]))).Select(k => k[2..]).Intersect(changes.Select(c => c[1])).Where(f => File.Exists(PathOf(f))).ToList();
        if (unseen.Count > 0)
        {
            var different = await DifferentAsync(from).ConfigureAwait(false) ?? throw new UpdateProblemException("Git could not tell which files are new. Nothing was changed.");
            if (unseen.Where(different.Contains).ToList() is { Count: > 0 } his) throw IsChanged(his);
        }

        List<string> removed = [.. Of("D")], added = [.. changes.Where(c => c[0] == "A").Select(c => c[1])];
        return new Move(from, to, [.. changes.Where(c => c[0] is not ("A" or "D")).Select(c => c[1]).Where(f => !others.Contains(f))],
            [.. added.Where(f => !File.Exists(PathOf(f)) || removed.Contains(f, StringComparer.OrdinalIgnoreCase))], removed, [.. changes.Select(c => c[1]).Where(gone.Contains)]);

        IEnumerable<string> Of(string what) => changes.Where(c => c[0] == what).Select(c => c[1]).Where(f => !others.Contains(f));
    }

    // Git finds it only when it has changed others already. To be renamed to its own name, a file needs what git needs. Any other error says nothing about git: a drive of another kind may not know how to do that.
    private void CheckThatNothingIsHeld(Move move)
    {
        foreach (var path in move.Replaced.Concat(move.Removed).Select(PathOf).Where(File.Exists))
        {
            try
            {
                AtomicFile.Patiently(() =>
                {
                    try { File.Move(path, path); }
                    catch (IOException ex) when ((ex.HResult & 0xFFFF) is not (SharingViolation or LockViolation)) { }
                });
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                tools.Tell($"{path}: {ex.Message}");
                throw new UpdateProblemException(NotInPlace, ex);
            }
        }
    }

    // Git's own look at it, which is quick.
    private async Task<bool> IsWholeAsync(Move move) =>
        await FilesAsync("diff", "--name-only", "--no-renames", "-z", "HEAD").ConfigureAwait(false) is { } changed && !changed.Intersect(move.All).Any() && !move.Absent(isNew: true).Any(f => File.Exists(PathOf(f)));

    /// <summary>Makes its files those of the commit git stands at.</summary>
    /// <param name="isNew">That is the new one.</param>
    /// <returns>False: not all of it is right. What is neither old nor new is the user's, and is left as it is.</returns>
    private async Task<bool> SettleAsync(Move move, bool isNew)
    {
        var (at, other) = isNew ? (move.To, move.From) : (move.From, move.To);
        if (await DifferentAsync(at).ConfigureAwait(false) is not { } different || await DifferentAsync(other).ConfigureAwait(false) is not { } fromOther) return false;

        var before = move.Present(!isNew).ToHashSet();
        List<string> back = [], away = [];
        foreach (var file in move.Present(isNew).Where(different.Contains)) if (await IsGitsAsync(file).ConfigureAwait(false)) back.Add(file);
        foreach (var file in move.Absent(isNew).Where(f => File.Exists(PathOf(f)))) if (await IsGitsAsync(file).ConfigureAwait(false)) away.Add(file);

        var isRight = true;
        foreach (var file in away)
        {
            try
            {
                AtomicFile.Patiently(() => File.Delete(PathOf(file)));
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                isRight = false;
                tools.Tell(ex.Message);
            }
        }

        // Git would take the whole folder away for a file of that name, and with it what the user has put there.
        foreach (var file in back.Where(f => Directory.Exists(PathOf(f)) && Directory.EnumerateFiles(PathOf(f), "*", SearchOption.AllDirectories).Any()).ToList())
        {
            isRight = false;
            back.Remove(file);
            tools.Tell($"{PathOf(file)}: there are other files in it.");
        }

        foreach (var some in back.Chunk(50)) isRight &= await DoAsync(["--literal-pathspecs", "checkout", "HEAD", "--", .. some]).ConfigureAwait(false);

        // What git has written down about them, too: else a file that is not there counts as deleted by the user.
        if (await FilesAsync("diff", "--name-only", "--no-renames", "-z", "--cached", "HEAD").ConfigureAwait(false) is not { } noted) return false;

        foreach (var some in noted.Intersect(move.All).Chunk(50)) isRight &= await DoAsync(["--literal-pathspecs", "reset", "-q", "HEAD", "--", .. some]).ConfigureAwait(false);

        return isRight;

        async Task<bool> IsGitsAsync(string file) =>
            !File.Exists(PathOf(file)) || before.Contains(file) && !fromOther.Contains(file) || await IsBeginningAsync(move.To, file).ConfigureAwait(false) || await IsBeginningAsync(move.From, file).ConfigureAwait(false);
    }

    private async Task<bool> DoAsync(string[] arguments)
    {
        var answer = await AskAsync(CancellationToken.None, arguments).ConfigureAwait(false);
        if (!answer.IsGood) tools.Tell(answer.All.Trim());
        return answer.IsGood;
    }

    /// <summary>The files of a commit that are not in the folder as they are there. With a list of its own, because git's is of no use after it was ended in the middle.</summary>
    private async Task<HashSet<string>?> DifferentAsync(string commit)
    {
        var list = Path.Combine(OwnFolder, "diffusion-nexus-index");
        try
        {
            AtomicFile.TryDelete($"{list}.lock");
            if (!Known(await tools.AskAsync(Call(["read-tree", commit], list), CancellationToken.None).ConfigureAwait(false)).IsGood) return null;

            var answer = Known(await tools.AskAsync(Call(["diff", "--name-only", "--no-renames", "--ignore-submodules=all", "-z"], list), CancellationToken.None).ConfigureAwait(false));
            return answer.IsGood ? [.. NamesOf(answer)] : null;
        }
        finally
        {
            AtomicFile.TryDelete(list);
        }
    }

    // Git opens a file and is ended before it has written all of it.
    private async Task<bool> IsBeginningAsync(string commit, string file)
    {
        try
        {
            if (new FileInfo(PathOf(file)) is not { Exists: true, Length: < 64 * 1024 * 1024 } there) return false;
            if (there.Length == 0) return true;

            // The last letter may be cut in half.
            var now = (await File.ReadAllTextAsync(PathOf(file)).ConfigureAwait(false)).TrimEnd('\uFFFD');
            return await AskAsync(CancellationToken.None, "cat-file", "--filters", $"{commit}:{file}").ConfigureAwait(false) is { IsGood: true } whole && whole.Output.TrimStart('\uFEFF').StartsWith(now, StringComparison.Ordinal);
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return false;
        }
    }

    private string PathOf(string file) => Path.Combine(folder, file);

    // ---------- what an ended git leaves in its own folder ----------

    private const int SharingViolation = 32, LockViolation = 33;

    private static bool IsOld(FileInfo @lock) => DateTime.UtcNow - @lock.LastWriteTimeUtc > TimeSpan.FromMinutes(1);

    // Git holds these for moments only, and never takes away those of another one: every later fetch would fail.
    private int TakeLocksAway(Func<FileInfo, bool> which)
    {
        var locks = Locks().Where(which).ToList();
        locks.ForEach(l => AtomicFile.TryDelete(l.FullName));
        return locks.Count;
    }

    private List<FileInfo> Locks()
    {
        try
        {
            var common = CommonFolder;
            var refs = new DirectoryInfo(Path.Combine(common, "refs"));
            List<FileInfo> locks = [.. refs.Exists ? refs.EnumerateFiles("*.lock", SearchOption.AllDirectories) : []];
            foreach (var own in new[] { OwnFolder, common }.Distinct(StringComparer.OrdinalIgnoreCase)) locks.AddRange(new[] { "HEAD", "ORIG_HEAD", "FETCH_HEAD", "packed-refs", "shallow" }.Select(n => new FileInfo(Path.Combine(own, $"{n}.lock"))));
            return [.. locks.Where(l => l.Exists)];
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            tools.Tell(ex.Message);
            return [];
        }
    }

    private void Forget()
    {
        try { AtomicFile.Patiently(() => File.Delete(Mark)); }
        catch (Exception ex) when (AtomicFile.IsIo(ex)) { tools.Tell($"{Mark}: {ex.Message}"); }
    }

    private static UpdateProblemException HalfNew(Exception? inner) =>
        new("The new code could not be put in place, and some of its files are new already, so it may not start. Close what uses its folder, then update it again.", inner);

    private static UpdateProblemException HasItsOwn() => new("This copy has changes of its own in its history, so it cannot simply be brought up to date. Nothing was changed.");

    private async Task<string[]?> FilesAsync(params string[] arguments) =>
        await AskAsync(CancellationToken.None, arguments).ConfigureAwait(false) is { IsGood: true } answer ? NamesOf(answer) : null;

    private static string[] NamesOf(ToolAnswer answer) => answer.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private Task<string?> CommitAsync(string name) => TextAsync(CancellationToken.None, "rev-parse", "--verify", "-q", $"{name}^{{commit}}");

    /// <summary>The highest "v1.2.3"; null: it has none.</summary>
    /// <param name="isHere">Only of those that name the commit it is at.</param>
    public async Task<string?> ReleaseAsync(bool isHere, CancellationToken cancellationToken)
    {
        var all = await TextAsync(cancellationToken, isHere ? ["tag", "--points-at", "HEAD"] : ["tag", "-l", "v*"]).ConfigureAwait(false);
        return all?.Split('\n').Select(l => Release().Match(l.Trim())).Where(m => m.Success).MaxBy(m => Version.Parse(m.Value[1..]))?.Value;
    }

    public async Task<bool> IsAtAsync(string tag, CancellationToken cancellationToken) =>
        await TextAsync(cancellationToken, "rev-parse", "HEAD").ConfigureAwait(false) is { } head && head == await TextAsync(cancellationToken, "rev-parse", $"refs/tags/{tag}^{{commit}}").ConfigureAwait(false);

    /// <summary>Whether this release has all it has now. A release is often made beside the branch, so the next one does not hold the one before: there the numbers say it.</summary>
    public async Task<bool> IsForwardAsync(string tag, CancellationToken cancellationToken) =>
        await ReleaseAsync(isHere: true, cancellationToken).ConfigureAwait(false) is { } own
            ? Version.Parse(own[1..]) < Version.Parse(tag[1..])
            : (await AskAsync(cancellationToken, "merge-base", "--is-ancestor", "HEAD", $"refs/tags/{tag}").ConfigureAwait(false)).IsGood;

    /// <summary>The files in this folder of it that it has now and the release has not; null: nobody can tell.</summary>
    public async Task<IReadOnlyList<string>?> NewerThanAsync(string tag, string below, CancellationToken cancellationToken)
    {
        var answer = await AskAsync(cancellationToken, "diff", "--name-only", "--diff-filter=A", $"refs/tags/{tag}", "HEAD", "--", below).ConfigureAwait(false);
        return answer.IsGood ? answer.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
    }

    private async Task<bool> HasAsync(string branch, CancellationToken cancellationToken) => await TextAsync(cancellationToken, "rev-parse", "--verify", "-q", $"refs/remotes/origin/{branch}").ConfigureAwait(false) is not null;

    private async Task<string?> TextAsync(CancellationToken cancellationToken, params string[] arguments) =>
        await AskAsync(cancellationToken, arguments).ConfigureAwait(false) is { IsGood: true, Output: var text } && text.Trim() is { Length: > 0 } said ? said : null;

    private async Task<ToolAnswer> AskAsync(CancellationToken cancellationToken, params string[] arguments) => Known(await tools.AskAsync(Call(arguments), cancellationToken).ConfigureAwait(false));

    private async Task<ToolAnswer> RunAsync(string[] arguments, CancellationToken cancellationToken) => Known(await tools.RunAsync(Call(arguments), cancellationToken).ConfigureAwait(false));

    private ToolCall Call(string[] arguments, string? list = null) =>
        new("git", folder, list is null ? Variables : new Dictionary<string, string?>(Variables, StringComparer.OrdinalIgnoreCase) { ["GIT_INDEX_FILE"] = list }, ["-c", "core.quotepath=false", "-c", "core.longpaths=true", .. arguments]);

    private static ToolAnswer Known(ToolAnswer answer) => answer switch
    {
        { IsMissing: true } => throw new UpdateProblemException("Studio needs Git for this and does not find it on this PC."),
        { IsGood: false } when answer.All.Contains("dubious ownership", StringComparison.Ordinal) => throw new UpdateProblemException("Git does not trust its folder, because it belongs to another user of this PC. The console has git's own words.") { Words = WordsOf(answer) },
        _ => answer
    };

    // An address may hold the user's name and a key.
    private static string WordsOf(ToolAnswer answer) => NameInAddress().Replace(answer.All.Trim(), "://…@");

    private static UpdateProblemException Judged(ToolAnswer answer)
    {
        var said = answer.All;
        if (said.Contains("would be overwritten", StringComparison.Ordinal))
        {
            List<string> files = [.. said.Split('\n').Where(l => l.StartsWith('\t')).Select(l => l.Trim())];
            return IsChanged(files);
        }

        if (said.Contains("fast-forward", StringComparison.Ordinal)) return HasItsOwn();
        return new UpdateProblemException(IsLocked(answer) ? GitAtWork : CouldNotWrite().IsMatch(said) ? NotInPlace : "Git refused to put the new code in place, so everything is as it was. The console has git's own words.");
    }

    private static UpdateProblemException IsChanged(List<string> files) =>
        new($"You have changed files that the update changes too, so nothing was updated: {string.Join(", ", files.Take(3))}{(files.Count > 3 ? $" and {files.Count - 3} more" : null)}.");

    [GeneratedRegex("unable to (unlink|create|write)|permission denied|no space", RegexOptions.IgnoreCase)]
    private static partial Regex CouldNotWrite();

    private const string GitAtWork = "Another program works with its git right now, or one was ended in the middle. Try again in a moment; the console has git's own words.";

    private static bool IsLocked(ToolAnswer answer) => LockFile().IsMatch(answer.All);

    [GeneratedRegex(@"\.lock\b")]
    private static partial Regex LockFile();

    [GeneratedRegex(@"://[^/\s@]+@")]
    private static partial Regex NameInAddress();

    [GeneratedRegex(@"^v\d{1,9}\.\d{1,9}\.\d{1,9}$")]
    private static partial Regex Release();
}
