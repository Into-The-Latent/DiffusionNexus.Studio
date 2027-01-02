using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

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

    public string Folder => folder;

    /// <summary>The first of these folders that came with git.</summary>
    /// <exception cref="UpdateProblemException">None did.</exception>
    public static GitFolder Of(IEnumerable<string?> folders, IUpdateTools tools) =>
        RootOf(folders) is { } folder
            ? new GitFolder(folder, tools)
            : throw new UpdateProblemException("It did not come with git, so Studio cannot update it.");

    public static string? RootOf(IEnumerable<string?> folders) => folders.OfType<string>().FirstOrDefault(f => Path.Combine(f, ".git") is var git && (Directory.Exists(git) || File.Exists(git)));

    /// <summary>New code is being put in place, or that was ended in the middle.</summary>
    public static bool IsMoving(string root) => File.Exists(Path.Combine(root, ".git", MoveMark));

    /// <summary>What its makers have published by now. Only "origin": another address the user has added says nothing about what is newest.</summary>
    /// <param name="isShown">Whether the console shows it.</param>
    public async Task FetchAsync(bool isShown, CancellationToken cancellationToken)
    {
        string[] arguments = ["fetch", "origin", "--tags", "--force"];
        var answer = isShown ? await RunAsync(arguments, cancellationToken).ConfigureAwait(false) : await AskAsync(cancellationToken, arguments).ConfigureAwait(false);
        if (!answer.IsGood) throw new UpdateProblemException("The newest code could not be fetched. Is the internet there?") { Words = WordsOf(answer) };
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
            await MoveAsync(target, "merge", "--ff-only", target).ConfigureAwait(false);
            return;
        }

        // On no branch: the user's own one of that name may be older than what is there now. So never to it first, or a second step that is refused leaves the older code.
        if (await CommitAsync($"refs/heads/{branch}").ConfigureAwait(false) is not null && !(await AskAsync(CancellationToken.None, "merge-base", "--is-ancestor", $"refs/heads/{branch}", target).ConfigureAwait(false)).IsGood) throw HasItsOwn();

        await MoveAsync(target, "checkout", "-B", branch, target).ConfigureAwait(false);
    }

    public Task CheckoutAsync(string tag) => MoveAsync($"refs/tags/{tag}", "-c", "advice.detachedHead=false", "checkout", $"refs/tags/{tag}");

    /// <summary>It has commits nobody has published: to go to another place would leave them behind.</summary>
    public async Task CheckItsHistoryAsync(CancellationToken cancellationToken)
    {
        if (await AskAsync(cancellationToken, "for-each-ref", "--count=1", "--contains", "HEAD", "refs/remotes/origin", "refs/tags").ConfigureAwait(false) is { IsGood: true } answer && answer.Output.Trim().Length == 0) throw HasItsOwn();
    }

    // ---------- new code, all of it or nothing ----------

    private sealed record Move(string From, string To, IReadOnlyList<string> Replaced, IReadOnlyList<string> Added);

    /// <summary>
    /// When git fails in the middle (a file that is held, a full drive), it leaves the files it has written already and says that nothing has moved. The next update would then take them for changes of the
    /// user's, for ever. So Studio knows before which files are his, and puts the others back.
    /// </summary>
    private async Task MoveAsync(string target, params string[] how)
    {
        if (await CommitAsync("HEAD").ConfigureAwait(false) is not { } from || await CommitAsync(target).ConfigureAwait(false) is not { } to) throw new UpdateProblemException("Git could not tell where its code stands. Nothing was changed.");

        var move = from == to ? null : await PlanAsync(from, to).ConfigureAwait(false);
        var mark = Path.Combine(await OwnFolderAsync(CancellationToken.None).ConfigureAwait(false), MoveMark);
        if (move is not null) await File.WriteAllTextAsync(mark, JsonSerializer.Serialize(move)).ConfigureAwait(false);

        ToolAnswer? answer = null;
        Exception? fault = null;
        try { answer = await RunAsync(how, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) { fault = ex; }

        // By where it is, never by the exit code alone: a hook that fails after it, or a fault of Studio's own, changes nothing about the code.
        if (answer?.IsGood == true || move is not null && await CommitAsync("HEAD").ConfigureAwait(false) == to)
        {
            Forget(mark);
            return;
        }

        if (move is not null && !await UndoAsync(move, isNow: true).ConfigureAwait(false)) throw HalfNew(fault);

        Forget(mark);
        if (fault is UpdateProblemException) throw fault;
        throw fault is null ? Judged(answer!) : new UpdateProblemException("The new code could not be put in place, so everything is as it was. Try again in a moment.", fault);
    }

    /// <summary>Puts back what a move that was ended in the middle has left. Before anything else of an update.</summary>
    public async Task MendAsync()
    {
        var own = await OwnFolderAsync(CancellationToken.None).ConfigureAwait(false);
        var mark = Path.Combine(own, MoveMark);
        if (!File.Exists(mark)) return;

        try
        {
            // Of the git that was ended: nobody else would take it away.
            var @lock = new FileInfo(Path.Combine(own, "index.lock"));
            if (@lock.Exists && DateTime.UtcNow - @lock.LastWriteTimeUtc > TimeSpan.FromMinutes(1)) @lock.Delete();

            if (JsonSerializer.Deserialize<Move>(await File.ReadAllTextAsync(mark).ConfigureAwait(false)) is { } move && await CommitAsync("HEAD").ConfigureAwait(false) == move.From && !await UndoAsync(move, isNow: false).ConfigureAwait(false))
                throw HalfNew(null);
        }
        catch (JsonException)
        {
            // It was ended while it was written: nothing had been moved yet.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw HalfNew(ex);
        }

        Forget(mark);
    }

    private async Task<Move> PlanAsync(string from, string to)
    {
        var mine = await FilesAsync("diff", "--name-only", "-z", "HEAD").ConfigureAwait(false);
        var all = await FilesAsync("diff", "--name-status", "--no-renames", "-z", from, to).ConfigureAwait(false);
        if (mine is null || all is null) throw new UpdateProblemException("Git could not tell which files are new. Nothing was changed.");

        // "M", "main.py", "A", "new.py", …
        var changes = all.Chunk(2).Where(c => c.Length == 2).ToList();
        return new Move(from, to, [.. changes.Where(c => c[0] != "A").Select(c => c[1]).Except(mine)], [.. changes.Where(c => c[0] == "A" && !File.Exists(Path.Combine(folder, c[1]))).Select(c => c[1])]);
    }

    /// <param name="isNow">Git has just failed. Later the user may have written in one of them: then only what is exactly the new one goes.</param>
    /// <returns>False: not all of it is as it was.</returns>
    private async Task<bool> UndoAsync(Move move, bool isNow)
    {
        if (await FilesAsync("diff", "--name-only", "-z", "HEAD").ConfigureAwait(false) is not { } changed) return false;

        var replaced = move.Replaced.Intersect(changed).ToList();
        if (!isNow)
        {
            if (await FilesAsync("diff", "--name-only", "-z", move.To).ConfigureAwait(false) is not { } others) return false;

            replaced = [.. replaced.Except(others)];
        }

        var isBack = true;
        foreach (var some in replaced.Chunk(50))
        {
            var answer = await AskAsync(CancellationToken.None, ["--literal-pathspecs", "checkout", "HEAD", "--", .. some]).ConfigureAwait(false);
            if (answer.IsGood) continue;

            isBack = false;
            tools.Tell(answer.All.Trim());
        }

        foreach (var file in move.Added)
        {
            var path = Path.Combine(folder, file);
            try
            {
                if (!File.Exists(path) || !isNow && await TextAsync(CancellationToken.None, "hash-object", "--", file).ConfigureAwait(false) != await TextAsync(CancellationToken.None, "rev-parse", $"{move.To}:{file}").ConfigureAwait(false)) continue;

                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                isBack = false;
                tools.Tell(ex.Message);
            }
        }

        return isBack;
    }

    private void Forget(string mark)
    {
        try { File.Delete(mark); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { tools.Tell($"{mark}: {ex.Message}"); }
    }

    private static UpdateProblemException HalfNew(Exception? inner) =>
        new("The new code could not be put in place, and some of its files are new already, so it may not start. Close what uses its folder, then update it again.", inner);

    private static UpdateProblemException HasItsOwn() => new("This copy has changes of its own in its history, so it cannot simply be brought up to date. Nothing was changed.");

    private async Task<string[]?> FilesAsync(params string[] arguments) =>
        await AskAsync(CancellationToken.None, arguments).ConfigureAwait(false) is { IsGood: true } answer ? answer.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : null;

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

    /// <summary>Git's own folder, where no file is the user's.</summary>
    public async Task<string> OwnFolderAsync(CancellationToken cancellationToken) => await TextAsync(cancellationToken, "rev-parse", "--absolute-git-dir").ConfigureAwait(false) is { } own ? Path.GetFullPath(own) : Path.Combine(folder, ".git");

    private async Task<bool> HasAsync(string branch, CancellationToken cancellationToken) => await TextAsync(cancellationToken, "rev-parse", "--verify", "-q", $"refs/remotes/origin/{branch}").ConfigureAwait(false) is not null;

    private async Task<string?> TextAsync(CancellationToken cancellationToken, params string[] arguments) =>
        await AskAsync(cancellationToken, arguments).ConfigureAwait(false) is { IsGood: true, Output: var text } && text.Trim() is { Length: > 0 } said ? said : null;

    private async Task<ToolAnswer> AskAsync(CancellationToken cancellationToken, params string[] arguments) => Known(await tools.AskAsync(Call(arguments), cancellationToken).ConfigureAwait(false));

    private async Task<ToolAnswer> RunAsync(string[] arguments, CancellationToken cancellationToken) => Known(await tools.RunAsync(Call(arguments), cancellationToken).ConfigureAwait(false));

    private ToolCall Call(string[] arguments) => new("git", folder, Variables, ["-c", "core.quotepath=false", .. arguments]);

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
            return new UpdateProblemException($"You have changed files that the update changes too, so nothing was updated: {string.Join(", ", files.Take(3))}{(files.Count > 3 ? $" and {files.Count - 3} more" : null)}.");
        }

        if (said.Contains("fast-forward", StringComparison.Ordinal)) return HasItsOwn();
        if (said.Contains("index.lock", StringComparison.Ordinal)) return new UpdateProblemException("Another program works with its git right now, or one was ended in the middle. Try again in a moment; the console has git's own words.");

        return new UpdateProblemException("The new code could not be put in place, so everything is as it was. Close what uses its folder, then try again.");
    }

    [GeneratedRegex(@"://[^/\s@]+@")]
    private static partial Regex NameInAddress();

    [GeneratedRegex(@"^v\d{1,9}\.\d{1,9}\.\d{1,9}$")]
    private static partial Regex Release();
}
