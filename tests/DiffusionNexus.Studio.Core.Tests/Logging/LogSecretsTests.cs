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

    // The cut at a million characters may go right through a key. Wherever it does, no part of it is left.
    [Theory]
    [InlineData(20)]
    [InlineData(700)]
    [InlineData(3000)]
    public void AKeyThatLiesAcrossTheCut_LeavesNothingOfItself(int length)
    {
        var key = string.Concat(Enumerable.Range(0, length).Select(i => (char)('A' + i % 26)));
        _secrets.Register(key);
        _secrets.Register("another key");
        foreach (var before in new[] { 1, 5, 11, length / 2, length - 1, length })
        {
            var text = new string('.', LogSecrets.LongestText - before) + key + " and more";

            var redacted = _secrets.Redact(text);

            redacted.Should().NotContainAny("A", "B", "Z");
            redacted.Length.Should().BeInRange(LogSecrets.LongestText - 2 * Math.Max(512, length) - 3, LogSecrets.LongestText);
        }

        _secrets.Redact(new string('.', LogSecrets.LongestText)).Should().HaveLength(LogSecrets.LongestText, "that one is not cut");
    }

    // Nobody registered this one, and cut through it has no shape any more.
    [Theory]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dBjftJeZ4CVPmB92K27uhbUJU1p1r")]
    [InlineData("hf_ABCDEFGHIJKLMNOPQRSTUVWXYZ")]
    public void AnUnknownKeyThatLiesAcrossTheCut_LeavesNothingOfItself(string key)
    {
        for (var before = 1; before < key.Length; before++)
            _secrets.Redact(new string('.', LogSecrets.LongestText - before - 1) + " " + key).Should().NotContainAny("e", "h", "A");
    }

    [Theory]
    [InlineData("/electronAuthToken=true")]
    [InlineData("/electronAuthToken=")]
    [InlineData("/electronAuthToken=\" 0123456789abcde \"")]
    public void WhatIsTooShortForElectronsToken_IsNotRegistered(string argument)
    {
        _secrets.RegisterFrom([argument]);

        _secrets.Redact("true, 0123456789abcde").Should().Be("true, 0123456789abcde");
    }

    [Theory]
    [InlineData("/electronAuthToken=s3cr3t-token-016")]
    [InlineData("--electronauthtoken=s3cr3t-token-016")]
    [InlineData("/electronAuthToken=\"s3cr3t-token-016\"")]
    public void ElectronsToken_IsKnownByItsValue(string argument)
    {
        _secrets.RegisterFrom(["C:\\Studio.exe", "/electronPort=8000", argument]);

        _secrets.Redact("refused s3cr3t-token-016 at port 8000").Should().Be("refused *** at port 8000");
    }

    // The registered half is hidden first: the pattern must not take what is left for something hidden.
    [Fact]
    public void WhatStandsBehindARegisteredValue_GoesWithIt()
    {
        _secrets.Register("abc123def");

        _secrets.Redact("{\"Authorization\": abc123def S3CTAIL}").Should().Be("{\"Authorization\": ***");
        _secrets.Redact("{\"Authorization\": abc123def, \"a\": 1}").Should().Be("{\"Authorization\": ***, \"a\": 1}");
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

    // What a program is writing right now (#170).
    [Theory]
    [InlineData("the key geheimnis-12", "the key ***")]
    [InlineData("the key gehe", "the key ***")]
    [InlineData("the key geh", "the key geh")]
    [InlineData("the key geheimnis-1234", "the key ***")]
    [InlineData("geheimnis and more", "geheimnis and more")]
    [InlineData("token hf_abc", "token ***")]
    [InlineData("model hf_abc.safetensors", "model hf_abc.safetensors")]
    public void TheFirstHalfOfAKey_AtTheEndOfATextThatIsStillWritten_GoesToo(string text, string shown)
    {
        var secrets = new LogSecrets();
        secrets.Register("geheimnis-1234");
        secrets.RedactUnfinished(text).Should().Be(shown);
    }
}
