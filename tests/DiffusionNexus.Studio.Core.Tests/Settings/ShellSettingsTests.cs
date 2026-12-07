using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

/// <summary>The sidebar's collapsed state, kept in the same settings file as the update channel.</summary>
public class ShellSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-studio-shell-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private void WriteFile(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, content);
    }

    [Fact]
    public async Task Loads_the_saved_value()
    {
        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":true}");
        var shell = new ShellSettings(new JsonStudioSettingsStore(SettingsPath));

        await shell.LoadAsync();

        shell.SidebarCollapsed.Should().BeTrue();
    }

    [Fact]
    public void Before_loading_the_sidebar_is_open()
    {
        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":true}");

        new ShellSettings(new JsonStudioSettingsStore(SettingsPath)).SidebarCollapsed.Should().BeFalse();
    }

    [Fact]
    public async Task Load_reads_the_file_once()
    {
        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":true}");
        var shell = new ShellSettings(new JsonStudioSettingsStore(SettingsPath));
        await shell.LoadAsync();

        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":false}");
        await shell.LoadAsync();

        shell.SidebarCollapsed.Should().BeTrue();
    }

    [Fact]
    public async Task Set_saves_and_raises_Changed()
    {
        var shell = new ShellSettings(new JsonStudioSettingsStore(SettingsPath));
        await shell.LoadAsync();
        var changed = 0;
        shell.Changed += () => changed++;

        await shell.SetSidebarCollapsedAsync(true);

        shell.SidebarCollapsed.Should().BeTrue();
        changed.Should().Be(1);
        (await new JsonStudioSettingsStore(SettingsPath).LoadAsync()).Settings.SidebarCollapsed.Should().BeTrue();
    }

    [Fact]
    public async Task Set_keeps_the_value_in_memory_when_the_save_fails()
    {
        // A folder where the file should be: the write cannot replace it.
        Directory.CreateDirectory(SettingsPath);
        var shell = new ShellSettings(new JsonStudioSettingsStore(SettingsPath));
        await shell.LoadAsync();

        var act = () => shell.SetSidebarCollapsedAsync(true);

        await act.Should().NotThrowAsync();
        shell.SidebarCollapsed.Should().BeTrue();
    }

    [Fact]
    public async Task Set_does_not_write_an_env_pinned_channel()
    {
        WriteFile("{\"channel\":\"Stable\"}");
        var store = new JsonStudioSettingsStore(SettingsPath);
        var channels = new UpdateChannelService(store, () => "Preview");
        await channels.ResolveAsync();
        var shell = new ShellSettings(store);

        await shell.SetSidebarCollapsedAsync(true);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["channel"]!.GetValue<string>().Should().Be("Stable");
        saved["sidebarCollapsed"]!.GetValue<bool>().Should().BeTrue();
    }
}
