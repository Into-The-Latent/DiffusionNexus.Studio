using System.Globalization;

namespace DiffusionNexus.Studio.Core.Installations.Updating;

/// <summary>
/// Brings a ComfyUI up to date (#169). It goes where the ComfyUI-Manager in it would: on "stable" to the newest release, else to the newest state. When the two disagreed, the Manager put older code on
/// a database that newer code had changed already, and ComfyUI did not start any more.
/// </summary>
public static class ComfyUpdate
{
    private static readonly string[] Settings = [@"user\__manager\config.ini", @"user\default\ComfyUI-Manager\config.ini"];

    private enum Database { Fits, TooNew, Unknown }

    /// <inheritdoc cref="ToolkitUpdate.LookAsync"/>
    public static async Task<UpdateFinding?> LookAsync(string folder, IUpdateTools tools, bool isFetched, CancellationToken cancellationToken)
    {
        var git = Of(folder, tools);
        if (!isFetched) await git.FetchAsync(isShown: false, cancellationToken).ConfigureAwait(false);

        if (await ReleaseAsync(git, cancellationToken).ConfigureAwait(false) is { } tag)
        {
            if (!await git.IsAtAsync(tag, cancellationToken).ConfigureAwait(false))
            {
                if (await git.IsForwardAsync(tag, cancellationToken).ConfigureAwait(false)) return new UpdateFinding($"Release {tag} is there.");

                await git.CheckItsHistoryAsync(cancellationToken).ConfigureAwait(false);
                return new UpdateFinding($"It is newer than the newest release, {tag}.", await QuestionAsync(git, tag, cancellationToken).ConfigureAwait(false), tag);
            }
        }
        else
        {
            var branch = await git.BranchAsync(cancellationToken).ConfigureAwait(false);
            if (await git.BehindAsync(branch, cancellationToken).ConfigureAwait(false) is > 0 and var behind) return ToolkitUpdate.Behind(behind, branch);
        }

        return Packages(folder, git, tools)?.IsPending == true ? PythonPackages.Unfinished : null;
    }

    /// <param name="agreed">The question of the finding, when the user has said yes to it.</param>
    /// <inheritdoc cref="ToolkitUpdate.UpdateAsync"/>
    public static async Task<string> UpdateAsync(string folder, string? agreed, IUpdateTools tools, CancellationToken cancellationToken)
    {
        var git = Of(folder, tools);

        // Before the code: new code whose packages cannot follow may not start any more.
        var packages = Packages(folder, git, tools)
            ?? throw new UpdateProblemException("Studio did not find the Python it runs with, so its packages could not be updated with the code. Nothing was changed.");
        await packages.FindToolAsync(cancellationToken).ConfigureAwait(false);
        await git.MendAsync().ConfigureAwait(false);
        tools.Step("Fetching the newest code");
        await git.FetchAsync(isShown: true, cancellationToken).ConfigureAwait(false);

        var tag = await ReleaseAsync(git, cancellationToken).ConfigureAwait(false);
        var branch = tag is null ? await git.BranchAsync(cancellationToken).ConfigureAwait(false) : null;
        var isThere = tag is not null && await git.IsAtAsync(tag, cancellationToken).ConfigureAwait(false);
        var isBack = tag is not null && !isThere && !await git.IsForwardAsync(tag, cancellationToken).ConfigureAwait(false);

        if (isBack) await git.CheckItsHistoryAsync(cancellationToken).ConfigureAwait(false);

        // Asked for what was known then. Something else may be the newest by now.
        if (isBack && agreed != await QuestionAsync(git, tag!, cancellationToken).ConfigureAwait(false)) throw new UpdateProblemException($"This would go back to the older release {tag}. Nothing was changed.");

        var wasPending = packages.IsPending;
        packages.Mark(true);
        List<(string From, string To)> aside = [];
        try
        {
            if (isBack) await SetDatabaseAsideAsync(git, tag!, aside, cancellationToken).ConfigureAwait(false);
            if (tag is null) await git.ForwardAsync(branch!).ConfigureAwait(false);
            else if (!isThere) await git.CheckoutAsync(tag).ConfigureAwait(false);
        }
        catch
        {
            // When the older release is there but for some files, the next try goes on with it: it could not read what would come back.
            if (aside.Count > 0 && await git.IsAtAsync(tag!, CancellationToken.None).ConfigureAwait(false)) TellAside();
            else BringBack(aside, tools);

            // Else some of the code is new, and its packages are still to be done when the rest is.
            if (!wasPending && !GitFolder.IsMoving(git.Folder)) packages.Mark(false);
            throw;
        }

        TellAside();
        if (!packages.HasRequirements) packages.Mark(false);
        else
        {
            tools.Step("Installing the packages it asks for");
            await packages.InstallAsync(cancellationToken).ConfigureAwait(false);
            packages.Mark(false);
        }

        return PythonPackages.Done(git.Folder, InstallationKind.ComfyUi);

        void TellAside()
        {
            foreach (var (_, to) in aside.Take(1)) tools.Tell($"The database was set aside: {to}");
        }
    }

