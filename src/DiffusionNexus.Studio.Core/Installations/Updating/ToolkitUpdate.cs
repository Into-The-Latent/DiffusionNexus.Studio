namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>
/// Brings an AI-Toolkit up to date (#169), as the old app did: its newest code, then what the requirements of that ask for and nothing beside them, then a look whether the packages fit together.
/// Until the packages are in, it counts as not up to date, so one that was stopped halfway can be repeated.
/// </summary>
public static class ToolkitUpdate
{
    /// <summary>What is new; null: nothing. None of its files is touched.</summary>
    /// <param name="isFetched">Nobody has to be asked what is published.</param>
    /// <exception cref="UpdateProblemException">It cannot be told.</exception>
    public static async Task<UpdateFinding?> LookAsync(string folder, IUpdateTools tools, bool isFetched, CancellationToken cancellationToken)
    {
        var git = Of(folder, tools);
        if (!isFetched) await git.FetchAsync(isShown: false, cancellationToken).ConfigureAwait(false);

        var branch = await git.BranchAsync(cancellationToken).ConfigureAwait(false);
        var behind = await git.BehindAsync(branch, cancellationToken).ConfigureAwait(false);
        return behind > 0 ? Behind(behind, branch) : Packages(git, tools)?.NeedUpdate == true ? PythonPackages.Unfinished : null;
    }

    internal static UpdateFinding Behind(int count, string branch) => new($"{count:N0} commit{(count == 1 ? null : "s")} behind {branch}.");

    /// <returns>What came of it, as a sentence for the page.</returns>
    /// <exception cref="UpdateProblemException">It did not come to its end, and why.</exception>
    public static async Task<string> UpdateAsync(string folder, IUpdateTools tools, CancellationToken cancellationToken)
    {
        var git = Of(folder, tools);

        // Before the code: new code whose packages cannot follow may not start any more.
        var packages = Packages(git, tools) ?? throw new UpdateProblemException("There is no Python environment (.venv or venv) in its folder, so its packages could not be updated with the code. Nothing was changed.");
        await packages.FindToolAsync(cancellationToken).ConfigureAwait(false);
        await git.MendAsync().ConfigureAwait(false);
        tools.Step("Fetching the newest code");
        await git.FetchAsync(isShown: true, cancellationToken).ConfigureAwait(false);
        var branch = await git.BranchAsync(cancellationToken).ConfigureAwait(false);

        // Before the code: when everything ends in between, the packages are still to be done.
        var wasPending = packages.IsPending;
        packages.Mark(true);
        try
        {
            await git.ForwardAsync(branch).ConfigureAwait(false);
        }
        catch when (!wasPending && !GitFolder.IsMoving(git.Folder))
        {
            // Else some of it is new, and its packages are still to be done when the rest is.
            packages.Mark(false);
            throw;
        }

        if (!packages.HasRequirements) packages.Mark(false);
        else
        {
            tools.Step("Installing the packages it asks for");

            // Before the packages: one that has to be built needs them.
            await packages.AddHeadersAsync(cancellationToken).ConfigureAwait(false);
            await packages.RepairAsync(cancellationToken).ConfigureAwait(false);
            await packages.TakeOutAsync(cancellationToken).ConfigureAwait(false);
            await packages.InstallAsync(cancellationToken).ConfigureAwait(false);
            tools.Step("Checking that the packages fit together");
            await packages.CheckAsync(cancellationToken).ConfigureAwait(false);
        }

        return PythonPackages.Done(git.Folder, InstallationKind.AiToolkit);
    }

    internal static IEnumerable<string?> Places(string folder) => [InstallationFolder.ToolkitRoot(folder), folder];

    private static GitFolder Of(string folder, IUpdateTools tools) => GitFolder.Of(Places(folder), tools);

    // ".venv" is the one its own script makes, and looks for first.
    private static PythonPackages? Packages(GitFolder git, IUpdateTools tools) =>
        PythonPlace.InEnvironment(git.Folder) is { Environment: { } environment } python ? new PythonPackages(git.Folder, python, environment, tools) : null;
}
