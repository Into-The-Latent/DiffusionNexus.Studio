using DiffusionNexus.Studio.Core.Content;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Content;

/// <summary>
/// The one mask for an NSFW name (#65): the Downloads panel shows an NSFW entry in SFW mode as its first two letters, "…"
/// and an "NSFW" badge.
/// </summary>
public class NsfwMaskTests
{
    [Theory]
    [InlineData("Mihaila Krea", "Mi…")]
    [InlineData("   Mihaila Krea  ", "Mi…")]
    [InlineData("M", "M…")]
    [InlineData("ab", "ab…")]
    [InlineData("😀😁 Smiles", "😀😁…")]
    [InlineData("😀abc", "😀a…")]
    [InlineData("e\u0301tude", "e\u0301t…")]
    [InlineData("東京の夜", "東京…")]
    [InlineData(null, "…")]
    [InlineData("", "…")]
    [InlineData("   ", "…")]
    public void Name_IsTheFirstTwoTextElements_ThenAnEllipsis(string? name, string masked) =>
        NsfwMask.Name(name).Should().Be(masked);

    [Theory]
    [InlineData(true, ContentMode.Sfw, true)]
    [InlineData(false, ContentMode.Sfw, false)]
    [InlineData(true, ContentMode.Nsfw, false)]
    [InlineData(false, ContentMode.Nsfw, false)]
    public void Applies_OnlyToAnNsfwItemInSfwMode(bool isNsfw, ContentMode mode, bool applies) =>
        NsfwMask.Applies(isNsfw, mode).Should().Be(applies);

    [Fact]
    public void TheBadge_SaysNsfw() => NsfwMask.Badge.Should().Be("NSFW");

    // ---------- Scrub: a model's names as whole words, file names as pieces ----------

    private static string Scrub(string text, string title, string?[]? pieces = null, string?[]? keep = null) =>
        NsfwMask.Scrub(text, title, words: [title], pieces: pieces ?? [], keep);

    [Fact]
    public void Scrub_MasksEveryNameInASentence_CaseIgnored() =>
        Scrub(@"The download failed: the file 'X:\Loras\MIHAILA_KREA_v3.safetensors.part' of Mihaila Krea is in use.",
                "Mihaila Krea", ["mihaila_krea_v3.safetensors", "mihaila_krea_v3"])
            .Should().Be(@"The download failed: the file 'X:\Loras\Mi….part' of Mi… is in use.");

