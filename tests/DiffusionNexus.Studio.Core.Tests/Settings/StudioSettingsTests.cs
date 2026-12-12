using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

/// <summary>The settings records themselves: what their text shows.</summary>
public class StudioSettingsTests
{
    private const string CivitaiKey = "FIXTURE-PROTECTED-CIVITAI-0f8e";
    private const string HuggingfaceKey = "FIXTURE-PROTECTED-HUGGINGFACE-2a6b";

    [Fact]
    public void ToString_NeverShowsTheProtectedKeyTexts()
    {
        // A record prints every member: a log line or an error message with a settings object in it must not carry
        // the keys.
        var imported = ImportedSettings.None with
        {
            DatasetStoragePath = @"X:\Fixture\Datasets",
            CivitaiApiKeyProtected = CivitaiKey,
            HuggingfaceApiKeyProtected = HuggingfaceKey,
        };
        var settings = new StudioSettings(UpdateChannel.Preview, Imported: imported);
        var load = new SettingsLoad(settings, WasReset: false);

        foreach (var text in new[] { imported.ToString(), settings.ToString(), load.ToString() })
        {
            text.Should().NotContain(CivitaiKey).And.NotContain(HuggingfaceKey);
            text.Should().Contain("CivitaiApiKeyProtected = ***").And.Contain("HuggingfaceApiKeyProtected = ***");
            text.Should().Contain(@"DatasetStoragePath = X:\Fixture\Datasets", "the other members print as before");
        }
    }

    [Fact]
    public void ToString_KeysThatAreNotSet_StayEmpty()
    {
        var text = ImportedSettings.None.ToString();

        text.Should().NotContain("***");
        text.Should().Contain("CivitaiApiKeyProtected = ,").And.EndWith("HuggingfaceApiKeyProtected =  }");
    }
}
