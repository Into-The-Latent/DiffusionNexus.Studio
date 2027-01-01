using System.Globalization;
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

    public string Folder => folder;

    /// <summary>The first of these folders that came with git.</summary>
    /// <exception cref="UpdateProblemException">None did.</exception>
    public static GitFolder Of(IEnumerable<string?> folders, IUpdateTools tools) =>
        folders.OfType<string>().FirstOrDefault(f => Path.Combine(f, ".git") is var git && (Directory.Exists(git) || File.Exists(git))) is { } folder
            ? new GitFolder(folder, tools)
            : throw new UpdateProblemException("It did not come with git, so Studio cannot update it.");

    /// <summary>What its makers have published by now. Only "origin": another address the user has added says nothing about what is newest.</summary>
    /// <param name="isShown">Whether the console shows it.</param>
    public async Task FetchAsync(bool isShown, CancellationToken cancellationToken)
    {
        string[] arguments = ["fetch", "origin", "--tags", "--force"];
        if (!(isShown ? await RunAsync(arguments, cancellationToken).ConfigureAwait(false) : await AskAsync(cancellationToken, arguments).ConfigureAwait(false)).IsGood)
            throw new UpdateProblemException("The newest code could not be fetched. Is the internet there?");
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
        int.TryParse(await TextAsync(cancellationToken, "rev-list", "--count", $"HEAD..refs/remotes/origin/{branch}").ConfigureAwait(false), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0;

    /// <summary>Forward to what was fetched. Seconds, on this PC alone, and never ended in the middle: half the files would be new.</summary>
    public async Task ForwardAsync(string branch)
    {
        if (await TextAsync(CancellationToken.None, "symbolic-ref", "--short", "-q", "HEAD").ConfigureAwait(false) is null) Judge(await RunAsync(["checkout", branch], CancellationToken.None).ConfigureAwait(false));
        Judge(await RunAsync(["merge", "--ff-only", $"refs/remotes/origin/{branch}"], CancellationToken.None).ConfigureAwait(false));
    }

    public async Task CheckoutAsync(string tag) => Judge(await RunAsync(["-c", "advice.detachedHead=false", "checkout", $"refs/tags/{tag}"], CancellationToken.None).ConfigureAwait(false));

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
        { IsGood: false } when answer.All.Contains("dubious ownership", StringComparison.Ordinal) => throw new UpdateProblemException("Git does not trust its folder, because it belongs to another user of this PC. The console has git's own words."),
        _ => answer
    };

    private static void Judge(ToolAnswer answer)
    {
        if (answer.IsGood) return;

        var said = answer.All;
        if (said.Contains("would be overwritten", StringComparison.Ordinal))
        {
            List<string> files = [.. said.Split('\n').Where(l => l.StartsWith('\t')).Select(l => l.Trim())];
            throw new UpdateProblemException($"You have changed files that the update changes too, so nothing was updated: {string.Join(", ", files.Take(3))}{(files.Count > 3 ? $" and {files.Count - 3} more" : null)}.");
        }

        if (said.Contains("fast-forward", StringComparison.Ordinal)) throw new UpdateProblemException("This copy has changes of its own in its history, so it cannot simply be brought up to date. Nothing was changed.");
        if (said.Contains("index.lock", StringComparison.Ordinal)) throw new UpdateProblemException("Another program works with its git right now, or one was ended in the middle. Try again in a moment; the console has git's own words.");

        throw new UpdateProblemException("The new code could not be put in place. The console has git's own words.");
    }

    [GeneratedRegex(@"^v\d{1,9}\.\d{1,9}\.\d{1,9}$")]
    private static partial Regex Release();
}
