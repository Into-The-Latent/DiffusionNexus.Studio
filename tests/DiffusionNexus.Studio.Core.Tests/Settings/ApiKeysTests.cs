using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

/// <summary>The Civitai and Hugging Face keys (#42), on a temp settings file and a protector that reverses the text.</summary>
public class ApiKeysTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-studio-keys-{Guid.NewGuid():N}");
    private readonly ReversingProtector _protector = new();

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private ApiKeys Keys() => new(new JsonStudioSettingsStore(SettingsPath), _protector, new DiffusionNexus.Studio.Core.Logging.LogSecrets());

    private sealed class ReversingProtector : IKeyProtector
    {
        public bool Unreadable { get; set; }

        public string Protect(string plain) => new([.. plain.Reverse()]);

        public string? Unprotect(string protectedText) => Unreadable ? null : new string([.. protectedText.Reverse()]);
    }

    [Fact]
    public async Task NoKey_IsNone()
    {
        var keys = Keys();

        (await keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        (await keys.GetAsync(ApiKeyKind.Civitai)).Should().BeNull();
    }

    // Nobody knows whether there is a key then: "No key" would send the user to make another one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsThatCannotBeRead_AreNotNoKey(bool isHeld)
    {
        await Keys().SaveAsync(ApiKeyKind.Civitai, "abc123");
        if (!isHeld) File.WriteAllText(SettingsPath, "{ broken");
        using var held = isHeld ? new FileStream(SettingsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;

        (await Keys().GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.Unread);
    }

    [Fact]
    public async Task EmptyProtectedText_IsNone()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, """{"civitaiApiKeyProtected":""}""");

        (await Keys().GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
    }

    [Fact]
    public async Task Save_ThenGet_GivesTheKey_AndStateSaved()
    {
        var keys = Keys();

        await keys.SaveAsync(ApiKeyKind.Civitai, "abc123");

        (await keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.Saved);
        (await keys.GetAsync(ApiKeyKind.Civitai)).Should().Be("abc123");
        // Stored protected, under the key the import writes.
        JsonNode.Parse(File.ReadAllText(SettingsPath))!["civitaiApiKeyProtected"]!.GetValue<string>().Should().Be("321cba");
    }

    [Theory]
    [InlineData("  abc\r\n", "abc")]
    [InlineData("\tabc ", "abc")]
    [InlineData("abc", "abc")]
    public async Task Save_TrimsBlanksAndLineBreaks(string typed, string expected)
    {
        var keys = Keys();

        await keys.SaveAsync(ApiKeyKind.HuggingFace, typed);

        (await keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    public async Task Save_OnlyBlanks_Throws(string typed)
    {
        var save = () => Keys().SaveAsync(ApiKeyKind.Civitai, typed);

        await save.Should().ThrowAsync<ArgumentException>();
        File.Exists(SettingsPath).Should().BeFalse();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" \r\n ", null)]
    [InlineData(" a b ", "a b")]
    public void Clean_TrimsAndGivesNullForNothing(string? typed, string? expected) => ApiKeys.Clean(typed).Should().Be(expected);

    [Fact]
    public async Task Remove_ThenState_IsNone()
    {
        var keys = Keys();
        await keys.SaveAsync(ApiKeyKind.Civitai, "abc123");

        await keys.RemoveAsync(ApiKeyKind.Civitai);

        (await keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        JsonNode.Parse(File.ReadAllText(SettingsPath))!.AsObject().ContainsKey("civitaiApiKeyProtected").Should().BeFalse();
    }

    [Fact]
    public async Task Unreadable_StateUnreadable_AndGetIsNull()
    {
        var keys = Keys();
        await keys.SaveAsync(ApiKeyKind.Civitai, "abc123");
        _protector.Unreadable = true;

        (await keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.Unreadable);
        (await keys.GetAsync(ApiKeyKind.Civitai)).Should().BeNull();
    }

    [Fact]
    public async Task Save_RaisesChanged()
    {
        var keys = Keys();
        var changed = 0;
        keys.Changed += () => changed++;

        await keys.SaveAsync(ApiKeyKind.Civitai, "abc123");
        changed.Should().Be(1);

        await keys.RemoveAsync(ApiKeyKind.Civitai);
        changed.Should().Be(2);
    }

    [Fact]
    public async Task AFailedSave_RaisesNothing()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, "{ broken");
        var keys = Keys();
        var changed = 0;
        keys.Changed += () => changed++;

        var save = () => keys.SaveAsync(ApiKeyKind.Civitai, "abc123");

        (await save.Should().ThrowAsync<InvalidDataException>()).Which.Message.Should().NotContain("abc123").And.NotContain("321cba");
        changed.Should().Be(0);
    }

    [Fact]
    public async Task Civitai_And_HuggingFace_AreSeparate()
    {
        var keys = Keys();

        await keys.SaveAsync(ApiKeyKind.Civitai, "civ");
        await keys.SaveAsync(ApiKeyKind.HuggingFace, "hug");
        (await keys.GetAsync(ApiKeyKind.Civitai)).Should().Be("civ");
        (await keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be("hug");

        await keys.RemoveAsync(ApiKeyKind.Civitai);
        (await keys.GetStateAsync(ApiKeyKind.Civitai)).Should().Be(ApiKeyState.None);
        (await keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be("hug");
    }

    [Fact]
    public async Task TheKey_IsNotInToString()
    {
        var keys = Keys();
        await keys.SaveAsync(ApiKeyKind.Civitai, "abc123");

        keys.ToString().Should().NotContain("abc123");
        (await new JsonStudioSettingsStore(SettingsPath).LoadAsync()).ToString().Should().NotContain("321cba");
    }

    // ---------- review round 2: what a key may hold ----------

    [Theory]
    [InlineData("abc123", true)]
    [InlineData("hf_AbC-._~!#$%&'*+/=?^`|{}[]:;<>,@\"\\0", true)]
    [InlineData("abcä123", false)]
    [InlineData("abc\u200B123", false)]
    [InlineData("abc 123", false)]
    [InlineData("abc\t123", false)]
    [InlineData("abc\n123", false)]
    [InlineData("abc\u007F", false)]
    [InlineData("", false)]
    public void IsPlausible_PrintableAsciiWithoutBlanks(string key, bool expected) => ApiKeys.IsPlausible(key).Should().Be(expected);

    [Theory]
    [InlineData("abcä123")]
    [InlineData("abc\u200B123")]
    [InlineData("abc 123")]
    public async Task Save_ANonAsciiKey_Throws(string key)
    {
        var save = () => Keys().SaveAsync(ApiKeyKind.Civitai, key);

        (await save.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().NotContain(key);
        File.Exists(SettingsPath).Should().BeFalse();
    }
}
