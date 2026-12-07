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
    public async Task Save_then_load_round_trips_preview()
    {
        await Store().SaveAsync(new StudioSettings(UpdateChannel.Preview));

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

        await Store().SaveAsync(new StudioSettings(UpdateChannel.Preview));

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        saved["channel"]!.GetValue<string>().Should().Be("Preview");
    }

    [Fact]
    public async Task Save_over_a_corrupt_file_replaces_it()
    {
        WriteFile("{\"channel\":");

        await Store().SaveAsync(new StudioSettings(UpdateChannel.Preview));

        (await Store().LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
    }

    [Fact]
    public async Task Save_creates_the_folder()
    {
        Directory.Exists(_dir).Should().BeFalse();

        await Store().SaveAsync(new StudioSettings(UpdateChannel.Stable));

        File.Exists(SettingsPath).Should().BeTrue();
    }

    [Fact]
    public async Task Save_leaves_no_tmp_file()
    {
        await Store().SaveAsync(new StudioSettings(UpdateChannel.Preview));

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

        await Store().SaveAsync(new StudioSettings(UpdateChannel.Preview));

        (await Store().LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
    }
}
