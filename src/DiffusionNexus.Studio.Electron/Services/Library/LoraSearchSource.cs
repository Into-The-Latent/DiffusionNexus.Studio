using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Viewer;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>
/// The LoRAs of the search (#29): the shared card list, matched by <see cref="LoraCardFilter.Matches"/> as the LoRA
/// Viewer does, so the list and the page count the same.
/// </summary>
public sealed class LoraSearchSource : ISearchSource
{
    private readonly ILoraCardList _cards;
    private readonly IStudioDatabase _database;

    public LoraSearchSource(ILoraCardList cards, IStudioDatabase database)
    {
        _cards = cards;
        _database = database;

        // Singletons all three: never unsubscribed.
        cards.Changed += () => Changed?.Invoke();
        database.Changed += () => Changed?.Invoke();
    }

    public SearchKind Kind => SearchKind.Loras;

    public string HomeHref => "lora-viewer";

    public bool HasPictures => true;

    public event Action? Changed;

    public void Prepare() => _ = PrepareAsync();

    public SearchAnswer Find(string text, ContentMode mode)
    {
        // Each read once: both change on other threads.
        var status = _database.Status;
        var list = _cards.Current;

        if (status.IsOpening())
            return new SearchAnswer([], "Opening your library…");

        if (status != DatabaseStatus.Ready)
            return CannotSearch(_database.Error);

        if (list.Error is not null)
            return CannotSearch(list.Error);

        if (list.Cards is not { } cards)
            return new SearchAnswer([], "Loading LoRAs…");

        return new SearchAnswer(
        [
            .. cards.Where(c => LoraCardFilter.Matches(c, text))
                .OrderByDescending(c => LoraCardFilter.MatchesName(c, text))
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.Key, StringComparer.Ordinal)
                .Select(c => Entry(c, mode)),
        ]);
    }

    private static SearchAnswer CannotSearch(string? reason) => new([], $"LoRAs cannot be searched: {reason ?? "no reason was given."}");

    // The picture the card's tile shows in the mode: in SFW the safe one or none, never an NSFW picture.
    private SearchEntry Entry(LoraCard card, ContentMode mode)
    {
        var (id, version) = mode == ContentMode.Sfw
            ? (card.SafePictureId, card.SafePictureVersion)
            : (card.PictureId, card.PictureVersion);
        var picture = id is { } known ? new ViewerPicture(LibraryImageUrls.Thumb(known, version), null) : null;
        return new SearchEntry(card.Name, HomeHref, card.IsNsfw, picture, card.Key);
    }

    private async Task PrepareAsync()
    {
        try
        {
            await _cards.GetAsync();
        }
        catch (Exception)
        {
            // The list keeps the reason, and Find says it.
        }
    }
}
