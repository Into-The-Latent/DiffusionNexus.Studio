using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>No key that Studio knows gets into the log (#99). What only looks like one: <see cref="LogSecretPatternsTests"/>.</summary>
public class LogSecretsTests
{
    private readonly LogSecrets _secrets = new();

    [Fact]
    public void ARegisteredValue_GoesWhereverItStands()
    {
        _secrets.Register("abc123def");

        _secrets.Redact("abc123def at the start, in the xabc123defx middle, and abc123def").Should().Be("*** at the start, in the x***x middle, and ***");
    }

    [Fact]
    public void ARegisteredValue_GoesAsItStandsInAnAddressAndInJson()
    {
        _secrets.Register("a+b/c=d\"e");

        _secrets.Redact("https://x.test/?q=a%2Bb%2Fc%3Dd%22e").Should().Be("https://x.test/?q=***");
        _secrets.Redact("https://x.test/?q=a%2bb%2fc%3dd%22e").Should().Be("https://x.test/?q=***");
        _secrets.Redact("{\"v\":\"a\\u002Bb/c=d\\u0022e\"}").Should().Be("{\"v\":\"***\"}");
    }

    [Fact]
    public void OfTwoKeysTheLongerGoesFirst()
    {
        _secrets.Register("key-one");
        _secrets.Register("key-one-and-more");

        _secrets.Redact("has key-one-and-more").Should().Be("has ***");
    }

    [Fact]
    public void ARegisteredValue_IsCleanedOfTheBlanksAroundIt()
    {
        _secrets.Register(" abc123def\n");

        _secrets.Redact("(abc123def)").Should().Be("(***)");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    public void WhatIsNoKey_LeavesTheTextReadable(string? value)
    {
        _secrets.Register(value);

        _secrets.Redact("abc   def").Should().Be("abc   def");
    }

    [Fact]
    public void NoText_IsNoText()
    {
        _secrets.Redact(null).Should().BeNull();
        _secrets.Redact("").Should().BeEmpty();
    }

    // ---------- whoever hands a key out registers it first ----------

    [Fact]
    public async Task AKeyThatIsHandedOut_IsKnownBeforeAnybodyHasIt()
    {
        var store = new Mock<IStudioSettingsStore>();
        store.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SettingsLoad(
            new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { HuggingfaceApiKeyProtected = "protected" }), false));
        var protector = Mock.Of<IKeyProtector>(p => p.Unprotect("protected") == "hf_plainkey");
        var keys = new ApiKeys(store.Object, protector, _secrets);

        (await keys.GetAsync(ApiKeyKind.HuggingFace)).Should().Be("hf_plainkey");

        _secrets.Redact("sent hf_plainkey").Should().Be("sent ***");
    }

    [Fact]
    public async Task AKeyThatIsSaved_IsKnownEvenWhenTheSaveFails()
    {
        var protector = new Mock<IKeyProtector>();
        protector.Setup(p => p.Protect(It.IsAny<string>())).Throws(new InvalidOperationException());
        var keys = new ApiKeys(Mock.Of<IStudioSettingsStore>(), protector.Object, _secrets);

        await keys.Invoking(k => k.SaveAsync(ApiKeyKind.Civitai, " my-plain-key ")).Should().ThrowAsync<InvalidOperationException>();

        _secrets.Redact("my-plain-key").Should().Be("***");
    }
}
