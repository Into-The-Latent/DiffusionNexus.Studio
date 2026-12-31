using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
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

    // Windows runs what it is given: only a text file may be opened (#25).
    [Theory]
    [InlineData(@"C:\history\a.log.txt", true)]
    [InlineData(@"C:\history\a.TXT", true)]
    [InlineData(@"C:\history\a.txt.exe", false)]
    [InlineData(@"C:\history\a.bat", false)]
    [InlineData(@"C:\history\txt", false)]
    [InlineData("a.txt", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsOpenableText_FullPathsToTextFilesOnly(string? path, bool expected)
    {
        DesktopShellRules.IsOpenableText(path).Should().Be(expected);
    }

    // What a program wrote as its address (#166): only a page of this PC.
    [Theory]
    [InlineData("http://127.0.0.1:8188", true)]
    [InlineData("http://localhost:8675/jobs", true)]
    [InlineData("https://localhost:7860", true)]
    [InlineData("http://[::1]:7860", true)]
    [InlineData("http://127.0.0.1.evil.example", false)]
    [InlineData("http://127.0.0.1@evil.example", false)]
    [InlineData("http://user@127.0.0.1:8188", false)]
    [InlineData("http://192.168.0.7:8188", false)]
    [InlineData("https://civitai.com", false)]
    [InlineData("file:///C:/a.bat", false)]
    [InlineData(@"\\127.0.0.1\c$", false)]
    [InlineData("127.0.0.1:8188", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsLocalPage_ThisPcAlone(string? address, bool expected) => DesktopShellRules.IsLocalPage(address).Should().Be(expected);

    // Electron.NET keeps one listener for the answer: a question asked meanwhile takes the first one's answer, and the first waits for ever.
    [Fact]
    public async Task TwoThingsOpenedAtOnce_AreAskedOneAfterTheOther_AndGetTheirOwnAnswers()
    {
        var asked = new List<(string Path, TaskCompletionSource<string> Answer)>();
        var shell = new ElectronDesktopShell(path =>
        {
            var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (asked) asked.Add((path, answer));
            return answer.Task;
        }, PatientWaits.Hold);

        var folder = shell.OpenFolderAsync(@"X:\ComfyUI");
        var log = shell.OpenTextFileAsync(@"X:\history\a.log.txt");
        asked.Should().ContainSingle().Which.Path.Should().Be(@"X:\ComfyUI");

        asked[0].Answer.SetResult("Failed to open path");
        await folder.WaitAsync(PatientWaits.Guard);
        await Wait.Until(() => { lock (asked) return asked.Count == 2; }, "the log to be opened");
        asked[1].Answer.SetResult("");
        (await log.WaitAsync(PatientWaits.Guard)).Should().BeTrue("the refusal was the folder's");
    }

    [Fact]
    public async Task AnAnswerThatNeverComes_IsAWarning_AndHoldsUpNobody()
    {
        var log = new TestLog();
        var isLost = true;
        var shell = new ElectronDesktopShell(
            _ => isLost ? new TaskCompletionSource<string>().Task : Task.FromResult(""), TimeSpan.FromMilliseconds(50), log.For<ElectronDesktopShell>());

        await shell.OpenFolderAsync(@"X:\ComfyUI").WaitAsync(PatientWaits.Guard);
        log.Line("A folder could not be opened.").Detail.Should().Contain(@"X:\ComfyUI");

        isLost = false;
        (await shell.OpenTextFileAsync(@"X:\history\a.log.txt").WaitAsync(PatientWaits.Guard)).Should().BeTrue();
    }

    [Fact]
    public async Task NullDesktopShell_DoesNothing()
    {
        var shell = new NullDesktopShell();

        await shell.ShowItemInFolderAsync(@"X:\Fixture\loras\a.safetensors");
        await shell.OpenExternalAsync("https://civitai.com/models/1");
        (await shell.PickDatabaseFileAsync()).Should().BeNull();
        await shell.OpenFolderAsync(@"X:\Fixture\datasets");
        (await shell.PickFolderAsync("Choose a folder")).Should().BeNull();
        (await shell.PickFilesAsync("Choose files", "Pictures", ["png"])).Should().BeEmpty();
        (await shell.PickSaveFileAsync("Export", "a.zip", "zip")).Should().BeNull();
    }

    // False means "nothing was deleted": outside Electron there is no Recycle Bin to move anything to, and a caller
    // must never report a deletion that did not happen.
    [Fact]
    public async Task NullRecycleBin_DeletesNothing()
    {
        (await new NullRecycleBin().MoveAsync(@"X:\Fixture\a.png")).Should().BeFalse();
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData(@"X:a.png")]
    [InlineData("")]
    public async Task ElectronRecycleBin_RefusesAPathThatIsNotFull(string path)
    {
        var asked = new List<string>();
        var bin = new ElectronRecycleBin(p => { asked.Add(p); return Task.FromResult(true); });

        (await bin.MoveAsync(path)).Should().BeFalse();
        asked.Should().BeEmpty();
    }

    [Fact]
    public async Task ElectronRecycleBin_AnErrorCountsAsNotDeleted()
    {
        var bin = new ElectronRecycleBin(_ => throw new InvalidOperationException("bridge gone"));

        (await bin.MoveAsync(@"X:\Fixture\a.png")).Should().BeFalse();
    }

    // #99: 5,000 files while Electron does not answer are one warning, not 5,000.
    [Fact]
    public async Task ElectronRecycleBin_AnErrorIsInTheLog_OnceUntilItWorksAgain()
    {
        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        var isGone = true;
        var bin = new ElectronRecycleBin(
            p => isGone ? throw new InvalidOperationException("bridge gone") : Task.FromResult(!p.EndsWith("c.png")), log.For<ElectronRecycleBin>());

        await bin.MoveAsync(@"X:\Fixture\a.png");
        await bin.MoveAsync(@"X:\Fixture\b.png");
        isGone = false;
        await bin.MoveAsync(@"X:\Fixture\c.png");
        isGone = true;
        await bin.MoveAsync(@"X:\Fixture\d.png");

        log.Messages.Should().Equal("The Recycle Bin could not be asked.", "The Recycle Bin did not take something", "The Recycle Bin could not be asked.");
        log.Log.Lines[0].Detail.Should().StartWith(@"X:\Fixture\a.png").And.Contain("bridge gone");
        log.NoMessageHolds("Fixture");
    }

    // Without Electron's main process the bridge has no answer to give: what is left is that nothing throws and nothing is said of a path
    // that was never handed on.
    [Fact]
    public async Task ElectronDesktopShell_WritesNothingOfWhatItNeverAskedFor()
    {
        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        var shell = new ElectronDesktopShell(log.For<ElectronDesktopShell>());

        await shell.OpenFolderAsync("relative");
        await shell.OpenExternalAsync("file:///C:/x");
        await shell.ShowItemInFolderAsync("");

        log.Messages.Should().BeEmpty();
        shell.HasDialogs.Should().BeFalse("there is no window here");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ElectronRecycleBin_PassesElectronsAnswerOn(bool answer)
    {
        (await new ElectronRecycleBin(_ => Task.FromResult(answer)).MoveAsync(@"X:\Fixture\a.png")).Should().Be(answer);
    }

    // Electron.NET's answer does not name the item it is for: a second call must wait for the first one's answer.
    [Fact]
    public async Task ElectronRecycleBin_MovesOneItemAtATime()
    {
        var first = new TaskCompletionSource<bool>();
        var asked = new List<string>();
        var bin = new ElectronRecycleBin(p =>
        {
            asked.Add(p);
            return asked.Count == 1 ? first.Task : Task.FromResult(true);
        });

        var a = bin.MoveAsync(@"X:\a.png");
        var b = bin.MoveAsync(@"X:\b.png");
        asked.Should().Equal(@"X:\a.png");

        first.SetResult(false);
        (await a).Should().BeFalse();
        (await b).Should().BeTrue();
        asked.Should().Equal(@"X:\a.png", @"X:\b.png");
    }

    // Windows' shell refuses a path with forward slashes: the item would stay and be reported as "in use".
    [Fact]
    public async Task ElectronRecycleBin_HandsWindowsItsOwnKindOfPath()
    {
        var asked = new List<string>();
        var bin = new ElectronRecycleBin(p => { asked.Add(p); return Task.FromResult(true); });

        await bin.MoveAsync(@"X:/datasets\V1\..\V2/a.png");

        asked.Should().Equal(@"X:\datasets\V2\a.png");
    }
}
