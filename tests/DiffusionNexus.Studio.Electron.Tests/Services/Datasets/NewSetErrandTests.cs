using DiffusionNexus.Studio.Electron.Services.Datasets;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

public class NewSetErrandTests
{
    // A second look at the version must not write the captions again.
    [Fact]
    public void ItIsDoneOnce_AndForThatVersionAlone()
    {
        var errand = new NewSetErrand();
        var task = new NewSetTask("2 added", null, null, false);
        errand.Leave(@"D:\sets\Robot\V1", task);

        errand.Take(@"D:\sets\Cat\V1").Should().BeNull();
        errand.Take(@"d:\SETS\Robot\V1").Should().BeSameAs(task);
        errand.Take(@"D:\sets\Robot\V1").Should().BeNull();
    }

    // Issue 176: the dataset was deleted, and another one of its name got its captions.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherFolderOfThatName_GetsNothing(bool isLeftBefore)
    {
        var root = Directory.CreateTempSubdirectory("dnx-errand-").FullName;
        try
        {
            var (version, task) = (Path.Combine(root, "Robot", "V1"), new NewSetTask("2 added", null, null, true));
            var errand = new NewSetErrand();
            Directory.CreateDirectory(version);
            if (isLeftBefore) errand.Leave(version, task);
            Directory.Move(Path.Combine(root, "Robot"), Path.Combine(root, "bin"));

            // The page of the version that is just being deleted puts back what it had not done.
            if (!isLeftBefore) errand.Leave(version, task);
            Directory.CreateDirectory(version);
            errand.Take(version).Should().BeNull();

            errand.Leave(version, task);
            File.WriteAllText(Path.Combine(version, "1.txt"), "changed");
            errand.Take(version).Should().BeSameAs(task);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // The first one was hidden by SFW mode, and the user has made another meanwhile.
    [Fact]
    public void EachVersionHasItsOwn()
    {
        var errand = new NewSetErrand();
        errand.Leave(@"D:\sets\Robot\V1", new NewSetTask("robot", null, null, false));
        errand.Leave(@"D:\sets\Cat\V1", new NewSetTask("cat", null, null, false));

        errand.Take(@"D:\sets\Robot\V1")!.Said.Should().Be("robot");
        errand.Take(@"D:\sets\Cat\V1")!.Said.Should().Be("cat");
    }
}
