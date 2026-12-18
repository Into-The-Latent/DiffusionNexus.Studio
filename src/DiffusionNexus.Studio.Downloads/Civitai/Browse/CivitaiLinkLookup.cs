using System.Runtime.ExceptionServices;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Civitai.Browse;

/// <summary>One model a link or id resolved to, and the version the link pointed at (if any).</summary>
/// <param name="Model">The full model, with every version — it becomes a normal card.</param>
/// <param name="VersionId">The linked version; null means the latest. Always one the model lists.</param>
/// <param name="MatchLabel">Why the card is there ("Model ID 123").</param>
public sealed record CivitaiLinkMatch(CivitaiModel Model, int? VersionId, string MatchLabel);

/// <summary>
/// Result of <see cref="CivitaiLinkLookup.ResolveAsync"/>: the cards to show, and a status line — why there are none, or
/// what the cards do not say on their own (a linked version the model does not list, an id that could only be checked one
/// way).
/// </summary>
public sealed record CivitaiLinkLookupResult(IReadOnlyList<CivitaiLinkMatch> Matches, string? Message);

/// <summary>
/// Turns a <see cref="CivitaiLinkQuery"/> into the models to show as cards (the old app's issue #630, ported without its
/// log lines). A link costs one request (two when it names only a version); a bare number is looked up as a model id and
/// as a version id in parallel, and each hit becomes its own card — "if it can be two things it should yield two things".
/// </summary>
public sealed class CivitaiLinkLookup(ICivitaiClient client)
{
    /// <summary>
    /// A version lookup: the version, and its model when Civitai still serves that model.
    /// <paramref name="ModelError"/> is set when the version was found but loading its model failed.
    /// </summary>
    private sealed record VersionHit(CivitaiModelVersion Version, CivitaiModel? Model, Exception? ModelError = null);

    public async Task<CivitaiLinkLookupResult> ResolveAsync(CivitaiLinkQuery query, string? apiKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        // An image link is the recipe view's (#48); answer it as a link without a model rather than reading a version id
        // that is not there.
        if (query.IsLinkWithoutIds || query.IsImageLink)
        {
            return new([], "That Civitai link does not point at a model. Paste a model page link (…/models/123).");
        }

        var notes = new List<string>();
        var matches = query.IsBareId
            ? await ResolveBareIdAsync(query.ModelId!.Value, apiKey, notes, ct).ConfigureAwait(false)
            : await ResolveLinkAsync(query, apiKey, notes, ct).ConfigureAwait(false);

        var unavailable = matches.Where(m => !IsShowable(m.Model)).ToList();

        var showable = matches.Except(unavailable).ToList();
        if (showable.Count > 0)
        {
            // A bare number's other match may be archived: say so, or the user who meant that one only sees an unrelated
            // model.
            var shownNotes = unavailable.Select(UnavailableNote).Concat(notes).ToList();
            return new(showable, shownNotes.Count == 0 ? null : string.Join(" ", shownNotes));
        }

        var message = unavailable.Count > 0
            ? string.Join(" ", unavailable.Select(UnavailableNote).Concat(notes))
            : notes.Count > 0
                ? string.Join(" ", notes)
                : query.IsBareId
                    ? $"Civitai has no model and no version with ID {query.ModelId}."
                    : query.VersionId is int v && query.ModelId is null
                        ? $"Civitai has no version with ID {v}."
                        : $"Civitai has no model with ID {query.ModelId}.";
        return new([], message);
    }

    private static string UnavailableNote(CivitaiLinkMatch match) => match.Model.Mode is not null
        ? $"Model {match.Model.Id} \"{match.Model.Name}\" is no longer available on Civitai (archived or taken down)."
        : $"Model {match.Model.Id} \"{match.Model.Name}\" has no published versions on Civitai, so there is nothing to download.";

    /// <summary>Same rule the name search applies to its pages (archived/taken-down and empty models are dropped).</summary>
    private static bool IsShowable(CivitaiModel model) => model.Mode is null && model.ModelVersions.Count > 0;

    private async Task<List<CivitaiLinkMatch>> ResolveLinkAsync(
        CivitaiLinkQuery query, string? apiKey, List<string> notes, CancellationToken ct)
    {
        if (query.ModelId is int modelId)
        {
            var model = await client.GetModelAsync(modelId, apiKey, ct).ConfigureAwait(false);
            if (model is null) return [];
            return [MatchFor(model, query.VersionId, notes)];
        }

        var versionId = query.VersionId!.Value;
        var hit = await GetVersionAsync(versionId, apiKey, ct).ConfigureAwait(false);
        if (hit is null) return [];
        if (hit.Model is null)
        {
            notes.Add(GoneModelNote(hit));
            return [];
        }

        return [MatchFor(hit.Model, versionId, notes)];
    }

