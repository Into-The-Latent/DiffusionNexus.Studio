using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

public class JsonStudioSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-studio-settings-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private JsonStudioSettingsStore Store() => new(SettingsPath);

    private void WriteFile(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, content);
    }

    [Fact]
    public async Task Load_of_missing_file_returns_stable_without_reset()
    {
        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: false));
    }

    [Fact]
    public async Task Update_then_load_round_trips_preview()
    {
        await Store().UpdateAsync(_ => new StudioSettings(UpdateChannel.Preview));

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
        File.ReadAllText(SettingsPath).Should().Contain("\"channel\": \"Preview\"");
    }

    [Fact]
    public async Task Load_of_corrupt_file_returns_stable_and_reports_reset()
    {
        WriteFile("{\"channel\":");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true));
    }

    [Fact]
    public async Task Load_of_empty_file_returns_stable_and_reports_reset()
    {
        WriteFile("");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true));
    }

    [Fact]
    public async Task Load_of_unknown_channel_value_returns_stable_and_reports_reset()
    {
        WriteFile("{\"channel\":\"Beta\"}");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true));
    }

    [Fact]
    public async Task Load_of_a_file_that_cannot_be_opened_returns_stable_and_reports_reset()
    {
        WriteFile("{\"channel\":\"Preview\"}");
        using var locked = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true));
    }

    [Fact]
    public async Task Update_keeps_unknown_properties()
    {
        WriteFile("{\"channel\":\"Stable\",\"futureKey\":42}");

        await Store().UpdateAsync(_ => new StudioSettings(UpdateChannel.Preview));

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        saved["channel"]!.GetValue<string>().Should().Be("Preview");
    }

    [Fact]
    public async Task Update_over_a_corrupt_file_replaces_it()
    {
        WriteFile("{\"channel\":");

        await Store().UpdateAsync(_ => new StudioSettings(UpdateChannel.Preview));

        (await Store().LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
    }

    [Fact]
    public async Task Update_creates_the_folder()
    {
        Directory.Exists(_dir).Should().BeFalse();

        await Store().UpdateAsync(_ => new StudioSettings(UpdateChannel.Stable));

        File.Exists(SettingsPath).Should().BeTrue();
    }

    [Fact]
    public async Task Update_leaves_no_tmp_file()
    {
        await Store().UpdateAsync(_ => new StudioSettings(UpdateChannel.Preview));

        Directory.GetFiles(_dir).Should().Equal(SettingsPath);
    }

    // Review of PR #2: JsonNode throws ArgumentException, not JsonException, on a duplicate key.
    [Fact]
    public async Task Load_of_a_file_with_a_duplicate_key_returns_stable_and_reports_reset()
    {
        WriteFile("{\"channel\":\"Preview\",\"channel\":\"Stable\"}");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true));
    }

    [Fact]
    public async Task Update_over_a_file_with_a_duplicate_key_replaces_it()
    {
        WriteFile("{\"channel\":\"Preview\",\"channel\":\"Stable\"}");

        await Store().UpdateAsync(_ => new StudioSettings(UpdateChannel.Preview));

        (await Store().LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
    }

    // Slice 2: the sidebar state shares the file with the channel.
    [Fact]
    public async Task Load_of_a_slice_1_file_gives_sidebar_open_without_reset()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview, SidebarCollapsed: false), WasReset: false));
    }

    [Fact]
    public async Task Sidebar_value_round_trips()
    {
        await Store().UpdateAsync(s => s with { SidebarCollapsed = true });

        (await Store().LoadAsync()).Settings.SidebarCollapsed.Should().BeTrue();
        File.ReadAllText(SettingsPath).Should().Contain("\"sidebarCollapsed\": true");
    }

    [Fact]
    public async Task Update_of_the_sidebar_keeps_the_channel()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        await Store().UpdateAsync(s => s with { SidebarCollapsed = true });

        (await Store().LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Preview, SidebarCollapsed: true));
    }

    [Fact]
    public async Task Update_of_the_channel_keeps_the_sidebar()
    {
        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":true}");

        await Store().UpdateAsync(s => s with { Channel = UpdateChannel.Preview });

        (await Store().LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Preview, SidebarCollapsed: true));
    }

    [Fact]
    public async Task Broken_channel_keeps_a_valid_sidebar_value()
    {
        WriteFile("{\"channel\":\"Nope\",\"sidebarCollapsed\":true}");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable, SidebarCollapsed: true), WasReset: true));
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task Non_boolean_sidebar_value_loads_open_without_reset(string value)
    {
        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":" + value + "}");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable, SidebarCollapsed: false), WasReset: false));
    }

    [Fact]
    public async Task Concurrent_updates_keep_both_fields()
    {
        var store = Store();

        for (var i = 0; i < 20; i++)
        {
            await Task.WhenAll(
                Task.Run(() => store.UpdateAsync(s => s with { Channel = i % 2 == 0 ? UpdateChannel.Preview : UpdateChannel.Stable })),
                Task.Run(() => store.UpdateAsync(s => s with { SidebarCollapsed = i % 2 == 0 })));

            (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(
                i % 2 == 0 ? UpdateChannel.Preview : UpdateChannel.Stable,
                SidebarCollapsed: i % 2 == 0));
        }
    }
}
