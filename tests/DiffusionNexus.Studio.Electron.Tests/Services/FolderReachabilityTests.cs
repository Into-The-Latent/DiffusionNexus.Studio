using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Which folders no longer exist (#73), on real folders in the temp folder: a folder is gone only when it is not there and
/// the root of its path is, so a drive that is away never makes its folders gone.
/// </summary>
public sealed class FolderReachabilityTests : IDisposable
{
    private readonly string _temp = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"dn-studio-reachability-{Guid.NewGuid():N}")).FullName;

    private readonly FolderReachability _reach = new();

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task AFolderThatIsThere_IsNotGone()
    {
        (await _reach.FindGoneAsync([_temp])).Should().BeEmpty();
    }

    [Fact]
    public async Task AMissingFolder_OnADriveThatIsThere_IsGone()
    {
        var missing = Path.Combine(_temp, "Missing");
        var deeper = Path.Combine(_temp, "Also missing", "Deeper");

        (await _reach.FindGoneAsync([missing, _temp, deeper])).Should().BeEquivalentTo([missing, deeper]);
    }

    [FreeDriveLetterFact]
    public async Task AFolderOnADriveThatIsAway_IsNotReachable_ButNotGone()
    {
        var away = $@"{FreeDriveLetterFactAttribute.Letter}:\Renders";

        (await _reach.FindUnreachableAsync([away])).Should().Equal(away);
        (await _reach.FindGoneAsync([away])).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("dn-studio-no-such-folder")]
    [InlineData(@"dn-studio-no-such-folder\Deeper")]
    [InlineData(@"C:dn-studio-no-such-folder")]
    [InlineData(@"\dn-studio-no-such-folder")]
    public async Task ABlankPath_OrOneThatIsNotFull_IsNotGone(string path)
    {
        (await _reach.FindGoneAsync([path])).Should().BeEmpty();
    }

    // The good path beside it is still answered.
    [Fact]
    public async Task APathWithAnIllegalCharacter_DoesNotThrow()
    {
        var missing = Path.Combine(_temp, "Missing");

        (await _reach.FindGoneAsync([_temp + "\\a\0b", missing])).Should().Equal(missing);
    }

    [Fact]
    public async Task TheAnswer_IgnoresCase()
    {
        var missing = Path.Combine(_temp, "Missing");

        var gone = await _reach.FindGoneAsync([missing, missing.ToUpperInvariant()]);

        gone.Should().ContainSingle();
        gone.Contains(missing.ToLowerInvariant()).Should().BeTrue();
    }

    /// <summary>A test that needs a drive letter nothing uses. Skipped, with the reason, when every letter is taken.</summary>
    private sealed class FreeDriveLetterFactAttribute : FactAttribute
    {
        /// <summary>The first letter from Z down to D without a drive; null when there is none.</summary>
        public static char? Letter { get; } = Find();

        public FreeDriveLetterFactAttribute()
        {
            if (Letter is null) Skip = "Every drive letter from D to Z is in use here.";
        }

        private static char? Find()
        {
            var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
            return Enumerable.Range(0, 'Z' - 'D' + 1).Select(i => (char?)(char)('Z' - i)).FirstOrDefault(c => !used.Contains(c!.Value));
        }
    }
}
