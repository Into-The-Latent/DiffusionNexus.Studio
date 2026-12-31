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
