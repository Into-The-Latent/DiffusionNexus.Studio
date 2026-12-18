using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests;

/// <summary>
/// Ported from the old app's <c>DownloadCollisionPolicyTests</c>. Civitai file names are frequently generic
/// ("V1.safetensors"), so two unrelated models routed to the same folder collide: in the old app the second download
/// overwrote the first model's weights (user-reported, model 2839119 "[Krea2] Light projection Concept" clobbering
/// "Joschek's Gimp for Krea 2" at ...\Krea 2\Concept\V1.safetensors). Studio's rule is stricter in one place: a name that
/// holds other content is never handed out, also not the suffixed one (see
/// <see cref="ResolveAsync_SuffixedNameHoldsOtherContent_WalksOn_InsteadOfOverwriting"/>).
/// </summary>
public sealed class CollisionPolicyTests : IDisposable
{
    private readonly string _dir;

    public CollisionPolicyTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dn-collide-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
    }

    private static string Sha256Of(string content)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private Task<CollisionResolution> Resolve(string fileName, string? suffix, string? sha256, Func<string, bool>? reserved = null) =>
        CollisionPolicy.ResolveAsync(_dir, fileName, suffix, sha256, reserved ?? (_ => false), CancellationToken.None);

    [Fact]
    public async Task ResolveAsync_PlainNameFree_UsesIt()
    {
        var resolution = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1.safetensors"));
        resolution.ExistingContentMatches.Should().BeFalse();
    }

    [Fact]
    public async Task ResolveAsync_PlainNameHoldsDifferentContent_AppendsVersionId()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "someone else's weights");

        var resolution = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_3204603.safetensors"),
            "a different model's file must never be overwritten");
        resolution.ExistingContentMatches.Should().BeFalse();
    }

    [Fact]
    public async Task ResolveAsync_PlainNameHoldsIdenticalContent_ReusesWithoutSuffix()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "mine");

        var resolution = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1.safetensors"));
        resolution.ExistingContentMatches.Should().BeTrue();
    }

    [Fact]
    public async Task ResolveAsync_SuffixedNameAlreadyHoldsIdenticalContent_ReusesIt()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "someone else's weights");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_3204603.safetensors"), "mine");

        var resolution = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_3204603.safetensors"));
        resolution.ExistingContentMatches.Should().BeTrue();
    }

    [Fact]
    public async Task ResolveAsync_NoExpectedHash_CannotProveOwnership_SoItSuffixes()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "unknowable");

        var resolution = await Resolve("V1.safetensors", "3204603", null);

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_3204603.safetensors"));
        resolution.ExistingContentMatches.Should().BeFalse();
    }

    /// <summary>
    /// The old test was "SuffixedNameIsStableAcrossRetries": the old policy handed out the suffixed name even when it held
    /// other bytes ("can only be this version's earlier attempt"), and the caller overwrote it. Studio never replaces a
    /// file that is there (the SDK refuses to), and a failed attempt leaves a part, not a file under the name: so the walk
    /// goes on to the numbers.
    /// </summary>
    [Fact]
    public async Task ResolveAsync_SuffixedNameHoldsOtherContent_WalksOn_InsteadOfOverwriting()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "someone else's weights");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_3204603.safetensors"), "stale previous attempt");

        var first = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));
        var second = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));

        first.TargetPath.Should().Be(second.TargetPath).And.Be(Path.Combine(_dir, "V1_2.safetensors"));
        (await File.ReadAllTextAsync(Path.Combine(_dir, "V1_3204603.safetensors"))).Should().Be("stale previous attempt");
    }

    [Fact]
    public async Task ResolveAsync_NoVersionId_PlainNameHoldsForeignBytes_TakesTheFirstFreeNumberedName()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "someone else's weights");

        var resolution = await Resolve("V1.safetensors", null, Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_2.safetensors"));
        resolution.ExistingContentMatches.Should().BeFalse();
        File.Exists(Path.Combine(_dir, "V1_0.safetensors")).Should().BeFalse(
            "the meaningless _0 name must never be handed out");
        (await File.ReadAllTextAsync(Path.Combine(_dir, "V1.safetensors")))
            .Should().Be("someone else's weights", "a foreign file must be left exactly as it was");
    }

    [Fact]
    public async Task ResolveAsync_NoVersionId_NumberedNameHoldsIdenticalContent_ReusesIt()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "someone else's weights");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_2.safetensors"), "mine");

        var resolution = await Resolve("V1.safetensors", null, Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_2.safetensors"));
        resolution.ExistingContentMatches.Should().BeTrue(
            "hash-proof reuse is what makes a re-download of the same local file idempotent");
    }

    [Fact]
    public async Task ResolveAsync_NoVersionId_WalksPastEveryUnprovableName()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "first model");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_2.safetensors"), "second model");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_3.safetensors"), "third model");

        var resolution = await Resolve("V1.safetensors", null, null);

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_4.safetensors"));
        resolution.ExistingContentMatches.Should().BeFalse();
    }

    [Fact]
    public async Task ResolveAsync_ANameAnotherDownloadHolds_IsTaken()
    {
        // Studio's own: a name another job of the queue is downloading into has no file yet, but is not free.
        var reserved = Path.Combine(_dir, "V1.safetensors");

        var resolution = await Resolve("V1.safetensors", "22", Sha256Of("mine"), path => string.Equals(path, reserved, StringComparison.OrdinalIgnoreCase));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_22.safetensors"));
    }

    // ---------- #53 ----------

    [Fact]
    public async Task ResolveAsync_HashesEachExistingCandidateOnlyOnce()
    {
        // A 6 GB checkpoint read twice under the naming lock holds every other download for seconds.
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "someone else's weights");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_42.safetensors"), "another one");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1_2.safetensors"), "a third");
        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        void Count(string path)
        {
            if (path.StartsWith(_dir, StringComparison.OrdinalIgnoreCase))
                reads.Enqueue(Path.GetFileName(path));
        }

        CollisionPolicy.Hashing += Count;
        try
        {
            var resolution = await Resolve("V1.safetensors", "42", Sha256Of("mine"));

            resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_3.safetensors"));
        }
        finally
        {
            CollisionPolicy.Hashing -= Count;
        }

        reads.Should().OnlyHaveUniqueItems().And.HaveCount(3);
    }

    [Fact]
    public async Task ResolveAsync_TheJobsOwnNameHeldByAnotherProgram_IsNotPassedOver()
    {
        var own = Path.Combine(_dir, "V1.safetensors");
        await File.WriteAllTextAsync(own, "mine");
        await File.WriteAllTextAsync(own + ".part.json", "{}");

        CollisionResolution resolution;
        using (new FileStream(own, FileMode.Open, FileAccess.Read, FileShare.None))
            resolution = await CollisionPolicy.ResolveAsync(_dir, "V1.safetensors", "42", Sha256Of("mine"), _ => false, CancellationToken.None, own);

        resolution.TargetPath.Should().Be(own, "its own file may be complete: it is only held a moment");
        resolution.InUse.Should().BeTrue();
        resolution.ExistingContentMatches.Should().BeFalse();
    }

    [Fact]
    public async Task ResolveAsync_ACompleteCopyWithTheStateAKillLeftBesideIt_IsReused()
    {
        // The transport renames the part, then deletes its state: a kill between leaves the complete file with a lone state.
        // A live transfer always has its part, and never writes over a file that is there: this one is finished.
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "mine");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors.part.json"), "{}");

        var resolution = await Resolve("V1.safetensors", "42", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1.safetensors"));
        resolution.ExistingContentMatches.Should().BeTrue();
    }

    [Fact]
    public async Task ResolveAsync_ACopyWithAnUnfinishedPartBesideIt_IsNotReused()
    {
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors"), "mine");
        await File.WriteAllTextAsync(Path.Combine(_dir, "V1.safetensors.part"), "mi");

        var resolution = await Resolve("V1.safetensors", "42", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_42.safetensors"), "a part beside it belongs to a transfer");
    }

    [Fact]
    public async Task ResolveAsync_TheJobsOwnNameHeldOnlyAMoment_IsReadAgain_AndReused()
    {
        var own = Path.Combine(_dir, "V1.safetensors");
        await File.WriteAllTextAsync(own, "mine");

        var held = new FileStream(own, FileMode.Open, FileAccess.Read, FileShare.None);
        var resolving = CollisionPolicy.ResolveAsync(_dir, "V1.safetensors", "42", Sha256Of("mine"), _ => false, CancellationToken.None, own,
            ownRetry: TimeSpan.FromMilliseconds(100));
        await Task.Delay(150);
        held.Dispose();
        var resolution = await resolving;

        resolution.TargetPath.Should().Be(own);
        resolution.ExistingContentMatches.Should().BeTrue();
        resolution.InUse.Should().BeFalse();
    }

    [Fact]
    public async Task ResolveAsync_ReadingTheJobsOwnNameAgain_IsCancellable()
    {
        var own = Path.Combine(_dir, "V1.safetensors");
        await File.WriteAllTextAsync(own, "mine");
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        using (new FileStream(own, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var resolving = CollisionPolicy.ResolveAsync(_dir, "V1.safetensors", "42", Sha256Of("mine"), _ => false, cancel.Token, own,
                ownRetry: TimeSpan.FromSeconds(1));
            await FluentActions.Awaiting(() => resolving).Should().ThrowAsync<OperationCanceledException>();
        }
    }

    [Fact]
    public async Task ResolveAsync_AnotherNameHeldByAnotherProgram_IsPassedOver()
    {
        var foreign = Path.Combine(_dir, "V1.safetensors");
        await File.WriteAllTextAsync(foreign, "someone else's weights");

        CollisionResolution resolution;
        using (new FileStream(foreign, FileMode.Open, FileAccess.Read, FileShare.None))
            resolution = await Resolve("V1.safetensors", "42", Sha256Of("mine"));

        resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_42.safetensors"));
        resolution.InUse.Should().BeFalse();
    }

    [Fact]
    public async Task ResolveAsync_PlainNameAccessDenied_CannotProveOwnership_SoItSuffixesWithoutThrowing()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var path = Path.Combine(_dir, "V1.safetensors");
        await File.WriteAllTextAsync(path, "someone else's weights");

        var fileInfo = new FileInfo(path);
        var currentUser = WindowsIdentity.GetCurrent().User!;
        var denyRule = new FileSystemAccessRule(currentUser, FileSystemRights.Read, AccessControlType.Deny);
        var accessControl = fileInfo.GetAccessControl();
        accessControl.AddAccessRule(denyRule);
        fileInfo.SetAccessControl(accessControl);

        try
        {
            var resolution = await Resolve("V1.safetensors", "3204603", Sha256Of("mine"));

            resolution.TargetPath.Should().Be(Path.Combine(_dir, "V1_3204603.safetensors"),
                "an access-denied file must never be reported as a content match, and must never crash the download");
            resolution.ExistingContentMatches.Should().BeFalse();
        }
        finally
        {
            var cleanup = fileInfo.GetAccessControl();
            cleanup.RemoveAccessRule(denyRule);
            fileInfo.SetAccessControl(cleanup);
        }
    }
}
