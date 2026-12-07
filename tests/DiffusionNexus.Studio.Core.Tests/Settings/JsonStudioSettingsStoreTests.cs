using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Content;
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
    public async Task Save_then_load_round_trips_preview()
    {
        await Store().SaveChannelAsync(UpdateChannel.Preview);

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
    public async Task Save_keeps_unknown_properties()
    {
        WriteFile("{\"channel\":\"Stable\",\"futureKey\":42}");

        await Store().SaveChannelAsync(UpdateChannel.Preview);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        saved["channel"]!.GetValue<string>().Should().Be("Preview");
    }

    [Fact]
    public async Task Save_over_a_corrupt_file_replaces_it()
    {
        WriteFile("{\"channel\":");

        await Store().SaveChannelAsync(UpdateChannel.Preview);

        (await Store().LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
    }

    [Fact]
    public async Task Save_creates_the_folder()
    {
        Directory.Exists(_dir).Should().BeFalse();

        await Store().SaveChannelAsync(UpdateChannel.Stable);

        File.Exists(SettingsPath).Should().BeTrue();
    }

    [Fact]
    public async Task Save_leaves_no_tmp_file()
    {
        await Store().SaveChannelAsync(UpdateChannel.Preview);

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
    public async Task Save_over_a_file_with_a_duplicate_key_replaces_it()
    {
        WriteFile("{\"channel\":\"Preview\",\"channel\":\"Stable\"}");

        await Store().SaveChannelAsync(UpdateChannel.Preview);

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
        await Store().SaveSidebarCollapsedAsync(true);

        (await Store().LoadAsync()).Settings.SidebarCollapsed.Should().BeTrue();
        File.ReadAllText(SettingsPath).Should().Contain("\"sidebarCollapsed\": true");
    }

    [Fact]
    public async Task Save_of_the_sidebar_keeps_the_channel()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        await Store().SaveSidebarCollapsedAsync(true);

        (await Store().LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Preview, SidebarCollapsed: true));
    }

    [Fact]
    public async Task Save_of_the_channel_keeps_the_sidebar()
    {
        WriteFile("{\"channel\":\"Stable\",\"sidebarCollapsed\":true}");

        await Store().SaveChannelAsync(UpdateChannel.Preview);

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
                Task.Run(() => store.SaveChannelAsync(i % 2 == 0 ? UpdateChannel.Preview : UpdateChannel.Stable)),
                Task.Run(() => store.SaveSidebarCollapsedAsync(i % 2 == 0)));

            (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(
                i % 2 == 0 ? UpdateChannel.Preview : UpdateChannel.Stable,
                SidebarCollapsed: i % 2 == 0));
        }
    }

    // Review of PR #9: a sidebar save rewrote the channel ("Nope" became "Stable").
    [Fact]
    public async Task Sidebar_save_keeps_a_channel_value_this_build_does_not_know()
    {
        WriteFile("{\"channel\":\"Nope\"}");

        await Store().SaveSidebarCollapsedAsync(true);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["sidebarCollapsed"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task Sidebar_save_on_a_file_that_cannot_be_read_fails_and_leaves_the_channel()
    {
        WriteFile("{\"channel\":\"Preview\"}");
        var store = Store();

        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var act = () => store.SaveSidebarCollapsedAsync(true);
            await act.Should().ThrowAsync<IOException>();
        }

        (await store.LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
    }

    [Fact]
    public async Task Channel_save_over_a_broken_channel_writes_it_and_keeps_the_sidebar()
    {
        WriteFile("{\"channel\":\"Nope\",\"sidebarCollapsed\":true}");

        await Store().SaveChannelAsync(UpdateChannel.Stable);

        (await Store().LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable, SidebarCollapsed: true), WasReset: false));
    }

    // With one field per save, a fresh install can hold the sidebar state and no channel yet.
    [Fact]
    public async Task Load_of_a_file_without_a_channel_is_stable_without_reset()
    {
        WriteFile("{\"sidebarCollapsed\":true}");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable, SidebarCollapsed: true), WasReset: false));
    }

    [Fact]
    public async Task Sidebar_save_on_a_fresh_install_does_not_cause_a_reset()
    {
        await Store().SaveSidebarCollapsedAsync(true);

        (await Store().LoadAsync()).WasReset.Should().BeFalse();
    }

    // Review round 2 of PR #9: a sidebar save over an unusable file replaced it, so the next start
    // lost the "settings were reset" evidence and silently ran on Stable.
    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    [InlineData("{\"channel\":\"Preview\",\"channel\":\"Preview\"}")]
    public async Task Sidebar_save_never_replaces_an_unusable_file(string content)
    {
        WriteFile(content);

        var act = () => Store().SaveSidebarCollapsedAsync(true);

        await act.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
        (await Store().LoadAsync()).WasReset.Should().BeTrue();
    }

    // Slice 3: the content mode and the start setting share the file.
    [Fact]
    public async Task Content_and_start_modes_round_trip()
    {
        await Store().SaveContentModeAsync(ContentMode.Nsfw);
        await Store().SaveStartModeAsync(StartMode.Sfw);

        var settings = (await Store().LoadAsync()).Settings;
        settings.ContentMode.Should().Be(ContentMode.Nsfw);
        settings.StartMode.Should().Be(StartMode.Sfw);
        var text = File.ReadAllText(SettingsPath);
        text.Should().Contain("\"contentMode\": \"Nsfw\"").And.Contain("\"startMode\": \"Sfw\"");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"contentMode\":\"Nope\"}")]
    [InlineData("{\"contentMode\":null}")]
    public async Task Missing_or_invalid_modes_load_as_sfw_and_as_left_without_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        load.Settings.ContentMode.Should().Be(ContentMode.Sfw);
        load.Settings.StartMode.Should().Be(StartMode.AsLeft);
        load.WasReset.Should().BeFalse();
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    public async Task Mode_saves_never_replace_an_unusable_file(string content)
    {
        WriteFile(content);

        var mode = () => Store().SaveContentModeAsync(ContentMode.Nsfw);
        var start = () => Store().SaveStartModeAsync(StartMode.Nsfw);

        await mode.Should().ThrowAsync<InvalidDataException>();
        await start.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    [Fact]
    public async Task Every_save_keeps_the_other_keys()
    {
        WriteFile("{\"channel\":\"Preview\",\"sidebarCollapsed\":true,\"contentMode\":\"Nsfw\",\"startMode\":\"Sfw\"}");
        var store = Store();

        await store.SaveChannelAsync(UpdateChannel.Stable);
        (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Stable, true, ContentMode.Nsfw, StartMode.Sfw));

        await store.SaveSidebarCollapsedAsync(false);
        (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Stable, false, ContentMode.Nsfw, StartMode.Sfw));

        await store.SaveContentModeAsync(ContentMode.Sfw);
        (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Stable, false, ContentMode.Sfw, StartMode.Sfw));

        await store.SaveStartModeAsync(StartMode.AsLeft);
        (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(UpdateChannel.Stable, false, ContentMode.Sfw, StartMode.AsLeft));
    }

    // Review round 1 of #10: an unusable start setting must never start NSFW by surprise.
    [Theory]
    [InlineData("\"Bogus\"")]
    [InlineData("\"1\"")]
    [InlineData("\"Sfw, Nsfw\"")]
    [InlineData("7")]
    public async Task Unusable_start_mode_loads_as_sfw(string value)
    {
        WriteFile("{\"startMode\":" + value + ",\"contentMode\":\"Nsfw\"}");

        (await Store().LoadAsync()).Settings.StartMode.Should().Be(StartMode.Sfw);
    }

    [Theory]
    [InlineData("\"1\"")]
    [InlineData("\"Sfw, Nsfw\"")]
    public async Task Numeric_or_combined_content_mode_loads_as_sfw(string value)
    {
        WriteFile("{\"contentMode\":" + value + "}");

        (await Store().LoadAsync()).Settings.ContentMode.Should().Be(ContentMode.Sfw);
    }

    [Fact]
    public async Task Channel_save_keeps_a_broken_content_mode_as_it_is()
    {
        WriteFile("{\"startMode\":\"AsLeft\",\"contentMode\":\"Nope\"}");

        await Store().SaveChannelAsync(UpdateChannel.Preview);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["contentMode"]!.GetValue<string>().Should().Be("Nope");
        saved["startMode"]!.GetValue<string>().Should().Be("AsLeft");
    }
}
