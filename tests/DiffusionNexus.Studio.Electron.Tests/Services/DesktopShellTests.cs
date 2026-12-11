using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The desktop actions the pages ask for: what may be opened in the browser and shown in Explorer, and that outside
/// Electron every action does nothing.
/// </summary>
public class DesktopShellTests
{
    [Fact]
    public void IsOpenableUrl_AcceptsHttpsOnly()
    {
        DesktopShellRules.IsOpenableUrl("https://civitai.com/models/1?modelVersionId=2").Should().BeTrue();
    }

    [Theory]
    [InlineData("http://civitai.com/models/1")]
    [InlineData("file:///c:/x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ms-settings:")]
    [InlineData("models/1")]
    [InlineData(@"C:\Windows\notepad.exe")]
    [InlineData("")]
    [InlineData(null)]
    public void IsOpenableUrl_RejectsEverythingElse(string? url)
    {
        DesktopShellRules.IsOpenableUrl(url).Should().BeFalse();
    }

    [Theory]
    [InlineData(@"X:\Fixture\loras\a.safetensors", true)]
    [InlineData(@"\\server\share\loras\a.safetensors", true)]
    [InlineData(@"loras\a.safetensors", false)]
    [InlineData(@"X:a.safetensors", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsShowablePath_FullPathsOnly(string? path, bool expected)
    {
        DesktopShellRules.IsShowablePath(path).Should().Be(expected);
    }

    [Fact]
    public async Task NullDesktopShell_DoesNothing()
    {
        var shell = new NullDesktopShell();

        await shell.ShowItemInFolderAsync(@"X:\Fixture\loras\a.safetensors");
        await shell.OpenExternalAsync("https://civitai.com/models/1");
        (await shell.PickDatabaseFileAsync()).Should().BeNull();
    }
}