    // In ComfyUI's own package it lies in a folder below.
    internal static IEnumerable<string?> Places(string folder) => [folder, InstallationFolder.ProgramRoot(folder), Path.Combine(folder, "ComfyUI")];

    private static GitFolder Of(string folder, IUpdateTools tools) => GitFolder.Of(Places(folder), tools);

    // The mark lies in git's own folder: the Python of a package is not always in a folder of its own.
    private static PythonPackages? Packages(string folder, GitFolder git, IUpdateTools tools) =>
        PythonPlace.OfPackage(folder, git.Folder) is { } python ? new PythonPackages(git.Folder, python, git.OwnFolder, tools) : null;

    /// <summary>The release it should be at; null: it follows the newest state, or its makers have none.</summary>
    private static async Task<string?> ReleaseAsync(GitFolder git, CancellationToken cancellationToken) =>
        FollowsReleases(git.Folder) ? await git.ReleaseAsync(isHere: false, cancellationToken).ConfigureAwait(false) : null;

    // The Manager takes everything but "nightly-comfyui" for its default, and writes that down when it runs for the first time.
    private static bool FollowsReleases(string folder)
    {
        if (Settings.Select(s => Path.Combine(folder, s)).FirstOrDefault(File.Exists) is not { } settings) return new[] { "ComfyUI-Manager", "comfyui-manager" }.Any(m => Directory.Exists(Path.Combine(folder, "custom_nodes", m)));

        try
        {
            var policy = File.ReadLines(settings).Select(l => l.Split('=', 2, StringSplitOptions.TrimEntries)).FirstOrDefault(p => p.Length == 2 && p[0].Equals("update_policy", StringComparison.OrdinalIgnoreCase));
            return policy?[1].Equals("nightly-comfyui", StringComparison.OrdinalIgnoreCase) != true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static async Task<string> QuestionAsync(GitFolder git, string tag, CancellationToken cancellationToken)
    {
        var database = await DatabaseAsync(git, tag, cancellationToken).ConfigureAwait(false) == Database.Fits ? null
            : "\nThis ComfyUI has changed its database (user\\comfyui.db: tags and details of your files) in a way the older release cannot read. It is set aside as a .bak file beside it, and ComfyUI begins a new one. Nothing brings the old one back by itself.";
        return $"Its ComfyUI-Manager is set to releases, and this ComfyUI is newer than the newest release. So the update goes BACK to {tag}, as the Manager's own \"Update All\" would.{database}\nTo stay with the newer one, set the Manager's update policy to nightly.";
    }

    // Its database only ever goes forward: a release that lacks one of the steps cannot open it.
    private static async Task<Database> DatabaseAsync(GitFolder git, string tag, CancellationToken cancellationToken) =>
        !File.Exists(DatabaseOf(git)) ? Database.Fits : await git.NewerThanAsync(tag, "alembic_db/versions", cancellationToken).ConfigureAwait(false) switch { null => Database.Unknown, [] => Database.Fits, _ => Database.TooNew };

    private static string DatabaseOf(GitFolder git) => Path.Combine(git.Folder, "user", "comfyui.db");

    // Each part is in the list as soon as it is moved: whatever happens then, it can be brought back.
    private static async Task SetDatabaseAsideAsync(GitFolder git, string tag, List<(string From, string To)> moved, CancellationToken cancellationToken)
    {
        switch (await DatabaseAsync(git, tag, cancellationToken).ConfigureAwait(false))
        {
            case Database.Fits: return;
            case Database.Unknown: throw new UpdateProblemException("Studio could not tell whether the older release can read ComfyUI's database, so nothing was changed.");
        }

        var path = DatabaseOf(git);
        var stamp = $"{path}.{DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}";
        var to = $"{stamp}.bak";
        for (var n = 2; File.Exists(to); n++) to = $"{stamp}-{n}.bak";

        try
        {
            // What SQLite has not written into the file yet belongs to it.
            foreach (var part in new[] { "", "-wal", "-shm" }.Where(p => File.Exists(path + p)))
            {
                File.Move(path + part, to + part);
                moved.Add((path + part, to + part));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateProblemException("ComfyUI's database is in use, so nothing was changed. Close ComfyUI, then update it again.", ex);
        }
    }

    private static void BringBack(List<(string From, string To)> moved, IUpdateTools tools)
    {
        foreach (var (from, to) in moved)
        {
            try { File.Move(to, from); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { tools.Tell($"The database could not be brought back, it is here: {to}"); }
        }
    }
}
