using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Studio's own part of Electron's main process (#81, <c>ElectronHostHook/</c>). Nothing compiles it: the .js files are what ships, and the
/// .ts files are only there because Electron.NET counts them. What the hook does is run in plain Node
/// (<c>TestData/HostHook/run-hook.js</c>), with a stand-in for Electron: <b>no test starts Electron or a drag.</b>
/// </summary>
public class HostHookTests
{
    private static readonly string ProjectFolder = StartUpScreenTests.FindProjectFolder();
    private static readonly string HookFolder = Path.Combine(ProjectFolder, "ElectronHostHook");

    [Fact]
    public void Every_ts_file_is_its_js_file_byte_for_byte()
    {
        static string[] Names(string pattern) =>
            [.. Directory.GetFiles(HookFolder, pattern).Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal)];

        Names("*.ts").Should().Equal("connector", "index");
        Names("*.js").Should().Equal("connector", "index");
        foreach (var name in Names("*.ts"))
        {
            File.ReadAllBytes(Path.Combine(HookFolder, name + ".ts")).Should().Equal(
                File.ReadAllBytes(Path.Combine(HookFolder, name + ".js")), "a change of {0}.ts alone would never reach the app", name);
        }
    }

    [Fact]
    public void The_hook_hears_what_Studio_sends_and_nothing_else()
    {
        var hook = File.ReadAllText(Path.Combine(HookFolder, "index.js"));

        var names = Regex.Matches(hook, @"this(?:\.socket)?\.on\(\s*[""']([^""']+)").Select(m => m.Groups[1].Value).ToList();
        names.Should().Equal("dnx-start-drag", "dnx-closing-hold", "dnx-closing-shown", "dnx-closing-answered", "dnx-closing-close", "disconnect");
        Regex.Matches(hook, @"this(?:\.socket)?\.on\(").Should().HaveCount(names.Count, "an event with a computed name would not be seen above");
    }

    // Without the property the package waits for a TypeScript compiler, and the app would be built without a hook, and without a word.
    [Fact]
    public void The_build_takes_the_committed_js_files()
    {
        XDocument.Load(Path.Combine(ProjectFolder, "DiffusionNexus.Studio.Electron.csproj"))
            .Descendants("TypeScriptCompileBlocked").Select(e => e.Value).Should().Equal("true");
        File.Exists(Path.Combine(HookFolder, "package.json")).Should().BeTrue();
    }

    private sealed record Drag(string File, string[] Files, string Icon);

    private sealed record HookRun(
        string[] Events, Drag[] NoWindow, Drag[] Existing, Drag[] Mixed, Drag[] NoneLeft, Drag[] Flat, Drag[] NoList, Drag[] Empty, int[] Most, int TooMany,
        Drag[] BadPicture, Drag[] Failing, string[] Messages, JsonElement[] Answers);

    [Fact]
    public async Task The_hook_drags_the_existing_files_out_of_the_focused_window_and_nothing_else()
    {
        const string Icon = "data:image/png;base64,AAAA";
        var folder = Directory.CreateTempSubdirectory("dn-studio-hook-").FullName;
        try
        {
            var (first, second) = (Path.Combine(folder, "a.png"), Path.Combine(folder, "bücher 1.png"));
            var inside = Path.Combine(folder, "a folder.png");
            File.WriteAllText(first, "a");
            File.WriteAllText(second, "b");
            Directory.CreateDirectory(inside);

            var run = await NodeScript.RunAsync<HookRun>(Path.Combine("HostHook", "run-hook.js"), folder, HookFolder, first, second, inside, Path.Combine(folder, "missing.png"));

            run.Events.Should().Contain("dnx-start-drag");
            run.Existing.Should().BeEquivalentTo([new Drag(first, [first, second], Icon)], o => o.WithStrictOrdering());
            run.Mixed.Should().BeEquivalentTo([new Drag(second, [second], Icon)], "a relative path, a folder, a missing file and what is no text are left out");
            run.NoneLeft.Should().BeEmpty();
            run.NoWindow.Should().BeEmpty("no window of Studio's has the focus");
            run.Flat.Should().BeEquivalentTo(run.Existing, "a later Electron.NET may send the arguments one by one");
            run.NoList.Should().BeEmpty();
            run.Empty.Should().BeEmpty();
            run.Most.Should().Equal(Electron.Services.Gallery.ElectronFileDrag.MostFiles);
            run.TooMany.Should().Be(0);
            run.BadPicture.Should().BeEquivalentTo([new Drag(first, [first], "1x1")]);
            run.Failing.Should().BeEmpty();
            run.Messages.Should().Equal("dnx-start-drag: no drag today");
            run.Answers.Should().BeEmpty("an error that got out of the hook would be sent back, and shown in a box");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // #191. What the window does is written down by a stand-in: "held" is a closing that did not close.
    [Fact]
    public async Task The_closing_is_held_only_while_something_is_installed_and_never_for_good()
    {
        var run = await NodeScript.RunAsync<Dictionary<string, string[]>>(Path.Combine("HostHook", "run-closing.js"), Path.GetTempPath(), HookFolder);
        string[] held = ["in front", "held"], forced = ["destroyed", "quit"];
        var expected = new Dictionary<string, string[]>
        {
            ["nobodySaidAnything"] = ["closed"],
            ["off"] = ["closed"],
            ["held"] = held,
            ["minimised"] = ["restored", .. held],
            ["offAgain"] = ["closed"],
            ["olderNumberLast"] = held,
            ["noSuchWindow"] = ["closed"],

            ["almostTenSeconds"] = held,
            ["noAnswer"] = [.. held, .. forced],
            ["noAnswerAndPressedAgain"] = [.. held, .. held, .. forced],
            ["shown"] = held,
            ["shownAndThenDead"] = [.. held, .. held, .. forced],
            ["goOn"] = [.. held, .. held],
            ["close"] = [.. held, "closed"],
            ["closeAfterAnOlderAnswer"] = [.. held, .. held, "closed"],
            ["nothingToAsk"] = [.. held, "closed"],
            ["answerWithoutAQuestion"] = held,
            ["closeTwice"] = [.. held, "closed"],

            ["update"] = ["closed"],
            ["windowsAsks"] = ["closed"],
            ["windowsAskedLongAgo"] = held,
            ["windowsEnds"] = ["closed"],

            ["crashedBefore"] = ["closed"],
            ["crashedWhileAsked"] = [.. held, .. forced],
            ["connectionGone"] = ["closed"],
            ["connectionGoneWhileHeld"] = [.. held, .. forced],
            ["connectionGoneWhileAsked"] = [.. held, .. forced],
            ["connectionGoneAfterGoOn"] = held,

            ["errorWhileAsked"] = ["error: dnx-closing: no answer today", "closed"],
            ["errorInFront"] = ["error: dnx-closing: no front today", "held", .. forced],
            ["noUpdater"] = ["error: dnx-closing: Cannot read properties of undefined (reading 'on')", "closed"]
        };

        run.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
    }
}