    private async Task<List<CivitaiLinkMatch>> ResolveBareIdAsync(
        int id, string? apiKey, List<string> notes, CancellationToken ct)
    {
        // Each half on its own: a 429 or 5xx on one must not throw away what the other found.
        var modelTask = Attempt(() => client.GetModelAsync(id, apiKey, ct), ct);
        var versionTask = Attempt(() => GetVersionAsync(id, apiKey, ct, tolerateModelFailure: true), ct);
        var (asModel, modelError) = await modelTask.ConfigureAwait(false);
        var (asVersion, versionError) = await versionTask.ConfigureAwait(false);

        if (modelError is not null && versionError is not null)
        {
            ExceptionDispatchInfo.Capture(modelError).Throw();
        }

        // The number is a version of the very model it also names: one card, the version linked. Matched on the version's
        // model id and built from whichever half loaded that model, so a failure of either of the two (duplicate) loads
        // changes nothing — and, decided before the failure notes, no "could not check whether N is a model ID" lands
        // under model N's card.
        if (asVersion is not null && asVersion.Version.ModelId == id && (asModel ?? asVersion.Model) is { } sameModel)
        {
            return [MatchFor(sameModel, id, notes, listedLabel: $"Model + version ID {id}")];
        }

        // One half failed: say what the other half found too, so a lone failure note can't read as if something had been
        // found.
        if (modelError is not null)
        {
            if (asVersion is null) notes.Add($"Civitai has no version with ID {id}.");
            notes.Add($"Could not check whether {id} is a model ID ({modelError.Message}).");
        }

        if (versionError is not null)
        {
            if (asModel is null) notes.Add($"Civitai has no model with ID {id}.");
            notes.Add($"Could not check whether {id} is a version ID ({versionError.Message}).");
        }

        var matches = new List<CivitaiLinkMatch>();

        if (asModel is not null) matches.Add(new(asModel, null, $"Model ID {id}"));
        if (asVersion is not null)
        {
            if (asVersion.ModelError is { } loadError)
                notes.Add($"Version {id} belongs to model {asVersion.Version.ModelId}, which could not be loaded ({loadError.Message}).");
            else if (asVersion.Model is null) notes.Add(GoneModelNote(asVersion));
            else matches.Add(MatchFor(asVersion.Model, id, notes));
        }

        return matches;
    }

    /// <summary>
    /// A match that links <paramref name="versionId"/> only when the model actually lists it. A version Civitai serves on
    /// its own endpoint but not in the model's list (unpublished, hidden) would otherwise leave a card claiming "Version ID
    /// N" while a click downloads another one. The card then links the latest under a model label, and the status line
    /// says so.
    /// </summary>
    private static CivitaiLinkMatch MatchFor(CivitaiModel model, int? versionId, List<string> notes, string? listedLabel = null)
    {
        if (versionId is not int v) return new(model, null, $"Model ID {model.Id}");
        if (model.ModelVersions.Any(mv => mv.Id == v)) return new(model, v, listedLabel ?? $"Version ID {v}");

        // A model ResolveAsync drops gets no card, so a note about its version would describe nothing.
        if (!IsShowable(model)) return new(model, null, $"Model ID {model.Id}");

        notes.Add($"Version {v} is not listed on \"{model.Name}\" on Civitai, so its latest version is ticked instead.");
        return new(model, null, $"Model ID {model.Id}");
    }

    private static string GoneModelNote(VersionHit hit) =>
        $"Version {hit.Version.Id} belongs to model {hit.Version.ModelId}, which Civitai no longer serves (deleted or private).";

    private static async Task<(T? Value, Exception? Error)> Attempt<T>(Func<Task<T?>> call, CancellationToken ct)
        where T : class
    {
        try
        {
            return (await call().ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return (null, ex);
        }
    }

    /// <summary>The version endpoint does not carry the sibling versions, so the card needs the model too.</summary>
    /// <param name="tolerateModelFailure">
    /// The bare-id path reports each half on its own: a failure loading the version's model is then returned in
    /// <see cref="VersionHit.ModelError"/> instead of being taken for a failed version check.
    /// </param>
    private async Task<VersionHit?> GetVersionAsync(int versionId, string? apiKey, CancellationToken ct, bool tolerateModelFailure = false)
    {
        var version = await client.GetModelVersionAsync(versionId, apiKey, ct).ConfigureAwait(false);
        if (version is null || version.ModelId <= 0) return null;
        if (!tolerateModelFailure) return new(version, await client.GetModelAsync(version.ModelId, apiKey, ct).ConfigureAwait(false));

        var (model, error) = await Attempt(() => client.GetModelAsync(version.ModelId, apiKey, ct), ct).ConfigureAwait(false);
        return new(version, model, error);
    }
}
