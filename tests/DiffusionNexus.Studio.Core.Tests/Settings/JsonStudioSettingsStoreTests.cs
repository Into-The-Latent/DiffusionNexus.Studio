using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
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

    // No real wait between tries: a test that holds the file for good would otherwise wait the store's full retry time.
    private JsonStudioSettingsStore Store() => new(SettingsPath) { RetryWait = (_, _) => Task.CompletedTask };

    // #99: the start goes on with the defaults, and the settings are read again and again.
    [Theory]
    [InlineData("{ cut off")]
    [InlineData("[]")]
    public async Task Log_AFileThatCannotBeRead_IsOneWarning_UntilItCanBeAgain(string text)
    {
        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        var store = new JsonStudioSettingsStore(SettingsPath, log.For<JsonStudioSettingsStore>()) { RetryWait = (_, _) => Task.CompletedTask };
        await store.LoadAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, text);
        for (var i = 0; i < 5; i++) await store.LoadAsync();

        log.Line("Studio's settings could not be read: every setting is at its default.").Should().Match<DiffusionNexus.Studio.Core.Logging.LogLine>(
            l => l.Level == DiffusionNexus.Studio.Core.Logging.LineLevel.Warning && l.Detail!.Contains("settings.json"));
        log.NoMessageHolds("settings.json");

        File.WriteAllText(SettingsPath, "{}");
        await store.LoadAsync();
        File.WriteAllText(SettingsPath, text);
        await store.LoadAsync();
        log.Messages.Should().HaveCount(2);
    }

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

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true, IsUnread: true));
    }

    [Fact]
    public async Task Load_of_empty_file_returns_stable_and_reports_reset()
    {
        WriteFile("");

        var load = await Store().LoadAsync();

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true, IsUnread: true));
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

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true, IsUnread: true));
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

        load.Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Stable), WasReset: true, IsUnread: true));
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
        await store.SaveLegacyDatabasePathAsync(@"X:\Fixture\old.db");

        for (var i = 0; i < 40; i++)
        {
            // Loads run beside the saves until both are done (the grid reads the LoRA folders while the import writes
            // its settings): a read must never meet the move into place, which fails the save or reads as a reset.
            var saves = Task.WhenAll(
                Task.Run(() => store.SaveChannelAsync(i % 2 == 0 ? UpdateChannel.Preview : UpdateChannel.Stable)),
                Task.Run(() => store.SaveSidebarCollapsedAsync(i % 2 == 0)));
            var loads = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
            {
                var seen = new List<SettingsLoad>();
                do
                {
                    seen.Add(await store.LoadAsync());
                }
                while (!saves.IsCompleted);
                return seen;
            })).ToArray();

            await saves;
            var seen = (await Task.WhenAll(loads)).SelectMany(l => l).ToList();

            seen.Should().OnlyContain(l => !l.WasReset && l.Settings.LegacyDatabasePath == @"X:\Fixture\old.db");
            (await store.LoadAsync()).Settings.Should().Be(new StudioSettings(
                i % 2 == 0 ? UpdateChannel.Preview : UpdateChannel.Stable,
                SidebarCollapsed: i % 2 == 0,
                LegacyDatabasePath: @"X:\Fixture\old.db"));
        }
    }

    [Fact]
    public async Task Save_retries_while_another_process_holds_the_file_open()
    {
        WriteFile("{\"channel\":\"Stable\"}");
        var held = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var waits = 0;

        // The store's wait between tries is where the other process lets go: the test releases its handle there, so
        // nothing depends on timing.
        var store = new JsonStudioSettingsStore(SettingsPath)
        {
            RetryWait = (_, _) =>
            {
                waits++;
                held.Dispose();
                return Task.CompletedTask;
            },
        };

        await store.SaveChannelAsync(UpdateChannel.Preview);

        waits.Should().Be(1);
        (await store.LoadAsync()).Settings.Channel.Should().Be(UpdateChannel.Preview);
        Directory.GetFiles(_dir).Should().Equal(SettingsPath);
    }

    [Fact]
    public async Task Save_gives_up_with_the_original_error_and_removes_its_temp_file()
    {
        WriteFile("{\"channel\":\"Stable\"}");
        var waits = 0;
        var store = new JsonStudioSettingsStore(SettingsPath) { RetryWait = (_, _) => { waits++; return Task.CompletedTask; } };

        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var act = () => store.SaveChannelAsync(UpdateChannel.Preview);
            (await act.Should().ThrowAsync<Exception>()).Which.Should().Match<Exception>(e => e is IOException || e is UnauthorizedAccessException);
        }

        waits.Should().BeGreaterThan(0).And.BeLessThan(10, "the retry is bounded");
        Directory.GetFiles(_dir).Should().Equal(SettingsPath);
        (await store.LoadAsync()).Settings.Channel.Should().Be(UpdateChannel.Stable);
    }

    [Fact]
    public async Task Load_retries_a_sharing_violation_before_it_falls_back()
    {
        WriteFile("{\"channel\":\"Preview\"}");
        var held = new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var store = new JsonStudioSettingsStore(SettingsPath)
        {
            RetryWait = (_, _) =>
            {
                held.Dispose();
                return Task.CompletedTask;
            },
        };

        (await store.LoadAsync()).Should().Be(new SettingsLoad(new StudioSettings(UpdateChannel.Preview), WasReset: false));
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

    // Slice 6: the settings the import brings over from the old app, and the old database's path.
    private static ImportedSettings AllImported() => new(
        LoraFolders: [new FolderSetting(@"X:\Fixture\Loras", Enabled: true)],
        GalleryFolders: [new FolderSetting(@"X:\Fixture\Gallery", Enabled: false), new FolderSetting(@"X:\Fixture\Renders", Enabled: true)],
        BaseModelFolders: [new BaseModelFolderSetting(@"X:\Fixture\Checkpoints", Enabled: true, IsDefault: true)],
        DatasetStoragePath: @"X:\Fixture\Datasets",
        DatasetCategories:
        [
            new DatasetCategorySetting("Character", "People and creatures", IsDefault: true),
            new DatasetCategorySetting("Style", null, IsDefault: false),
        ],
        CivitaiApiKeyProtected: "fixture-protected-civitai",
        HuggingfaceApiKeyProtected: "fixture-protected-huggingface");

    private static readonly ImportedSettings NothingImported = new(null, null, null, null, null, null, null);

    [Fact]
    public async Task SaveImportedIfAbsent_WritesOnlyAbsentKeys()
    {
        const string mine = """[{"path":"X:\\Fixture\\Mine","enabled":false}]""";
        WriteFile("{\"channel\":\"Preview\",\"futureKey\":42,\"loraFolders\":" + mine + "}");

        var written = await Store().SaveImportedIfAbsentAsync(AllImported());

        written.Should().Equal(
            "galleryFolders", "baseModelFolders", "datasetStoragePath", "datasetCategories",
            "civitaiApiKeyProtected", "huggingfaceApiKeyProtected");

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["loraFolders"]!.ToJsonString().Should().Be(mine);
        saved["channel"]!.GetValue<string>().Should().Be("Preview");
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        // The shapes of the design's table, camelCase like the other keys.
        saved["galleryFolders"]!.ToJsonString().Should().Be(
            """[{"path":"X:\\Fixture\\Gallery","enabled":false},{"path":"X:\\Fixture\\Renders","enabled":true}]""");
        saved["baseModelFolders"]!.ToJsonString().Should().Be(
            """[{"path":"X:\\Fixture\\Checkpoints","enabled":true,"isDefault":true}]""");
        saved["datasetCategories"]!.ToJsonString().Should().Be(
            """[{"name":"Character","description":"People and creatures","isDefault":true},{"name":"Style","description":null,"isDefault":false}]""");
        saved["datasetStoragePath"]!.GetValue<string>().Should().Be(@"X:\Fixture\Datasets");
        saved["civitaiApiKeyProtected"]!.GetValue<string>().Should().Be("fixture-protected-civitai");
        saved["huggingfaceApiKeyProtected"]!.GetValue<string>().Should().Be("fixture-protected-huggingface");

        var load = await Store().LoadAsync();
        load.WasReset.Should().BeFalse();
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        var imported = load.Settings.Imported;
        var expected = AllImported();
        imported.LoraFolders.Should().Equal(new FolderSetting(@"X:\Fixture\Mine", Enabled: false));
        imported.GalleryFolders.Should().Equal(expected.GalleryFolders);
        imported.BaseModelFolders.Should().Equal(expected.BaseModelFolders);
        imported.DatasetStoragePath.Should().Be(expected.DatasetStoragePath);
        imported.DatasetCategories.Should().Equal(expected.DatasetCategories);
        imported.CivitaiApiKeyProtected.Should().Be(expected.CivitaiApiKeyProtected);
        imported.HuggingfaceApiKeyProtected.Should().Be(expected.HuggingfaceApiKeyProtected);
    }

    [Fact]
    public async Task SaveImportedIfAbsent_NullFieldsWriteNothing()
    {
        const string content = "{\"channel\":\"Preview\"}";
        WriteFile(content);

        var written = await Store().SaveImportedIfAbsentAsync(NothingImported);

        written.Should().BeEmpty();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    [Fact]
    public async Task SaveImportedIfAbsent_with_nothing_to_write_creates_no_file()
    {
        var written = await Store().SaveImportedIfAbsentAsync(NothingImported);

        written.Should().BeEmpty();
        Directory.Exists(_dir).Should().BeFalse();
    }

    [Fact]
    public async Task SaveImportedIfAbsent_on_a_fresh_install_writes_every_key()
    {
        var written = await Store().SaveImportedIfAbsentAsync(AllImported());

        written.Should().Equal(
            "loraFolders", "galleryFolders", "baseModelFolders", "datasetStoragePath", "datasetCategories",
            "civitaiApiKeyProtected", "huggingfaceApiKeyProtected");
        var load = await Store().LoadAsync();
        load.WasReset.Should().BeFalse();
        load.Settings.Imported.LoraFolders.Should().Equal(AllImported().LoraFolders);
        Directory.GetFiles(_dir).Should().Equal(SettingsPath);
    }

    // Present counts as set, whatever the value: the user may have cleared a list on purpose, and a
    // value this build cannot read may belong to a later one.
    [Fact]
    public async Task SaveImportedIfAbsent_leaves_keys_that_are_present_but_null_empty_or_odd()
    {
        WriteFile("""{"loraFolders":null,"galleryFolders":[],"baseModelFolders":7,"datasetStoragePath":null,"civitaiApiKeyProtected":""}""");

        var written = await Store().SaveImportedIfAbsentAsync(AllImported());

        written.Should().Equal("datasetCategories", "huggingfaceApiKeyProtected");
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved["loraFolders"].Should().BeNull();
        saved.ContainsKey("loraFolders").Should().BeTrue();
        saved["galleryFolders"]!.ToJsonString().Should().Be("[]");
        saved["baseModelFolders"]!.GetValue<int>().Should().Be(7);
        saved["datasetStoragePath"].Should().BeNull();
        saved.ContainsKey("datasetStoragePath").Should().BeTrue();
        saved["civitaiApiKeyProtected"]!.GetValue<string>().Should().BeEmpty();

        var imported = (await Store().LoadAsync()).Settings.Imported;
        imported.LoraFolders.Should().BeNull();
        imported.GalleryFolders.Should().BeEmpty();
        imported.BaseModelFolders.Should().BeNull();
    }

    [Theory]
    [InlineData("7")]
    [InlineData("\"X:\\\\Fixture\\\\Loras\"")]
    [InlineData("{}")]
    [InlineData("[7]")]
    [InlineData("[null]")]
    [InlineData("[{\"path\":null,\"enabled\":true}]")]
    [InlineData("[{\"enabled\":true}]")]
    [InlineData("[{\"path\":\"X:\\\\Fixture\\\\Loras\"}]")]
    [InlineData("[{\"path\":\"X:\\\\Fixture\\\\Loras\",\"enabled\":\"yes\"}]")]
    public async Task Load_ReadsImportedKeys_AndToleratesBadShapes(string loraFolders)
    {
        WriteFile("{\"channel\":\"Preview\",\"loraFolders\":" + loraFolders
            + ",\"galleryFolders\":[{\"path\":\"X:\\\\Fixture\\\\Gallery\",\"enabled\":true}]"
            + ",\"datasetStoragePath\":5,\"legacyDatabasePath\":[\"X:\\\\Fixture\\\\old.db\"]"
            + ",\"civitaiApiKeyProtected\":\"fixture-protected-civitai\"}");

        var load = await Store().LoadAsync();

        load.WasReset.Should().BeFalse();
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.Settings.LegacyDatabasePath.Should().BeNull();
        load.Settings.Imported.Should().BeEquivalentTo(NothingImported with
        {
            GalleryFolders = [new FolderSetting(@"X:\Fixture\Gallery", Enabled: true)],
            CivitaiApiKeyProtected = "fixture-protected-civitai",
        }, options => options.ComparingByMembers<ImportedSettings>().WithStrictOrdering());
    }

    [Fact]
    public async Task Load_dataset_category_without_description_keeps_the_list()
    {
        // The description is optional: an entry without it must not cost the whole list.
        WriteFile("""{"datasetCategories":[{"name":"Character","isDefault":true},{"name":"Style","description":"Looks","isDefault":false}]}""");

        var categories = (await Store().LoadAsync()).Settings.Imported.DatasetCategories;

        categories.Should().Equal(
            new DatasetCategorySetting("Character", null, IsDefault: true),
            new DatasetCategorySetting("Style", "Looks", IsDefault: false));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"channel\":\"Preview\"}")]
    public async Task Load_without_imported_keys_gives_an_imported_record_of_nulls(string content)
    {
        WriteFile(content);

        var settings = (await Store().LoadAsync()).Settings;

        settings.Imported.Should().Be(NothingImported);
        settings.LegacyDatabasePath.Should().BeNull();
    }

    [Fact]
    public async Task Legacy_database_path_round_trips_and_keeps_the_other_keys()
    {
        WriteFile("""{"channel":"Preview","futureKey":42,"loraFolders":[{"path":"X:\\Fixture\\Loras","enabled":true}]}""");

        await Store().SaveLegacyDatabasePathAsync(@"X:\Fixture\old.db");

        var load = await Store().LoadAsync();
        load.Settings.LegacyDatabasePath.Should().Be(@"X:\Fixture\old.db");
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(@"X:\Fixture\Loras", Enabled: true));
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        saved["legacyDatabasePath"]!.GetValue<string>().Should().Be(@"X:\Fixture\old.db");
    }

    [Fact]
    public async Task SaveLegacyDatabasePath_NullRemovesKey()
    {
        WriteFile("""{"channel":"Preview","futureKey":42,"legacyDatabasePath":"X:\\Fixture\\old.db"}""");

        await Store().SaveLegacyDatabasePathAsync(null);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved.ContainsKey("legacyDatabasePath").Should().BeFalse();
        saved["channel"]!.GetValue<string>().Should().Be("Preview");
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        (await Store().LoadAsync()).Settings.LegacyDatabasePath.Should().BeNull();
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    [InlineData("{\"channel\":\"Preview\",\"channel\":\"Preview\"}")]
    public async Task SaveImportedIfAbsent_UnusableFile_Throws(string content)
    {
        WriteFile(content);

        var import = () => Store().SaveImportedIfAbsentAsync(AllImported());
        var legacy = () => Store().SaveLegacyDatabasePathAsync(@"X:\Fixture\old.db");
        var clearLegacy = () => Store().SaveLegacyDatabasePathAsync(null);

        await import.Should().ThrowAsync<InvalidDataException>();
        await legacy.Should().ThrowAsync<InvalidDataException>();
        await clearLegacy.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
        (await Store().LoadAsync()).WasReset.Should().BeTrue();
    }

    [Fact]
    public async Task Concurrent_import_and_channel_saves_keep_both()
    {
        var store = Store();

        await Task.WhenAll(
            Task.Run(() => store.SaveImportedIfAbsentAsync(AllImported())),
            Task.Run(() => store.SaveChannelAsync(UpdateChannel.Preview)),
            Task.Run(() => store.SaveLegacyDatabasePathAsync(@"X:\Fixture\old.db")));

        var settings = (await store.LoadAsync()).Settings;
        settings.Channel.Should().Be(UpdateChannel.Preview);
        settings.LegacyDatabasePath.Should().Be(@"X:\Fixture\old.db");
        settings.Imported.LoraFolders.Should().Equal(AllImported().LoraFolders);
        settings.Imported.HuggingfaceApiKeyProtected.Should().Be("fixture-protected-huggingface");
    }

    // The LoRA Viewer's saved base-model filter (owner, 2026-12-12).
    [Fact]
    public async Task LoraViewerBaseModels_round_trip_in_the_order_given()
    {
        await Store().SaveLoraViewerBaseModelsAsync(["SDXL 1.0", "Flux.1 D", "Unknown"]);

        (await Store().LoadAsync()).Settings.LoraViewerBaseModels.Should().Equal("SDXL 1.0", "Flux.1 D", "Unknown");
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["loraViewerBaseModels"]!.ToJsonString()
            .Should().Be("""["SDXL 1.0","Flux.1 D","Unknown"]""");
    }

    [Fact]
    public async Task LoraViewerBaseModels_missing_loads_null()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        var load = await Store().LoadAsync();

        load.Settings.LoraViewerBaseModels.Should().BeNull();
        load.WasReset.Should().BeFalse();
    }

    [Theory]
    [InlineData("\"SDXL 1.0\"")]
    [InlineData("7")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("[\"SDXL 1.0\",7]")]
    [InlineData("[\"SDXL 1.0\",null]")]
    [InlineData("[\"SDXL 1.0\",\"\"]")]
    [InlineData("[[\"SDXL 1.0\"]]")]
    public async Task LoraViewerBaseModels_that_are_not_a_list_of_names_load_null_without_reset(string value)
    {
        WriteFile("{\"channel\":\"Preview\",\"loraViewerBaseModels\":" + value + "}");

        var load = await Store().LoadAsync();

        load.Settings.LoraViewerBaseModels.Should().BeNull();
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveLoraViewerBaseModels_empty_removes_the_key()
    {
        WriteFile("""{"channel":"Preview","futureKey":42,"loraViewerBaseModels":["Pony"]}""");

        await Store().SaveLoraViewerBaseModelsAsync([]);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved.ContainsKey("loraViewerBaseModels").Should().BeFalse();
        saved["channel"]!.GetValue<string>().Should().Be("Preview");
        saved["futureKey"]!.GetValue<int>().Should().Be(42);
        (await Store().LoadAsync()).Settings.LoraViewerBaseModels.Should().BeNull();
    }

    [Fact]
    public async Task SaveLoraViewerBaseModels_empty_on_a_fresh_install_creates_no_file()
    {
        await Store().SaveLoraViewerBaseModelsAsync([]);

        Directory.Exists(_dir).Should().BeFalse();
    }

    [Fact]
    public async Task SaveLoraViewerBaseModels_keeps_every_other_key_as_it_was()
    {
        const string folders = """[{"path":"X:\\Fixture\\Loras","enabled":true}]""";
        WriteFile("{\"channel\":\"Nope\",\"sidebarCollapsed\":true,\"contentMode\":\"Nsfw\",\"legacyDatabasePath\":\"X:\\\\Fixture\\\\old.db\","
            + "\"loraFolders\":" + folders + ",\"futureKey\":{\"a\":[1,2]}}");

        await Store().SaveLoraViewerBaseModelsAsync(["Pony"]);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["sidebarCollapsed"]!.GetValue<bool>().Should().BeTrue();
        saved["contentMode"]!.GetValue<string>().Should().Be("Nsfw");
        saved["legacyDatabasePath"]!.GetValue<string>().Should().Be(@"X:\Fixture\old.db");
        saved["loraFolders"]!.ToJsonString().Should().Be(folders);
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["loraViewerBaseModels"]!.ToJsonString().Should().Be("""["Pony"]""");
    }

    // Review round 1: a list with an empty name would be written, then read back as no saved filter at all.
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task SaveLoraViewerBaseModels_refuses_an_empty_name_and_writes_nothing(string? name)
    {
        const string content = """{"channel":"Preview","loraViewerBaseModels":["Pony"]}""";
        WriteFile(content);

        var save = () => Store().SaveLoraViewerBaseModelsAsync(["SDXL 1.0", name!]);

        await save.Should().ThrowAsync<ArgumentException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
        (await Store().LoadAsync()).Settings.LoraViewerBaseModels.Should().Equal("Pony");
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    [InlineData("{\"channel\":\"Preview\",\"channel\":\"Preview\"}")]
    public async Task SaveLoraViewerBaseModels_never_replaces_an_unusable_file(string content)
    {
        WriteFile(content);

        var save = () => Store().SaveLoraViewerBaseModelsAsync(["Pony"]);
        var clear = () => Store().SaveLoraViewerBaseModelsAsync([]);

        await save.Should().ThrowAsync<InvalidDataException>();
        await clear.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
        (await Store().LoadAsync()).WasReset.Should().BeTrue();
    }

    // The LoRA Viewer's sort order (#30).
    [Theory]
    [InlineData(LoraSort.NameAsc)]
    [InlineData(LoraSort.RecentlyAdded)]
    [InlineData(LoraSort.RecentlyPublished)]
    public async Task LoraViewerSort_round_trips(LoraSort sort)
    {
        await Store().SaveLoraViewerSortAsync(sort);

        (await Store().LoadAsync()).Settings.LoraViewerSort.Should().Be(sort);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["loraViewerSort"]!.GetValue<string>().Should().Be(sort.ToString());
    }

    // Review round 1: the page does not wait for one save before the next; the last order picked is the one kept.
    [Fact]
    public async Task SaveLoraViewerSort_several_at_once_keep_the_last_one()
    {
        var store = Store();

        for (var round = 0; round < 20; round++)
        {
            await Task.WhenAll(
                store.SaveLoraViewerSortAsync(LoraSort.RecentlyAdded),
                store.SaveLoraViewerSortAsync(LoraSort.NameAsc),
                store.SaveLoraViewerSortAsync(LoraSort.RecentlyAdded),
                store.SaveLoraViewerSortAsync(LoraSort.RecentlyPublished));

            (await store.LoadAsync()).Settings.LoraViewerSort.Should().Be(LoraSort.RecentlyPublished);
        }
    }

    [Fact]
    public async Task LoraViewerSort_missing_loads_name_order()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        var load = await Store().LoadAsync();

        load.Settings.LoraViewerSort.Should().Be(LoraSort.NameAsc);
        load.WasReset.Should().BeFalse();
    }

    [Theory]
    [InlineData("\"Nope\"")]
    [InlineData("\"recentlyadded\"")]
    [InlineData("\"1\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    public async Task LoraViewerSort_unusable_loads_name_order_without_reset(string value)
    {
        WriteFile("{\"channel\":\"Preview\",\"loraViewerSort\":" + value + "}");

        var load = await Store().LoadAsync();

        load.Settings.LoraViewerSort.Should().Be(LoraSort.NameAsc);
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveLoraViewerSort_keeps_every_other_key_as_it_was()
    {
        WriteFile("""{"channel":"Nope","loraViewerBaseModels":["Pony"],"futureKey":{"a":[1,2]}}""");

        await Store().SaveLoraViewerSortAsync(LoraSort.RecentlyAdded);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["loraViewerBaseModels"]!.ToJsonString().Should().Be("""["Pony"]""");
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["loraViewerSort"]!.GetValue<string>().Should().Be("RecentlyAdded");
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    [InlineData("{\"channel\":\"Preview\",\"channel\":\"Preview\"}")]
    public async Task SaveLoraViewerSort_never_replaces_an_unusable_file(string content)
    {
        WriteFile(content);

        var save = () => Store().SaveLoraViewerSortAsync(LoraSort.RecentlyAdded);

        await save.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    // ---------- the Gallery's layout (#74) ----------

    [Theory]
    [InlineData(GalleryLayout.Showcase)]
    [InlineData(GalleryLayout.Grid)]
    [InlineData(GalleryLayout.Masonry)]
    public async Task GalleryLayout_round_trips(GalleryLayout layout)
    {
        await Store().SaveGalleryLayoutAsync(layout);

        (await Store().LoadAsync()).Settings.GalleryLayout.Should().Be(layout);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["galleryLayout"]!.GetValue<string>().Should().Be(layout.ToString());
    }

    [Fact]
    public async Task GalleryLayout_missing_loads_showcase()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        var load = await Store().LoadAsync();

        load.Settings.GalleryLayout.Should().Be(GalleryLayout.Showcase);
        load.WasReset.Should().BeFalse();
    }

    // The first: a layout a later Studio adds, as "Masonry" (#84) was for the one before.
    [Theory]
    [InlineData("\"Mosaic\"")]
    [InlineData("\"grid\"")]
    [InlineData("\"1\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task GalleryLayout_unusable_loads_showcase_without_reset(string value)
    {
        WriteFile("{\"channel\":\"Preview\",\"galleryLayout\":" + value + "}");

        var load = await Store().LoadAsync();

        load.Settings.GalleryLayout.Should().Be(GalleryLayout.Showcase);
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveGalleryLayout_keeps_every_other_key_as_it_was()
    {
        WriteFile("""{"channel":"Nope","galleryFolders":[{"path":"E:\\a","enabled":true}],"futureKey":{"a":[1,2]}}""");

        await Store().SaveGalleryLayoutAsync(GalleryLayout.Grid);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["galleryFolders"]![0]!["path"]!.GetValue<string>().Should().Be(@"E:\a");
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["galleryLayout"]!.GetValue<string>().Should().Be("Grid");
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    public async Task SaveGalleryLayout_never_replaces_an_unusable_file(string content)
    {
        WriteFile(content);

        var save = () => Store().SaveGalleryLayoutAsync(GalleryLayout.Grid);

        await save.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    // ---------- the Image Comparer's view (#113) ----------

    [Theory]
    [InlineData(CompareLayout.Slider)]
    [InlineData(CompareLayout.SideBySide)]
    public async Task ComparerView_round_trips(CompareLayout layout)
    {
        WriteFile("{\"channel\":\"Nope\"}");

        await Store().SaveComparerViewAsync(layout);

        (await Store().LoadAsync()).Settings.ComparerView.Should().Be(layout);
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["comparerView"]!.GetValue<string>().Should().Be(layout.ToString());
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
    }

    [Theory]
    [InlineData("{\"channel\":\"Preview\"}")]
    [InlineData("{\"channel\":\"Preview\",\"comparerView\":\"Difference\"}")]
    [InlineData("{\"channel\":\"Preview\",\"comparerView\":1}")]
    public async Task ComparerView_missing_or_unusable_loads_slider_without_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        load.Settings.ComparerView.Should().Be(CompareLayout.Slider);
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveComparerView_never_replaces_an_unusable_file()
    {
        WriteFile("[]");

        await FluentActions.Awaiting(() => Store().SaveComparerViewAsync(CompareLayout.SideBySide)).Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be("[]");
    }

    [Theory]
    [InlineData(CompareBar.Shown)]
    [InlineData(CompareBar.AutoHide)]
    [InlineData(CompareBar.Hidden)]
    public async Task ComparerBar_round_trips(CompareBar bar)
    {
        WriteFile("{\"channel\":\"Nope\",\"comparerView\":\"SideBySide\"}");

        await Store().SaveComparerBarAsync(bar);

        var settings = (await Store().LoadAsync()).Settings;
        settings.ComparerBar.Should().Be(bar);
        settings.ComparerView.Should().Be(CompareLayout.SideBySide);
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["comparerBar"]!.GetValue<string>().Should().Be(bar.ToString());
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
    }

    [Theory]
    [InlineData("{\"channel\":\"Preview\"}")]
    [InlineData("{\"channel\":\"Preview\",\"comparerBar\":\"Floating\"}")]
    [InlineData("{\"channel\":\"Preview\",\"comparerBar\":2}")]
    public async Task ComparerBar_missing_or_unusable_loads_shown_without_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        load.Settings.ComparerBar.Should().Be(CompareBar.Shown);
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveComparerBar_never_replaces_an_unusable_file()
    {
        WriteFile("[]");

        await FluentActions.Awaiting(() => Store().SaveComparerBarAsync(CompareBar.Hidden)).Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be("[]");
    }

    // ---------- the Gallery's toolbar (#76) ----------

    private static readonly GalleryViewSetting SavedView = new(
        GallerySort.NameZToA, GalleryDateRange.Last6Months, GalleryGrouping.Folder, GalleryKinds.Videos, IncludeSubFolders: false, FavoritesOnly: true,
        TileSize: 260);

    [Fact]
    public async Task GalleryView_round_trips()
    {
        await Store().SaveGalleryViewAsync(SavedView);

        (await Store().LoadAsync()).Settings.GalleryView.Should().Be(SavedView);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["galleryView"]!.ToJsonString().Should().Be(
            """{"sort":"NameZToA","date":"Last6Months","group":"Folder","kinds":"Videos","includeSubFolders":false,"favoritesOnly":true,"tileSize":260}""");
    }

    [Fact]
    public async Task GalleryView_every_word_round_trips()
    {
        foreach (var sort in Enum.GetValues<GallerySort>()) await RoundTrips(SavedView with { Sort = sort });
        foreach (var date in Enum.GetValues<GalleryDateRange>()) await RoundTrips(SavedView with { Date = date });
        foreach (var group in Enum.GetValues<GalleryGrouping>()) await RoundTrips(SavedView with { Group = group });
        foreach (var kinds in Enum.GetValues<GalleryKinds>()) await RoundTrips(SavedView with { Kinds = kinds });

        async Task RoundTrips(GalleryViewSetting view)
        {
            await Store().SaveGalleryViewAsync(view);
            (await Store().LoadAsync()).Settings.GalleryView.Should().Be(view);
        }
    }

    [Theory]
    [InlineData("""{"channel":"Preview"}""")]
    [InlineData("""{"channel":"Preview","galleryView":null}""")]
    [InlineData("""{"channel":"Preview","galleryView":"NewestFirst"}""")]
    [InlineData("""{"channel":"Preview","galleryView":[]}""")]
    [InlineData("""{"channel":"Preview","galleryView":{}}""")]
    [InlineData("""{"channel":"Preview","galleryView":{"sort":"NameAToZ","sort":"NameZToA"}}""")]
    public async Task GalleryView_missing_or_unusable_is_the_first_starts_without_a_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        load.Settings.GalleryView.Should().Be(new GalleryViewSetting(
            GallerySort.NewestFirst, GalleryDateRange.AllTime, GalleryGrouping.None, GalleryKinds.All, IncludeSubFolders: true, FavoritesOnly: false, TileSize: 180));
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    // One field at a time: what is missing or unknown is its own default, and the others stay.
    [Theory]
    [InlineData("sort", "null")]
    [InlineData("sort", "\"nameZToA\"")]
    [InlineData("sort", "\"BySize\"")]
    [InlineData("sort", "\"3\"")]
    [InlineData("sort", "3")]
    [InlineData("date", "\"LastWeek\"")]
    [InlineData("date", "{}")]
    [InlineData("group", "\"Tag\"")]
    [InlineData("group", "[]")]
    [InlineData("kinds", "\"Sounds\"")]
    [InlineData("kinds", "true")]
    [InlineData("includeSubFolders", "\"no\"")]
    [InlineData("includeSubFolders", "0")]
    [InlineData("favoritesOnly", "\"yes\"")]
    [InlineData("favoritesOnly", "1")]
    [InlineData("tileSize", "\"260\"")]
    [InlineData("tileSize", "260.5")]
    [InlineData("tileSize", "null")]
    public async Task GalleryView_a_field_that_is_unknown_falls_back_alone(string field, string value)
    {
        await Store().SaveGalleryViewAsync(SavedView);
        var document = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        foreach (var isMissing in new[] { false, true })
        {
            if (isMissing) document["galleryView"]!.AsObject().Remove(field);
            else document["galleryView"]![field] = JsonNode.Parse(value);
            WriteFile(document.ToJsonString());

            var load = await Store().LoadAsync();

            var defaults = GalleryViewSetting.Default;
            load.Settings.GalleryView.Should().Be(field switch
            {
                "sort" => SavedView with { Sort = defaults.Sort },
                "date" => SavedView with { Date = defaults.Date },
                "group" => SavedView with { Group = defaults.Group },
                "kinds" => SavedView with { Kinds = defaults.Kinds },
                "includeSubFolders" => SavedView with { IncludeSubFolders = defaults.IncludeSubFolders },
                "favoritesOnly" => SavedView with { FavoritesOnly = defaults.FavoritesOnly },
                _ => SavedView with { TileSize = defaults.TileSize }
            });
            load.WasReset.Should().BeFalse();
        }
    }

    [Theory]
    [InlineData(9999, 360)]
    [InlineData(-1, 120)]
    [InlineData(205, 200)]
    public async Task GalleryView_a_tile_size_the_slider_does_not_have_is_the_nearest(int written, int read)
    {
        WriteFile("{\"galleryView\":{\"tileSize\":" + written + "}}");

        (await Store().LoadAsync()).Settings.GalleryView.TileSize.Should().Be(read);
    }

    [Fact]
    public async Task SaveGalleryView_keeps_every_other_key_as_it_was()
    {
        WriteFile("""{"channel":"Nope","galleryLayout":"Grid","galleryView":{"sort":"NameAToZ","later":1},"futureKey":{"a":[1,2]}}""");

        await Store().SaveGalleryViewAsync(SavedView);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["galleryLayout"]!.GetValue<string>().Should().Be("Grid");
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["galleryView"]!["sort"]!.GetValue<string>().Should().Be("NameZToA");
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    public async Task SaveGalleryView_never_replaces_an_unusable_file(string content)
    {
        WriteFile(content);

        var save = () => Store().SaveGalleryViewAsync(SavedView);

        await save.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    // ---------- Browse Civitai's saved filter (#44) ----------

    private static readonly BrowseFilterSetting SavedFilter = new("LoCon", ["Pony", "SDXL 1.0"], "MostDownloaded", "Month", false, true, false);

    [Fact]
    public async Task BrowseCivitaiFilter_Save_ThenLoad_RoundTrips()
    {
        await Store().SaveBrowseCivitaiFilterAsync(SavedFilter);

        var loaded = (await Store().LoadAsync()).Settings.BrowseCivitaiFilter;
        loaded.Should().NotBeNull();
        loaded!.Should().BeEquivalentTo(SavedFilter, o => o.WithStrictOrdering());
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["browseCivitaiFilter"]!.ToJsonString().Should().Be(
            """{"types":"LoCon","baseModels":["Pony","SDXL 1.0"],"sort":"MostDownloaded","period":"Month","showInstalled":false,"showEarlyAccess":true,"showPaid":false}""");
    }

    [Fact]
    public async Task BrowseCivitaiFilter_NoBaseModels_RoundTrips()
    {
        await Store().SaveBrowseCivitaiFilterAsync(SavedFilter with { BaseModels = [] });

        (await Store().LoadAsync()).Settings.BrowseCivitaiFilter!.BaseModels.Should().BeEmpty();
    }

    [Fact]
    public async Task BrowseCivitaiFilter_Missing_IsNoFilter()
    {
        WriteFile("{\"channel\":\"Preview\"}");

        var load = await Store().LoadAsync();

        load.Settings.BrowseCivitaiFilter.Should().BeNull();
        load.WasReset.Should().BeFalse();
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"Newest\"")]
    [InlineData("[]")]
    [InlineData("""{"types":"LoCon","baseModels":["Pony"],"sort":"Newest","period":"Month","showInstalled":true,"showEarlyAccess":true}""")]
    [InlineData("""{"types":"LoCon","baseModels":["Pony"],"sort":"Newest","period":"Month","showInstalled":"yes","showEarlyAccess":true,"showPaid":true}""")]
    [InlineData("""{"types":"LoCon","baseModels":["Pony",""],"sort":"Newest","period":"Month","showInstalled":true,"showEarlyAccess":true,"showPaid":true}""")]
    [InlineData("""{"types":"LoCon","baseModels":[null],"sort":"Newest","period":"Month","showInstalled":true,"showEarlyAccess":true,"showPaid":true}""")]
    [InlineData("""{"types":null,"baseModels":[],"sort":"Newest","period":"Month","showInstalled":true,"showEarlyAccess":true,"showPaid":true}""")]
    [InlineData("""{"types":"","baseModels":[],"sort":"Newest","period":"Month","showInstalled":true,"showEarlyAccess":true,"showPaid":true}""")]
    [InlineData("""{"types":"LoCon","sort":"Newest","period":"Month","showInstalled":true,"showEarlyAccess":true,"showPaid":true}""")]
    public async Task BrowseCivitaiFilter_AnUnusableShape_IsNoFilter_WithoutReset(string value)
    {
        WriteFile("{\"channel\":\"Preview\",\"browseCivitaiFilter\":" + value + "}");

        var load = await Store().LoadAsync();

        load.Settings.BrowseCivitaiFilter.Should().BeNull("a half-read filter would search for something nobody saved");
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveBrowseCivitaiFilter_KeepsUnknownKeys()
    {
        WriteFile("""{"channel":"Nope","loraViewerBaseModels":["Pony"],"futureKey":{"a":[1,2]}}""");

        await Store().SaveBrowseCivitaiFilterAsync(SavedFilter);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["loraViewerBaseModels"]!.ToJsonString().Should().Be("""["Pony"]""");
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["browseCivitaiFilter"]!["sort"]!.GetValue<string>().Should().Be("MostDownloaded");
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    public async Task SaveBrowseCivitaiFilter_UnusableFile_Throws(string content)
    {
        WriteFile(content);

        var save = () => Store().SaveBrowseCivitaiFilterAsync(SavedFilter);

        await save.Should().ThrowAsync<InvalidDataException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    [Fact]
    public async Task SaveBrowseCivitaiFilter_RefusesWhatALoadCouldNotRead_BeforeWriting()
    {
        var emptyName = () => Store().SaveBrowseCivitaiFilterAsync(SavedFilter with { BaseModels = ["Pony", ""] });
        var emptyWord = () => Store().SaveBrowseCivitaiFilterAsync(SavedFilter with { Sort = "" });

        await emptyName.Should().ThrowAsync<ArgumentException>();
        await emptyWord.Should().ThrowAsync<ArgumentException>();
        File.Exists(SettingsPath).Should().BeFalse();
    }

    // ---------- datasets (#36) ----------

    [Fact]
    public async Task Datasets_round_trip()
    {
        await Store().SaveDatasetsFlattenedAsync(true);
        await Store().SaveAiToolkitFolderAsync(@"X:\AI\ai-toolkit");
        await Store().SaveDatasetFolderAsync(@"X:\Datasets");

        var settings = (await Store().LoadAsync()).Settings;
        (settings.DatasetsFlattened, settings.AiToolkitFolder, settings.Imported.DatasetStoragePath)
            .Should().Be((true, @"X:\AI\ai-toolkit", @"X:\Datasets"));
    }

    [Theory]
    [InlineData("""{"channel":"Preview"}""")]
    [InlineData("""{"channel":"Preview","datasetsFlattened":"yes","aiToolkitFolder":7}""")]
    [InlineData("""{"channel":"Preview","datasetsFlattened":null,"aiToolkitFolder":null}""")]
    public async Task Datasets_missing_or_unusable_is_the_default_without_a_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        (load.Settings.DatasetsFlattened, load.Settings.AiToolkitFolder, load.WasReset).Should().Be((false, null, false));
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
    }

    [Fact]
    public async Task Datasets_saves_keep_every_other_key_as_it_was()
    {
        WriteFile("""{"channel":"Nope","datasetCategories":[{"name":"Own"}],"futureKey":{"a":[1,2]}}""");

        await Store().SaveDatasetsFlattenedAsync(true);
        await Store().SaveDatasetFolderAsync(@"X:\Datasets");

        var document = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        document["channel"]!.GetValue<string>().Should().Be("Nope");
        document["datasetCategories"]!.ToJsonString().Should().Be("""[{"name":"Own"}]""");
        document["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
    }

    [Fact]
    public async Task Datasets_saves_never_replace_an_unusable_file()
    {
        WriteFile("{ broken");

        foreach (var save in new Func<Task>[]
                 {
                     () => Store().SaveDatasetsFlattenedAsync(true), () => Store().SaveAiToolkitFolderAsync("x"), () => Store().SaveDatasetFolderAsync("x")
                 })
        {
            await save.Should().ThrowAsync<InvalidDataException>();
        }

        File.ReadAllText(SettingsPath).Should().Be("{ broken");
    }

    // ---------- the installations (#166) ----------

    [Fact]
    public async Task Installations_round_trip_and_a_kind_of_a_newer_studio_stays_as_it_is()
    {
        WriteFile("""{"channel":"Preview","installations":[{"id":"a","name":"New","folder":"X:\\New","kind":"FromTheFuture"}],"futureKey":1}""");

        var after = await Store().EditInstallationsAsync(list => [.. list, new InstallationSetting("b", "Mine", @"X:\Mine", "AiToolkit", null, true)]);
        await Store().SaveOldInstallationsSettledAsync();

        InstallationSetting[] expected = [new("a", "New", @"X:\New", "FromTheFuture"), new("b", "Mine", @"X:\Mine", "AiToolkit", null, true)];
        after.Should().Equal(expected);
        var settings = (await Store().LoadAsync()).Settings;
        settings.Installations.Should().Equal(expected);
        settings.OldInstallationsSettled.Should().BeTrue();
        (settings.Channel, JsonNode.Parse(File.ReadAllText(SettingsPath))!["futureKey"]!.GetValue<int>()).Should().Be((UpdateChannel.Preview, 1));
    }

    [Theory]
    [InlineData("""{"channel":"Preview"}""")]
    [InlineData("""{"channel":"Preview","installations":"no","oldInstallationsSettled":"yes"}""")]
    [InlineData("""{"channel":"Preview","installations":[{"id":"a"}]}""")]
    public async Task Installations_missing_or_unusable_are_none_without_a_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        load.Settings.Installations.Should().BeEmpty();
        (load.Settings.OldInstallationsSettled, load.WasReset).Should().Be((false, false));
    }

    [Fact]
    public async Task An_edit_of_the_installations_that_changes_nothing_writes_nothing()
    {
        (await Store().EditInstallationsAsync(_ => null)).Should().BeEmpty();
        File.Exists(SettingsPath).Should().BeFalse();
    }

    // ---------- the engine and the caption dialog (#117) ----------

    [Fact]
    public async Task Engine_and_captions_round_trip()
    {
        await Store().SaveEngineFolderAsync(@"X:\DiffusionNexusEngine");
        await Store().SaveCaptionDialogAsync(new CaptionDialogSetting("Describe it.", 40, "watermark, text"));

        var settings = (await Store().LoadAsync()).Settings;
        settings.EngineFolder.Should().Be(@"X:\DiffusionNexusEngine");
        settings.CaptionDialog.Should().Be(new CaptionDialogSetting("Describe it.", 40, "watermark, text"));

        await Store().SaveEngineFolderAsync(null);
        await Store().SaveCaptionDialogAsync(settings.CaptionDialog with { MostWords = null });

        settings = (await Store().LoadAsync()).Settings;
        settings.EngineFolder.Should().BeNull();
        settings.CaptionDialog.Should().Be(new CaptionDialogSetting("Describe it.", null, "watermark, text"));
        JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject().ContainsKey("engineFolder").Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"channel":"Preview"}""")]
    [InlineData("""{"channel":"Preview","engineFolder":7,"captionDialog":"yes"}""")]
    [InlineData("""{"channel":"Preview","engineFolder":null,"captionDialog":{"instruction":3,"mostWords":"4","leaveOut":[]}}""")]
    [InlineData("""{"channel":"Preview","captionDialog":{"mostWords":0}}""")]
    [InlineData("""{"channel":"Preview","captionDialog":{"instruction":"a","instruction":"b"}}""")]
    public async Task Engine_and_captions_missing_or_unusable_is_the_default_without_a_reset(string content)
    {
        WriteFile(content);

        var load = await Store().LoadAsync();

        (load.Settings.EngineFolder, load.Settings.CaptionDialog, load.WasReset).Should().Be((null, CaptionDialogSetting.Default, false));
        load.Settings.Channel.Should().Be(UpdateChannel.Preview);
        CaptionDialogSetting.Default.Should().Be(new CaptionDialogSetting(CaptionAsk.Default.Instruction, 200, ""));
    }

    // Beside the user's own text, one that was changed (#163). Anything that is no text there is none.
    [Theory]
    [InlineData("""{"instruction":"Nose.","mostWords":40,"leaveOut":"hat","from":"Portraits"}""", "Nose.", 40, "hat", "Portraits")]
    [InlineData("""{"instruction":"Nose.","mostWords":-1,"from":7}""", "Nose.", null, "", null)]
    [InlineData("""{"instruction":" "}""", null, null, null, null)]
    [InlineData("7", null, null, null, null)]
    [InlineData("null", null, null, null, null)]
    public async Task CaptionDialog_reads_the_other_text(string other, string? instruction, int? words, string? leaveOut, string? from)
    {
        WriteFile("""{"captionDialog":{"instruction":"a","own":"Mine.","other":OTHER}}""".Replace("OTHER", other));

        var dialog = (await Store().LoadAsync()).Settings.CaptionDialog;

        (dialog.Instruction, dialog.Own, dialog.Other).Should().Be(("a", "Mine.", instruction is null ? null : new KeptCaption(instruction, words, leaveOut!, from)));
        await Store().SaveCaptionDialogAsync(dialog);
        (await Store().LoadAsync()).Settings.CaptionDialog.Should().Be(dialog);
    }

    // Whatever is chosen after it: a text somebody wrote himself is not lost (review round 1 of #161).
    [Fact]
    public async Task CaptionDialog_keeps_the_own_text()
    {
        await Store().SaveCaptionDialogAsync(CaptionDialogSetting.Default with { Own = "Say it.", OwnMostWords = 40 });
        (await Store().LoadAsync()).Settings.CaptionDialog.Should().Be(CaptionDialogSetting.Default with { Own = "Say it.", OwnMostWords = 40 });

        await Store().SaveCaptionDialogAsync(CaptionDialogSetting.Default);
        (await Store().LoadAsync()).Settings.CaptionDialog.Own.Should().BeNull();
    }

    // ---------- the user's own presets (#173) ----------

    private static readonly CaptionPreset Portraits = new("Portraits", "Describe the face.", 40, "hat, text"), Places = new("Places", "Say where it is.", null, "");

    [Fact]
    public async Task CaptionPresets_are_saved_and_read()
    {
        (await Store().LoadAsync()).Settings.CaptionPresets.Should().BeEmpty();
        await Store().EditCaptionPresetsAsync(_ => [Portraits]);
        (await Store().EditCaptionPresetsAsync(now => [.. now, Places])).Should().Equal(Portraits, Places);
        (await Store().LoadAsync()).Settings.CaptionPresets.Should().Equal(Portraits, Places);

        (await Store().EditCaptionPresetsAsync(_ => null)).Should().Equal(Portraits, Places);
        await Store().SaveCaptionDialogAsync(CaptionDialogSetting.Default with { Preset = "Portraits", Own = "x", OwnPreset = "Places", OwnLeaveOut = "y", PlainLeaveOut = "z", PlainIsTyped = true });
        var settings = (await Store().LoadAsync()).Settings;
        settings.CaptionPresets.Should().HaveCount(2);
        settings.CaptionDialog.Should().Be(CaptionDialogSetting.Default with { Preset = "Portraits", Own = "x", OwnPreset = "Places", OwnLeaveOut = "y", PlainLeaveOut = "z", PlainIsTyped = true });
    }

    // In one write: between two, a Studio that ends would bring the old text back.
    [Fact]
    public async Task CaptionPresets_take_the_dialogs_setting_along()
    {
        var left = new CaptionDialogSetting("Describe the face.", 40, "hat, text") { Preset = "Portraits", PlainLeaveOut = "watermark", PlainMostWords = 120 };
        await Store().EditCaptionPresetsAsync(_ => [Portraits], (_, _) => throw new InvalidOperationException("nothing is there yet"));
        (await Store().LoadAsync()).Settings.CaptionDialog.Should().Be(CaptionDialogSetting.Default);
        await Store().SaveCaptionDialogAsync(left);

        await Store().EditCaptionPresetsAsync(_ => null, (_, _) => throw new InvalidOperationException("nothing was changed"));
        await Store().EditCaptionPresetsAsync(_ => [Places], (last, before) =>
        {
            (last, before.Single()).Should().Be((left, Portraits));
            return last with { Preset = "Places" };
        });

        (await Store().LoadAsync()).Settings.CaptionDialog.Should().Be(left with { Preset = "Places" });
    }

    // A newer Studio's, or a slip of somebody's hand: it is left out, and not thrown away with the next save.
    [Fact]
    public async Task CaptionPresets_nobody_can_read_are_left_out_and_stay()
    {
        WriteFile("""
            {"captionPresets":[{"name":"Portraits","instruction":"Describe the face.","mostWords":40,"leaveOut":"hat, text"},17,null,{"name":"No text"},
            {"name":"Odd","instruction":"x","mostWords":"many","leaveOut":""},{"name":"portraits","instruction":"twice","mostWords":null,"leaveOut":""}]}
            """);

        (await Store().LoadAsync()).Settings.CaptionPresets.Should().Equal(Portraits);
        await Store().EditCaptionPresetsAsync(now => [.. now, Places]);
        (await Store().LoadAsync()).Settings.CaptionPresets.Should().Equal(Portraits, Places);
        File.ReadAllText(SettingsPath).Should().Contain("No text").And.Contain("many").And.Contain("twice");
    }

    [Theory]
    [InlineData("""{"captionPresets":"none"}""")]
    [InlineData("""{"captionPresets":{"name":"x"}}""")]
    public async Task CaptionPresets_that_are_no_list_are_none(string file)
    {
        WriteFile(file);
        (await Store().LoadAsync()).Settings.CaptionPresets.Should().BeEmpty();
    }

    // One value nobody can read does not cost the others.
    [Fact]
    public async Task CaptionDialog_is_read_part_by_part()
    {
        WriteFile("""{"captionDialog":{"instruction":"Describe it.","mostWords":"many","leaveOut":"text"}}""");

        (await Store().LoadAsync()).Settings.CaptionDialog.Should().Be(new CaptionDialogSetting("Describe it.", null, "text"));
    }

    [Fact]
    public async Task Engine_and_captions_saves_never_replace_an_unusable_file()
    {
        WriteFile("{ broken");

        foreach (var save in new Func<Task>[]
                 {
                     () => Store().SaveEngineFolderAsync("x"), () => Store().SaveEngineFolderAsync(null),
                     () => Store().SaveCaptionDialogAsync(CaptionDialogSetting.Default)
                 })
        {
            await save.Should().ThrowAsync<InvalidDataException>();
        }

        File.ReadAllText(SettingsPath).Should().Be("{ broken");
    }

    // ---------- folders, the folder rule and the keys (#42) ----------

    // The edits are THE way to change a folder list: each works on what the file holds at that moment (review round 1).
    [Fact]
    public async Task EditLoraFolders_ThenLoad_GivesTheSameList_InOrder()
    {
        FolderSetting[] folders =
        [
            new(@"X:\Fixture\Loras", Enabled: true),
            new(@"X:\Fixture\Old", Enabled: false),
            new(@"Y:\More", Enabled: true),
        ];
        IReadOnlyList<FolderSetting>? seen = null;

        var after = await Store().EditLoraFoldersAsync(current =>
        {
            seen = current;
            return folders;
        });

        seen.Should().BeEmpty("there was no key");
        after.Should().Equal(folders);
        (await Store().LoadAsync()).Settings.Imported.LoraFolders.Should().Equal(folders);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["loraFolders"]!.ToJsonString().Should().Be(
            """[{"path":"X:\\Fixture\\Loras","enabled":true},{"path":"X:\\Fixture\\Old","enabled":false},{"path":"Y:\\More","enabled":true}]""");
    }

    // An absent key would let "Import again" bring the old app's folders back.
    [Fact]
    public async Task EditLoraFolders_ToEmpty_WritesAnEmptyList_AndImportDoesNotFillIt()
    {
        WriteFile("""{"channel":"Preview","loraFolders":[{"path":"X:\\Fixture\\Loras","enabled":true}]}""");

        await Store().EditLoraFoldersAsync(_ => []);
        var written = await Store().SaveImportedIfAbsentAsync(AllImported());

        written.Should().NotContain("loraFolders");
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["loraFolders"]!.ToJsonString().Should().Be("[]");
        (await Store().LoadAsync()).Settings.Imported.LoraFolders.Should().BeEmpty();
    }

    // Review round 1: a page that opened before an import added its folders must not write over them.
    [Fact]
    public async Task EditLoraFolders_WorksOnWhatTheFileHolds()
    {
        var store = Store();
        // Two pages opened on a file without folders; then the import writes two.
        await store.SaveImportedIfAbsentAsync(AllImported() with
        {
            LoraFolders = [new FolderSetting(@"X:\A", true), new FolderSetting(@"X:\B", true)],
        });

        await store.EditLoraFoldersAsync(current => [.. current, new FolderSetting(@"X:\C", true)]);
        var after = await store.EditLoraFoldersAsync(current => [.. current, new FolderSetting(@"X:\D", true)]);

        after.Select(f => f.Path).Should().Equal(@"X:\A", @"X:\B", @"X:\C", @"X:\D");
        (await store.LoadAsync()).Settings.Imported.LoraFolders.Should().Equal(after);
    }

    [Fact]
    public async Task EditBaseModelFolders_WorksOnWhatTheFileHolds_AndKeepsIsDefault()
    {
        WriteFile("""{"baseModelFolders":[{"path":"X:\\Fixture\\Checkpoints","enabled":true,"isDefault":false}]}""");

        var after = await Store().EditBaseModelFoldersAsync(current => [.. current, new BaseModelFolderSetting(@"Y:\Models", true, true)]);

        BaseModelFolderSetting[] expected =
        [
            new(@"X:\Fixture\Checkpoints", Enabled: true, IsDefault: false),
            new(@"Y:\Models", Enabled: true, IsDefault: true),
        ];
        after.Should().Equal(expected);
        (await Store().LoadAsync()).Settings.Imported.BaseModelFolders.Should().Equal(expected);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["baseModelFolders"]!.ToJsonString().Should().Be(
            """[{"path":"X:\\Fixture\\Checkpoints","enabled":true,"isDefault":false},{"path":"Y:\\Models","enabled":true,"isDefault":true}]""");
    }

    [Fact]
    public async Task EditGalleryFolders_ThenLoad_GivesTheSameList_InOrder()
    {
        FolderSetting[] folders =
        [
            new(@"X:\Fixture\Gallery", Enabled: true),
            new(@"X:\Fixture\Renders", Enabled: false),
            new(@"Y:\More", Enabled: true),
        ];
        IReadOnlyList<FolderSetting>? seen = null;

        var after = await Store().EditGalleryFoldersAsync(current =>
        {
            seen = current;
            return folders;
        });

        seen.Should().BeEmpty("there was no key");
        after.Should().Equal(folders);
        (await Store().LoadAsync()).Settings.Imported.GalleryFolders.Should().Equal(folders);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["galleryFolders"]!.ToJsonString().Should().Be(
            """[{"path":"X:\\Fixture\\Gallery","enabled":true},{"path":"X:\\Fixture\\Renders","enabled":false},{"path":"Y:\\More","enabled":true}]""");
    }

    [Fact]
    public async Task EditGalleryFolders_ToEmpty_WritesAnEmptyList_AndImportDoesNotFillIt()
    {
        WriteFile("""{"channel":"Preview","galleryFolders":[{"path":"X:\\Fixture\\Gallery","enabled":true}]}""");

        await Store().EditGalleryFoldersAsync(_ => []);
        var written = await Store().SaveImportedIfAbsentAsync(AllImported());

        written.Should().NotContain("galleryFolders");
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["galleryFolders"]!.ToJsonString().Should().Be("[]");
        (await Store().LoadAsync()).Settings.Imported.GalleryFolders.Should().BeEmpty();
    }

    [Fact]
    public async Task EditGalleryFolders_LeavesTheOtherKeysAlone()
    {
        WriteFile("""{"channel":"Nope","futureKey":{"a":[1,2]},"loraFolders":[{"path":"X:\\Fixture\\Loras","enabled":false}]}""");

        await Store().EditGalleryFoldersAsync(current => [.. current, new FolderSetting(@"X:\Fixture\Gallery", true)]);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject();
        saved.Select(key => key.Key).Should().Equal("channel", "futureKey", "loraFolders", "galleryFolders");
        saved["channel"]!.ToJsonString().Should().Be("\"Nope\"");
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["loraFolders"]!.ToJsonString().Should().Be("""[{"path":"X:\\Fixture\\Loras","enabled":false}]""");
    }

    [Fact]
    public async Task Edit_ReturningNull_LeavesTheFileAlone()
    {
        const string content = """{"channel":"Preview","loraFolders":[{"path":"X:\\Fixture\\Loras","enabled":true}],"baseModelFolders":[]}""";
        WriteFile(content);

        var lora = await Store().EditLoraFoldersAsync(_ => null);
        var models = await Store().EditBaseModelFoldersAsync(_ => null);

        lora.Should().Equal(new FolderSetting(@"X:\Fixture\Loras", true));
        models.Should().BeEmpty();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    [Fact]
    public async Task Edit_ReturningNull_WithoutAFile_CreatesNone()
    {
        (await Store().EditLoraFoldersAsync(_ => null)).Should().BeEmpty();

        Directory.Exists(_dir).Should().BeFalse();
    }

    // A list the load cannot use is no list: the edit starts from an empty one and replaces it.
    [Theory]
    [InlineData("7")]
    [InlineData("[{\"enabled\":true}]")]
    public async Task Edit_OfAnUnusableValue_StartsFromAnEmptyList(string value)
    {
        WriteFile("{\"loraFolders\":" + value + "}");
        IReadOnlyList<FolderSetting>? seen = null;

        await Store().EditLoraFoldersAsync(current =>
        {
            seen = current;
            return [new FolderSetting(@"X:\A", true)];
        });

        seen.Should().BeEmpty();
        (await Store().LoadAsync()).Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(@"X:\A", true));
    }

    // Only what a load could not read back is refused: a null path. An entry with an empty path that is already in the list
    // (the old app wrote one) stays, so it never blocks the other changes (review round 1).
    [Fact]
    public async Task Edit_ANullPath_Throws_AndWritesNothing()
    {
        const string content = """{"channel":"Preview","loraFolders":[{"path":"X:\\Fixture\\Loras","enabled":true}]}""";
        WriteFile(content);

        var lora = () => Store().EditLoraFoldersAsync(current => [.. current, new FolderSetting(null!, true)]);
        var models = () => Store().EditBaseModelFoldersAsync(_ => [new BaseModelFolderSetting(null!, true, true)]);

        await lora.Should().ThrowAsync<ArgumentException>();
        await models.Should().ThrowAsync<ArgumentException>();
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    [Fact]
    public async Task Edit_KeepsAnEmptyEntry_ThatIsAlreadyThere()
    {
        WriteFile("""{"loraFolders":[{"path":"","enabled":true},{"path":"X:\\A","enabled":true}]}""");

        var after = await Store().EditLoraFoldersAsync(current => [.. current.Select(f => f.Path == @"X:\A" ? f with { Enabled = false } : f)]);

        after.Should().Equal(new FolderSetting("", true), new FolderSetting(@"X:\A", false));
        (await Store().LoadAsync()).Settings.Imported.LoraFolders.Should().Equal(after);
    }

    [Theory]
    [InlineData("{\"channel\":")]
    [InlineData("[]")]
    public async Task Edit_OnAnUnusableFile_ThrowsInvalidData(string content)
    {
        WriteFile(content);
        var called = false;

        var lora = () => Store().EditLoraFoldersAsync(_ => { called = true; return []; });
        var models = () => Store().EditBaseModelFoldersAsync(_ => { called = true; return []; });

        await lora.Should().ThrowAsync<InvalidDataException>();
        await models.Should().ThrowAsync<InvalidDataException>();
        called.Should().BeFalse("the edit never sees a list the file does not hold");
        File.ReadAllText(SettingsPath).Should().Be(content);
    }

    [Fact]
    public async Task Edit_RunsUnderTheLock_SoTwoAtOnceBothLand()
    {
        var store = Store();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            Task.Run(() => store.EditLoraFoldersAsync(current => [.. current, new FolderSetting($@"X:\F{i}", true)]))));

        (await store.LoadAsync()).Settings.Imported.LoraFolders.Should().HaveCount(20);
    }

    [Fact]
    public async Task SaveLoraDownloadFolder_Null_RemovesTheKey()
    {
        await Store().SaveLoraDownloadFolderAsync(@"X:\Fixture\Loras");
        (await Store().LoadAsync()).Settings.LoraDownloadFolder.Should().Be(@"X:\Fixture\Loras");

        await Store().SaveLoraDownloadFolderAsync(null);

        JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject().ContainsKey("loraDownloadFolder").Should().BeFalse();
        (await Store().LoadAsync()).Settings.LoraDownloadFolder.Should().BeNull();
    }

    [Fact]
    public async Task LoraSort_MissingKeys_AreTrue()
    {
        WriteFile("""{"channel":"Preview"}""");

        var settings = (await Store().LoadAsync()).Settings;

        (settings.LoraSortByBaseModel, settings.LoraSortByCategory).Should().Be((true, true));
    }

    [Theory]
    [InlineData("\"no\"")]
    [InlineData("0")]
    [InlineData("null")]
    [InlineData("{}")]
    public async Task LoraSort_UnusableValue_IsTrue(string value)
    {
        WriteFile("{\"loraSortByBaseModel\":" + value + ",\"loraSortByCategory\":" + value + ",\"loraDownloadFolder\":[" + value + "]}");

        var load = await Store().LoadAsync();

        (load.Settings.LoraSortByBaseModel, load.Settings.LoraSortByCategory, load.Settings.LoraDownloadFolder).Should().Be((true, true, null));
        load.WasReset.Should().BeFalse();
    }

    [Fact]
    public async Task SaveLoraSort_WritesBoth()
    {
        await Store().SaveLoraSortAsync(byBaseModel: false, byCategory: true);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["loraSortByBaseModel"]!.GetValue<bool>().Should().BeFalse();
        saved["loraSortByCategory"]!.GetValue<bool>().Should().BeTrue();

        await Store().SaveLoraSortAsync(byBaseModel: true, byCategory: false);

        var settings = (await Store().LoadAsync()).Settings;
        (settings.LoraSortByBaseModel, settings.LoraSortByCategory).Should().Be((true, false));
    }

    [Fact]
    public async Task SaveCivitaiKey_Null_RemovesTheKey()
    {
        await Store().SaveCivitaiApiKeyProtectedAsync("fixture-protected-civitai");
        (await Store().LoadAsync()).Settings.Imported.CivitaiApiKeyProtected.Should().Be("fixture-protected-civitai");

        await Store().SaveCivitaiApiKeyProtectedAsync(null);

        JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject().ContainsKey("civitaiApiKeyProtected").Should().BeFalse();
        (await Store().LoadAsync()).Settings.Imported.CivitaiApiKeyProtected.Should().BeNull();
    }

    [Fact]
    public async Task SaveHuggingfaceKey_KeepsTheCivitaiKey()
    {
        await Store().SaveCivitaiApiKeyProtectedAsync("fixture-protected-civitai");

        await Store().SaveHuggingfaceApiKeyProtectedAsync("fixture-protected-huggingface");

        var imported = (await Store().LoadAsync()).Settings.Imported;
        imported.CivitaiApiKeyProtected.Should().Be("fixture-protected-civitai");
        imported.HuggingfaceApiKeyProtected.Should().Be("fixture-protected-huggingface");

        await Store().SaveHuggingfaceApiKeyProtectedAsync(null);
        imported = (await Store().LoadAsync()).Settings.Imported;
        imported.CivitaiApiKeyProtected.Should().Be("fixture-protected-civitai");
        imported.HuggingfaceApiKeyProtected.Should().BeNull();
    }

    public static TheoryData<string> NewSaves => new()
    {
        "loraFolders", "baseModelFolders", "galleryFolders", "loraDownloadFolder", "loraSort", "civitaiKey", "huggingfaceKey",
    };

    private static Task NewSave(JsonStudioSettingsStore store, string which) => which switch
    {
        "loraFolders" => store.EditLoraFoldersAsync(_ => [new FolderSetting(@"X:\Fixture\Loras", true)]),
        "baseModelFolders" => store.EditBaseModelFoldersAsync(_ => [new BaseModelFolderSetting(@"X:\Fixture\Models", true, true)]),
        // The entry NewSaves_KeepUnknownKeys finds in its file: that test checks this key's value for the other saves.
        "galleryFolders" => store.EditGalleryFoldersAsync(_ => [new FolderSetting(@"X:\Fixture\Gallery", true)]),
        "loraDownloadFolder" => store.SaveLoraDownloadFolderAsync(@"X:\Fixture\Loras"),
        "loraSort" => store.SaveLoraSortAsync(false, false),
        "civitaiKey" => store.SaveCivitaiApiKeyProtectedAsync("fixture-protected-civitai"),
        "huggingfaceKey" => store.SaveHuggingfaceApiKeyProtectedAsync("fixture-protected-huggingface"),
        _ => throw new ArgumentOutOfRangeException(nameof(which)),
    };

    [Theory]
    [MemberData(nameof(NewSaves))]
    public async Task EveryNewSave_OnAnUnusableFile_ThrowsInvalidData_AndLeavesTheFile(string which)
    {
        foreach (var content in new[] { "{\"channel\":", "[]", "{\"channel\":\"Preview\",\"channel\":\"Preview\"}" })
        {
            WriteFile(content);

            var save = () => NewSave(Store(), which);

            await save.Should().ThrowAsync<InvalidDataException>();
            File.ReadAllText(SettingsPath).Should().Be(content);
        }
    }

    [Theory]
    [MemberData(nameof(NewSaves))]
    public async Task NewSaves_KeepUnknownKeys(string which)
    {
        WriteFile("""{"channel":"Nope","futureKey":{"a":[1,2]},"galleryFolders":[{"path":"X:\\Fixture\\Gallery","enabled":true}]}""");

        await NewSave(Store(), which);

        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["channel"]!.GetValue<string>().Should().Be("Nope");
        saved["futureKey"]!.ToJsonString().Should().Be("""{"a":[1,2]}""");
        saved["galleryFolders"]!.ToJsonString().Should().Be("""[{"path":"X:\\Fixture\\Gallery","enabled":true}]""");
    }

    [Fact]
    public async Task DownloadsAtOnce_Missing_IsTwo()
    {
        WriteFile("""{"channel":"Preview"}""");

        (await Store().LoadAsync()).Settings.DownloadsAtOnce.Should().Be(2);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("5")]
    [InlineData("-1")]
    [InlineData("2.5")]
    [InlineData("\"3\"")]
    [InlineData("null")]
    public async Task DownloadsAtOnce_Unusable_IsTwo(string value)
    {
        WriteFile("{\"downloadsAtOnce\":" + value + "}");

        var load = await Store().LoadAsync();

        load.Settings.DownloadsAtOnce.Should().Be(2);
        load.WasReset.Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task SaveDownloadsAtOnce_RoundTrips(int value)
    {
        WriteFile("""{"channel":"Preview","futureKey":true}""");

        await Store().SaveDownloadsAtOnceAsync(value);

        (await Store().LoadAsync()).Settings.DownloadsAtOnce.Should().Be(value);
        var saved = JsonNode.Parse(File.ReadAllText(SettingsPath))!;
        saved["downloadsAtOnce"]!.GetValue<int>().Should().Be(value);
        saved["futureKey"]!.GetValue<bool>().Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task SaveDownloadsAtOnce_OutsideOneToFour_IsRefused_BeforeAnythingIsWritten(int value)
    {
        var act = () => Store().SaveDownloadsAtOnceAsync(value);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        File.Exists(SettingsPath).Should().BeFalse();
    }
}
