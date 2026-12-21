using DiffusionNexus.Studio.Downloads.Waitlist;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Waitlist;

/// <summary>The time left in words: always rounded up, in the largest unit that fits; singular for 1.</summary>
public sealed class WaitTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    public static TheoryData<TimeSpan, string> Lefts => new()
    {
        { TimeSpan.FromDays(2) + TimeSpan.FromHours(5), "3 days" },
        { TimeSpan.FromDays(1), "1 day" },
        { TimeSpan.FromHours(23) + TimeSpan.FromMinutes(10), "1 day" },
        { TimeSpan.FromHours(23), "23 hours" },
        { TimeSpan.FromMinutes(61), "2 hours" },
        { TimeSpan.FromMinutes(60), "1 hour" },
        { TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(10), "1 hour" },
        { TimeSpan.FromMinutes(59), "59 minutes" },
        { TimeSpan.FromSeconds(20), "1 minute" },
    };

    [Theory]
    [MemberData(nameof(Lefts))]
    public void Left_RoundsUp_InTheLargestUnitThatFits(TimeSpan left, string expected)
    {
        WaitText.Left(Now + left, Now).Should().Be(expected);
        WaitText.Button(Now + left, Now).Should().Be("Wait " + expected);
    }

    [Fact]
    public void ADateThatHasPassed_HasNoTimeLeft()
    {
        WaitText.Left(Now.AddSeconds(-1), Now).Should().BeNull();
        WaitText.Left(Now, Now).Should().BeNull();
    }

    [Fact]
    public void NoDate_HasNoTimeLeft_AndTheButtonReadsWait()
    {
        WaitText.Left(null, Now).Should().BeNull();
        WaitText.Button(null, Now).Should().Be("Wait");
    }

    [Theory]
    [InlineData(WaitState.Waiting, 5, "Free in 5 hours")]
    [InlineData(WaitState.Waiting, null, "Early access, no end date named")]
    [InlineData(WaitState.Waiting, -1, "Free now · 1.0 MB")]
    [InlineData(WaitState.Free, null, "Free now · 1.0 MB")]
    [InlineData(WaitState.Paid, 5, "For sale for good. It will not become free.")]
    [InlineData(WaitState.Gone, null, "This version is no longer on Civitai.")]
    [InlineData(WaitState.CheckFailed, 5, "Civitai could not be reached at the last check. The date may be old.")]
    public void Row_ReadsTheStateLine(WaitState state, int? hours, string expected)
    {
        var entry = WaitlistEntryTests.Entry(hours is { } h ? Now.AddHours(h) : null, state) with { SizeBytes = 1024 * 1024 };

        WaitText.Row(entry, Now).Should().Be(expected);
    }

    [Fact]
    public void Row_ForAGoneEntry_IsItsNote()
    {
        var entry = WaitlistEntryTests.Entry(null, WaitState.Gone) with { Note = "This version is gone. The same file is on Civitai as \"A — B\", which is already on your waitlist." };

        WaitText.Row(entry, Now).Should().Be(entry.Note);
    }

    [Fact]
    public void Row_ForAFreeEntryWithoutASize_IsFreeNow()
    {
        var entry = WaitlistEntryTests.Entry(null, WaitState.Free) with { SizeBytes = null };

        WaitText.Row(entry, Now).Should().Be("Free now");
    }

    // ---------- #65: a masked row's notes name no model ----------

    public static TheoryData<string?, string?> MaskedNotes => new()
    {
        { null, null },
        { "  ", null },
        { WaitText.GoneText, WaitText.GoneText },
        {
            "This version is no longer on Civitai, and looking for its file elsewhere failed.",
            "This version is no longer on Civitai, and looking for its file elsewhere failed."
        },
        {
            "The creator published this file again as \"Velvet — V5 Secret\". Studio follows that one.",
            "The creator published this file again under another name. Studio follows that one."
        },
        {
            "The creator published this file again as \"Velvet — V5 Secret\". Studio follows that one. That one is gone too.",
            "The creator published this file again under another name. Studio follows that one. That one is gone too."
        },
        {
            "This version is gone; the same file is now on Civitai as Velvet — V5 Secret.",
            "The creator published this file again under another name. Studio follows that one."
        },
        {
            "This version is gone. The same file is on Civitai as \"Velvet — V5 Secret\", which is already on your waitlist.",
            "This version is gone. The same file is on Civitai under another name, which is already on your waitlist."
        },
        // A note Studio did not write (the old app's list) may name anything: a masked row leaves it out.
        { "Velvet was taken down by its creator.", null },
    };

    [Theory]
    [MemberData(nameof(MaskedNotes))]
    public void MaskedNote_KeepsTheMeaning_WithoutAName(string? note, string? masked) => WaitText.MaskedNote(note).Should().Be(masked);

    [Theory]
    [InlineData("The creator published this file again as \"Velvet — V5\". Studio follows that one. That one is gone too.",
        "The creator published this file again under another name. Studio follows that one. That one is gone too.")]
    [InlineData("Velvet was taken down by its creator.", WaitText.GoneText)]
    [InlineData(null, WaitText.GoneText)]
    public void Row_Masked_ForAGoneEntry_IsItsMaskedNote_ElseGone(string? note, string expected)
    {
        var entry = WaitlistEntryTests.Entry(null, WaitState.Gone) with { Note = note };

        WaitText.Row(entry, Now, masked: true).Should().Be(expected);
    }

    [Fact]
    public void Row_Masked_ForAnyOtherState_IsTheStateLine()
    {
        var entry = WaitlistEntryTests.Entry(Now.AddHours(5), WaitState.Waiting) with { Note = "The creator published this file again as \"Velvet — V5\". Studio follows that one." };

        WaitText.Row(entry, Now, masked: true).Should().Be("Free in 5 hours");
    }

    // ---------- #65 review round 2: a masked entry's answer by its kind, never its text ----------

    private const string Hostile = "Velvet Mihaila V4 Secret: velvet_secret.safetensors was refused.";

    [Fact]
    public void StillEarlyAccess_IsMadeFromTheDate()
    {
        WaitText.StillEarlyAccess(Now.AddDays(2).AddHours(5), Now).Should().Be("It is still in early access: free in 3 days.");
        WaitText.StillEarlyAccess(null, Now).Should().Be("It is still in early access: no end date named.");
        WaitText.StillEarlyAccess(Now.AddDays(-1), Now).Should().Be("It is still in early access: no end date named.");
    }

    [Theory]
    [InlineData(WaitlistDownloadResult.StillEarlyAccess, Hostile, "It is still in early access: free in 3 days.")]
    [InlineData(WaitlistDownloadResult.NoLoraFolder, Hostile, "No LoRA folder is set. Add one in Settings.")]
    [InlineData(WaitlistDownloadResult.CouldNotCheck, "It is no longer on the waitlist.", "It is no longer on the waitlist.")]
    [InlineData(WaitlistDownloadResult.CouldNotCheck, "Civitai could not be reached. Nothing was downloaded.",
        "Civitai could not be reached. Nothing was downloaded.")]
    [InlineData(WaitlistDownloadResult.CouldNotCheck, Hostile, "It could not be downloaded. Switch to NSFW mode to read why.")]
    [InlineData(WaitlistDownloadResult.CouldNotCheck, "The download could not be added: It is no longer on the waitlist.",
        "It could not be downloaded. Switch to NSFW mode to read why.")]
    [InlineData(WaitlistDownloadResult.Gone, Hostile, "It could not be downloaded. Switch to NSFW mode to read why.")]
    [InlineData(WaitlistDownloadResult.Queued, Hostile, "It could not be downloaded. Switch to NSFW mode to read why.")]
    public void MaskedSaid_ByTheKind_NeverTheText(WaitlistDownloadResult result, string text, string masked)
    {
        var entry = WaitlistEntryTests.Entry(Now.AddDays(3), WaitState.Waiting);

        WaitText.MaskedSaid(result, text, entry, Now).Should().Be(masked);
    }

    // Review round 3 of #65: only a text that IS the constant is shown; one that merely holds it (with a name before
    // or after it, in another case, with a character nobody sees) gets the neutral sentence.
    [Theory]
    [InlineData("It is no longer on the waitlist. Mihaila Krea")]
    [InlineData("Mihaila Krea: It is no longer on the waitlist.")]
    [InlineData("it is no longer on the waitlist.")]
    [InlineData("Civitai could not be reached. Nothing was downloaded. Mihaila")]
    [InlineData("Mihaila: Civitai could not be reached. Nothing was downloaded.")]
    [InlineData("Civitai could not be reached. Nothing was downloaded.\u200B")]
    public void MaskedSaid_OfATextThatOnlyHoldsAConstant_IsTheNeutralSentence(string text)
    {
        var entry = WaitlistEntryTests.Entry(Now.AddDays(3), WaitState.Waiting);

        WaitText.MaskedSaid(WaitlistDownloadResult.CouldNotCheck, text, entry, Now).Should().Be(WaitText.MaskedCouldNotDownload);
    }

    [Fact]
    public void MaskedSaid_OfAnEqualTextThatIsAnotherObject_IsTheConstant()
    {
        var entry = WaitlistEntryTests.Entry(Now.AddDays(3), WaitState.Waiting);
        var built = new string(WaitText.NotListedText.ToCharArray());

        ReferenceEquals(built, WaitText.NotListedText).Should().BeFalse();
        WaitText.MaskedSaid(WaitlistDownloadResult.CouldNotCheck, built, entry, Now).Should().Be(WaitText.NotListedText);
    }

    [Fact]
    public void TheWaitlistsSentences_AreTheConstants()
    {
        WaitText.NotListedText.Should().Be("It is no longer on the waitlist.");
        WaitText.UnreachableText.Should().Be("Civitai could not be reached. Nothing was downloaded.");
        WaitText.NoLoraFolderText.Should().Be("No LoRA folder is set. Add one in Settings.");
    }
}
