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
}
