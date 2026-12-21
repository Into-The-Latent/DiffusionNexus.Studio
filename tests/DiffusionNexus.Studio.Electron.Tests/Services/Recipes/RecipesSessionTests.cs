using DiffusionNexus.Studio.Electron.Services.Recipes;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Recipes;

/// <summary>The Recipes page's state in one window (#49): it listens while the window lives, and lets go when it goes.</summary>
public sealed class RecipesSessionTests
{
    private readonly FakeRecipes _recipes = new();
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeDownloads _downloads = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(new DateTime(2026, 10, 28, 12, 0, 0, DateTimeKind.Local)));

    [Fact]
    public async Task DisposingTheSession_LetsGoOfEveryEvent()
    {
        var session = new RecipesSession(_recipes, _library, _database, _downloads, _clock);
        await session.StartAsync();

        _recipes.Listeners.Should().Be(1, "the store's Changed");
        _recipes.BringingOverListeners.Should().Be(1);
        _library.CardsChangedListeners.Should().Be(1);
        _downloads.ChangedListeners.Should().Be(1);
        _database.ChangedSubscribers.Should().Be(1);
        _clock.Timers.Should().Be(1, "the midnight timer");

        session.Dispose();

        _recipes.Listeners.Should().Be(0);
        _recipes.BringingOverListeners.Should().Be(0);
        _library.CardsChangedListeners.Should().Be(0);
        _downloads.ChangedListeners.Should().Be(0);
        _database.ChangedSubscribers.Should().Be(0);
        _clock.Timers.Should().Be(0);

        // An event that was already on its way does nothing, and the clock fires nothing any more.
        _recipes.RaiseChanged(1);
        _clock.Advance(TimeSpan.FromDays(1));
        _clock.Timers.Should().Be(0);
    }

    // ---------- the import of the old app's recipes (review round 3 of #49): the page reads the session's state only ----------

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private RecipesSession NewSession() => new(_recipes, _library, _database, _downloads, _clock);

    [Fact]
    public async Task AnImportWithNothingToDo_NeverSaysIt()
    {
        using var session = NewSession();

        await session.StartAsync();

        session.IsBringingOldRecipesOver.Should().BeFalse("the store never said it brings anything over");
    }

    [Fact]
    public async Task ASessionStartedWhileTheImportRuns_SaysIt()
    {
        _recipes.SetBringingOver(true);
        using var session = NewSession();

        await session.StartAsync();

        session.IsBringingOldRecipesOver.Should().BeTrue();
    }

    [Fact]
    public async Task WhenTheStoresFlagIsDown_ButItsEventNotYetRaised_TheSessionStillSaysIt()
    {
        using var session = NewSession();
        await session.StartAsync();
        _recipes.SetBringingOver(true);

        _recipes.SetBringingOver(false, say: false);

        session.IsBringingOldRecipesOver.Should().BeTrue("the page must not see the store's flag before the session's tail begins");

        _recipes.SetBringingOver(false);

        SpinWait.SpinUntil(() => !session.IsBringingOldRecipesOver, Patience).Should().BeTrue("the tail's read landed");
    }

    [Fact]
    public async Task TheTail_EndsOnlyWithARead_ThatBeganAfterTheEnd()
    {
        using var session = NewSession();
        await session.StartAsync();
        _recipes.SetBringingOver(true);
        // A read begins before the import ends (the last recipe landed) and waits.
        var before = new TaskCompletionSource();
        _recipes.ListGate = before;
        _recipes.RaiseChanged(1);
        _recipes.ListCalls.Should().Be(2);

        _recipes.SetBringingOver(false);
        var after = new TaskCompletionSource();
        _recipes.ListGate = after;
        before.SetResult();

        SpinWait.SpinUntil(() => _recipes.ListCalls == 3, Patience).Should().BeTrue("the end asked for a read of its own");
        session.HasList.Should().BeTrue();
        session.IsBringingOldRecipesOver.Should().BeTrue("the read that landed began before the end");

        var raised = 0;
        session.Changed += () => Interlocked.Increment(ref raised);
        after.SetResult();

        SpinWait.SpinUntil(() => Volatile.Read(ref raised) > 0, Patience).Should().BeTrue("the page is told once the line goes");
        session.IsBringingOldRecipesOver.Should().BeFalse();
    }

    [Fact]
    public async Task TheTail_EndsWithAFailedRead_TooAndThePageSaysWhy()
    {
        using var session = NewSession();
        await session.StartAsync();
        _recipes.SetBringingOver(true);
        _recipes.ListFails = new IOException("The folder could not be read.");
        var raised = 0;
        session.Changed += () => Interlocked.Increment(ref raised);

        _recipes.SetBringingOver(false);

        SpinWait.SpinUntil(() => Volatile.Read(ref raised) > 0, Patience).Should().BeTrue("the failed read is told");
        session.ListProblem.Should().Be("The folder could not be read.");
        session.IsBringingOldRecipesOver.Should().BeFalse("a failed read ends it too: the page then says why");
    }
}
