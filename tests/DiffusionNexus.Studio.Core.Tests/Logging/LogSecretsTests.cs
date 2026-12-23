using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>No key gets into the log (#99): neither one that was handed out nor what looks like one by its name.</summary>
public class LogSecretsTests(Xunit.Abstractions.ITestOutputHelper output)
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
    [InlineData("{\"token\":\"s3cr3t\",\"a\":1}", "{\"token\":***,\"a\":1}")]
    [InlineData("{\"api_key\": \"s3cr3t \\\" and more\", \"a\": 1}", "{\"api_key\": ***, \"a\": 1}")]
    [InlineData("{'token' : 's3cr3t'}", "{'token' : ***}")]
    [InlineData("\"{\\\"token\\\":\\\"s3cr3t\\\",\\\"a\\\":1}\"", "\"{\\\"token\\\":***,\\\"a\\\":1}\"")]
    [InlineData("token: s3cr3t end", "token: *** end")]
    [InlineData("X-Auth-Token: s3cr3t", "X-Auth-Token: ***")]
    [InlineData("token=\"s3cr3t without an end\nnext", "token=***\nnext")]
    [InlineData("\"token\":\"s3cr3t without an end", "\"token\":***")]
    [InlineData("https://x.test/f?X-Amz-Date=1&X-Amz-Signature=s3cr3t&a=1", "https://x.test/f?X-Amz-Date=1&X-Amz-Signature=***&a=1")]
    [InlineData("https://x.test/f?Expires=1&Signature=s3cr3t", "https://x.test/f?Expires=1&Signature=***")]
    [InlineData("https://x.test/f?sv=1&sig=s3cr3t%3D&se=2", "https://x.test/f?sv=1&sig=***&se=2")]
    [InlineData("\"Authorization\":\"Basic s3cr3t\"", "\"Authorization\":***")]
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

    // Texts a pattern that goes back and forth takes minutes for. Each has about 2 million characters.
    [Theory]
    [InlineData("a", "")]
    [InlineData("token", "")]
    [InlineData("key ", "")]
    [InlineData(" ", "token")]
    [InlineData("a\\", "token=\"")]
    [InlineData("\\\"", "\"token\":\"")]
    [InlineData("\\", "key: '")]
    [InlineData("a", "token=\\\"")]
    [InlineData("token\"", "")]
    [InlineData("Authorization ", "")]
    [InlineData("Bearer", "")]
    [InlineData("api_key \t", "")]
    [InlineData("sig:", "")]
    [InlineData("%2b", "key%3D")]
    public void ALongText_TakesNoTime(string again, string first)
    {
        _secrets.Register("made+up/key");
        var text = first + string.Concat(Enumerable.Repeat(again, 2_000_000 / again.Length)) + "\n token=s3cr3t";
        _secrets.Redact("token=warm: up");
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var redacted = _secrets.Redact(text);

        output.WriteLine($"{clock.ElapsedMilliseconds} ms");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
        redacted.Should().EndWith("\n token=***");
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
