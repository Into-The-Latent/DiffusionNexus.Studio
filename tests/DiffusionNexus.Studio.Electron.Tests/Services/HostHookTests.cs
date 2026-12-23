using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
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
    public void The_hook_hears_the_drag_and_nothing_else()
    {
        var hook = File.ReadAllText(Path.Combine(HookFolder, "index.js"));

        Regex.Matches(hook, @"\.on\(\s*[""']([^""']+)").Select(m => m.Groups[1].Value).Should().Equal("dnx-start-drag");
        Regex.Matches(hook, @"\.on\(").Should().ContainSingle("an event with a computed name would not be seen above");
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

            var run = await RunInNodeAsync(folder, HookFolder, first, second, inside, Path.Combine(folder, "missing.png"));

            run.Events.Should().Equal("dnx-start-drag");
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

    /// <summary>Electron.NET's build runs npm, so whoever builds Studio has Node.</summary>
    /// <param name="workingFolder">Where the files are: a relative path finds one there, and only the hook's own rule can refuse it.</param>
    private static async Task<HookRun> RunInNodeAsync(string workingFolder, params string[] arguments)
    {
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workingFolder
        };
        start.Environment.Remove("NODE_OPTIONS");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "TestData", "HostHook", "run-hook.js"));
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var node = new Process { StartInfo = start };
        try
        {
            node.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"This test needs Node.js: \"node\" could not be started ({ex.Message}). Building Studio needs it too.", ex);
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            var (output, error) = (node.StandardOutput.ReadToEndAsync(limit.Token), node.StandardError.ReadToEndAsync(limit.Token));
            await node.WaitForExitAsync(limit.Token);
            node.ExitCode.Should().Be(0, "node said: {0}", await error);
            return JsonSerializer.Deserialize<HookRun>(await output, JsonSerializerOptions.Web)!;
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("Node did not finish the hook's script within 60 seconds.");
        }
        finally
        {
            // This very process, by its handle.
            if (!node.HasExited) node.Kill();
        }
    }
}
