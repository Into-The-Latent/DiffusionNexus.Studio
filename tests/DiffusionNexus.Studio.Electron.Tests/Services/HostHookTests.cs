using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// Studio's own part of Electron's main process (#81, <c>ElectronHostHook/</c>). Nothing compiles it: the .js files are what ships, and the
/// .ts files are only there because Electron.NET counts them. What the hook does was checked in plain Node, not here.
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
}
