using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>No key gets into the log (#99): neither one that was handed out nor what looks like one by its name.</summary>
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

    [Theory]
    [InlineData("https://civitai.com/api/download/1?type=Model&token=s3cr3t&format=x", "https://civitai.com/api/download/1?type=Model&token=***&format=x")]
    [InlineData("https://x.test/f?key=s3cr3t", "https://x.test/f?key=***")]
    [InlineData("api_key=s3cr3t end", "api_key=*** end")]
    [InlineData("apikey=s3cr3t", "apikey=***")]
    [InlineData("APIKEY=s3cr3t", "APIKEY=***")]
    [InlineData("access_token=s3cr3t#x", "access_token=***")]
    [InlineData("token=\"s3cr3t with blanks\" end", "token=*** end")]
    [InlineData("token='s3cr3t with blanks' end", "token=*** end")]
    [InlineData("https://a.test/?next=https%3A%2F%2Fb.test%3Ftoken%3Ds3cr3t", "https://a.test/?next=https%3A%2F%2Fb.test%3Ftoken%3D***")]
    [InlineData("Studio.exe /electronPort=8000 /electronAuthToken=s3cr3t /x", "Studio.exe /electronPort=8000 /electronAuthToken=*** /x")]
    [InlineData("Authorization: Bearer s3cr3t and more", "Authorization: ***")]
    [InlineData("authorization: s3cr3t\nNext: line", "authorization: ***\nNext: line")]
    [InlineData("sent [Authorization, Bearer s3cr3t]", "sent [Authorization, Bearer ***")]
    [InlineData("with ApiKey s3cr3t.", "with ApiKey ***")]
    [InlineData("x-api-key: s3cr3t", "x-api-key: ***")]
    public void WhatLooksLikeAKey_IsHiddenWhateverItsValue(string text, string expected) => _secrets.Redact(text).Should().Be(expected);

    [Theory]
    [InlineData("3 pictures could not be read")]
    [InlineData(@"X:\pictures\token\key.png")]
    [InlineData("   at DiffusionNexus.Studio.Core.Settings.ApiKeys.GetAsync(ApiKeyKind kind)")]
    [InlineData("A key is needed for this download.")]
    public void OrdinaryText_StaysAsItIs(string text) => _secrets.Redact(text).Should().Be(text);

    [Fact]
    public void NoText_IsNoText()
    {
        _secrets.Redact(null).Should().BeNull();
        _secrets.Redact("").Should().BeEmpty();
    }

    // A pattern that looked for the beginning of a name at every letter took minutes for this.
    [Fact]
    public void ALongText_TakesNoTime()
    {
        var text = new string('a', 2_000_000) + " token=s3cr3t";
        var clock = System.Diagnostics.Stopwatch.StartNew();

        _secrets.Redact(text).Should().EndWith(" token=***");

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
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