    [Fact]
    public void Scrub_TakesTheLongestNameFirst() =>
        // The stem first would leave ".safetensors" behind it; the whole name first leaves nothing of it.
        Scrub("Missing: secret_toy.safetensors and secret_toy_2.", "Secret Toy", ["secret_toy", "secret_toy.safetensors"])
            .Should().Be("Missing: Se… and Se…_2.");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("ab")]
    public void Scrub_SkipsBlankAndVeryShortNames(string? name) =>
        NsfwMask.Scrub("A sentence about the drive ab: 5 MB free.", "Mihaila", words: [name], pieces: [name])
            .Should().Be("A sentence about the drive ab: 5 MB free.");

    [Fact]
    public void Scrub_OfASentenceWithoutTheNames_IsTheSentence() =>
        Scrub("Civitai refused this download.", "Mihaila Krea").Should().Be("Civitai refused this download.");

    // Review round 1, S1: a short title that is a common word garbled Studio's own words ("The downLo… failed").
    [Theory]
    [InlineData("Load", "The download failed: the server answered 500.")]
    [InlineData("Down", "The download failed: the server answered 500.")]
    [InlineData("Ser", "The download failed: the server answered 500.")]
    public void Scrub_AModelsNameInsideALongerWord_IsLeftAlone(string title, string sentence) =>
        Scrub(sentence, title).Should().Be(sentence);

    // "File" is a whole word of "The file is saved": the masked row's sentence leaves Studio's fixed head alone.
    [Theory]
    [InlineData("Load", "The download failed: the server answered 500.")]
    [InlineData("Down", "The download failed: the server answered 500.")]
    [InlineData("Ser", "The download failed: the server answered 500.")]
    [InlineData("File", "The file is saved, but Studio could not add it to the library: it is locked.")]
    public void Sentence_ACommonWordAsTheTitle_ReadsCorrectly(string title, string sentence) =>
        NsfwMask.Sentence(sentence, title, words: [title], pieces: [], tellers: [title]).Should().Be(sentence);

    [Theory]
    [InlineData("Load", "Load could not be added.", "Lo… could not be added.")]
    [InlineData("Mihaila Krea", "Mihaila Krea broke.", "Mi… broke.")]
    [InlineData("Mihaila Krea", "It broke: Mihaila Krea", "It broke: Mi…")]
    [InlineData("Mihaila Krea", "\"Mihaila Krea\", (mihaila krea) and 'MIHAILA KREA'.", "\"Mi…\", (Mi…) and 'Mi…'.")]
    [InlineData("Mihaila Krea", "Mihaila Krea's file, Mihaila Krea-2 and Mihaila Krea2.", "Mi…'s file, Mi…-2 and Mihaila Krea2.")]
    [InlineData("C++ (v2) [x]", "The download failed: C++ (v2) [x] is broken.", "The download failed: C+… is broken.")]
    [InlineData("C++ (v2) [x]", "The download failed: C%2B%2B%20%28v2%29%20%5Bx%5D is broken.", "The download failed: C+… is broken.")]
    [InlineData("$_Money", "Failed: $_Money broke.", "Failed: $_… broke.")]
    public void Scrub_AModelsName_AsAWholeWord(string title, string sentence, string masked) =>
        Scrub(sentence, title).Should().Be(masked);

    // Review round 1, S3: the name in another spelling.
    [Theory]
    [InlineData("The download failed: Mihaila_Krea refused.")]
    [InlineData("The download failed: Mihaila  Krea refused.")]
    [InlineData("The download failed: Mihaila-Krea refused.")]
    [InlineData("The download failed: Mihaila+Krea refused.")]
    [InlineData("The download failed: Mihaila.Krea refused.")]
    [InlineData("The download failed: Mihaila%20Krea refused.")]
    [InlineData("The download failed: MihailaKrea refused.")]
    public void Scrub_AModelsName_JoinedAnyOtherWay(string sentence) =>
        Scrub(sentence, "Mihaila Krea").Should().Be("The download failed: Mi… refused.");

    [Theory]
    [InlineData("mihaila krea v3.safetensors is locked", "Mi… is locked")]
    [InlineData("mihaila_krea_v3.safetensors is locked", "Mi… is locked")]
    [InlineData("mihaila-krea-v3.safetensors is locked", "Mi… is locked")]
    [InlineData("mihaila+krea+v3.safetensors is locked", "Mi… is locked")]
    [InlineData("mihaila%20krea%20v3.safetensors is locked", "Mi… is locked")]
    [InlineData("xmihaila krea v3.safetensorsx is locked", "xMi…x is locked")]
    public void Scrub_AFileName_IsAPiece_InAnyOfItsSpellings(string sentence, string masked) =>
        NsfwMask.Scrub(sentence, "Mihaila Krea", words: [], pieces: ["mihaila  krea v3.safetensors"]).Should().Be(masked);

    // In a script written without blanks there is no word edge: a name there is matched as a piece, wherever it stands.
    [Fact]
    public void Scrub_ANameInAScriptWithoutBlanks_IsAPiece() =>
        Scrub("The download failed: ダウンロード東京の夜が見つかりません", "東京の夜")
            .Should().Be("The download failed: ダウンロード東京…が見つかりません");

    [Fact]
    public void Scrub_LeavesTheKeptPartsAsTheyAre() =>
        NsfwMask.Scrub(@"In use: X:\Loras\Krea 2\Mi… and Krea 2.", "Mihaila Krea", words: ["Krea 2"], pieces: [], keep: [@"X:\Loras\Krea 2\Mi…"])
            .Should().Be(@"In use: X:\Loras\Krea 2\Mi… and Mi….");

    // ---------- the last guard ----------

    [Fact]
    public void TellingWords_AreTheRunsOfFourOrMore_WithoutTheWordsThatTellNothing()
    {
        NsfwMask.TellingWords("Mihaila Krea", "v3 Velvet").Should().Equal("Mihaila", "Krea", "Velvet");
        NsfwMask.TellingWords("LoRA Style Model", "Version 2 checkpoint", "DoRA LoCon safetensors", null, " ").Should().BeEmpty();
        NsfwMask.TellingWords("東京の夜").Should().Equal("東京の夜");
    }

    private static string Sentence(string text, string title = "Mihaila Krea", string version = "v3 Velvet",
        string?[]? pieces = null, string?[]? keep = null) =>
        NsfwMask.Sentence(text, title, words: [title, version], pieces: pieces ?? [], tellers: [title, version], keep);

    [Theory]
    [InlineData("The download failed: the server answered 500.")]
    [InlineData("The download failed: Mi… could not be read.")]
    [InlineData("Civitai refused this download.")]
    public void Sentence_ThatNamesNothing_IsShownAsItIs(string text) => Sentence(text).Should().Be(text);

    [Theory]
    [InlineData("The download failed: velvet-edition.zip is gone.")]
    [InlineData("The download failed: the file of Mihaila is gone.")]
    [InlineData("The download failed: KREA answered 403.")]
    public void Sentence_WhoseReasonStillTellsTheModel_SaysSo(string text) =>
        Sentence(text).Should().Be("The download failed. The reason names the model: switch to NSFW mode to read it.");

    [Fact]
    public void Sentence_WithoutAHead_ThatStillTellsTheModel_SaysSo() =>
        Sentence("Mihaila's file broke.").Should().Be("This message names the model: switch to NSFW mode to read it.");

    [Fact]
    public void Sentence_MasksTheReason_AndKeepsTheHead() =>
        Sentence("The download failed: v3 Velvet of Mihaila Krea broke.").Should().Be("The download failed: Mi… of Mi… broke.");

    // A telling word that is also one of Studio's own words: the fixed head is neither masked nor looked at.
    [Fact]
    public void Sentence_ATitleOfStudiosOwnWords_LeavesTheHeadAlone()
    {
        string?[] pieces = ["download helper.safetensors", "download helper"];
        Sentence("The download failed: the server answered 500.", "Download Helper", "v1", pieces)
            .Should().Be("The download failed: the server answered 500.");
        Sentence("The download failed: download helper.safetensors is locked", "Download Helper", "v1", pieces)
            .Should().Be("The download failed: Do… is locked");
    }

    [Fact]
    public void Sentence_DoesNotLookAtTheKeptParts() =>
        Sentence(@"The file is in use by another program right now: X:\Loras\Mihaila\Mi…", keep: [@"X:\Loras\Mihaila\Mi…"])
            .Should().Be(@"The file is in use by another program right now: X:\Loras\Mihaila\Mi…");

    [Fact]
    public void Sentence_InAScriptWithoutBlanks_GuardsByPiece() =>
        NsfwMask.Sentence("The download failed: 東京の夜が見つかりません", "東京の夜", words: [], pieces: [], tellers: ["東京の夜"])
            .Should().Be("The download failed. The reason names the model: switch to NSFW mode to read it.");
}
