using DiffusionNexus.Studio.Engine.Catalog;

namespace DiffusionNexus.Studio.Engine;

/// <summary>
/// Studio's own ComfyUI (#117): set up, started, stopped and removed by Studio, one for the whole app. What it is used for has a door of its own.
/// Nothing here throws for what goes wrong: it is a sentence in <see cref="Current"/>, and the reason is in the log.
/// </summary>
public interface IEngine
{
    EngineState Current { get; }

    /// <summary><see cref="Current"/> is another one. Raised on any thread, during a download several times a second.</summary>
    event Action? Changed;

    /// <summary>
    /// Once, when Studio starts: looks whether there is an engine. An installation that was downloading its model when Studio was closed goes on by itself;
    /// one that was at another step is shown as stopped. It never starts the engine.
    /// </summary>
    Task StartAsync(CancellationToken ct = default);

    /// <summary>Looks once more: the drive may be back, or the model gone.</summary>
    Task LookAgainAsync(CancellationToken ct = default);

    /// <summary>Checks this PC and a folder for the engine. Changes nothing.</summary>
    /// <param name="folder">Null: where Studio would put it.</param>
    Task<EngineOffer> OfferAsync(string? folder, CancellationToken ct = default);

    /// <summary>Begins the installation; <see cref="Current"/> tells the rest. Nothing happens while one is running or an engine is there.</summary>
    void Install(EngineOffer offer);

    /// <summary>Goes on with an installation that stopped, from where nothing half finished is built on.</summary>
    void TryAgain();

    /// <summary>What is there stays, for <see cref="TryAgain"/> or <see cref="RemoveAsync"/>.</summary>
    void StopInstalling();

    /// <summary>Fetches the caption model of an installed engine again, after its files were deleted.</summary>
    void FetchModel();

    // ---------- another model (#144) ----------

    /// <summary>What going (back) to the model Studio brings along would mean. Changes nothing.</summary>
    Task<ModelOffer> ModelOfferAsync(CancellationToken ct = default);

    /// <summary>Looks at two files the user has chosen. Changes nothing.</summary>
    Task<OwnModel> LookAtModelAsync(string model, string projector, CancellationToken ct = default);

    /// <summary>
    /// Has the engine write a test caption with another model, and only when that has worked is it the engine's from now on. <see cref="EngineState.ModelChange"/> tells how
    /// it goes. Whatever goes wrong, the engine keeps the one it has. Nothing happens while an installation or another change is under way.
    /// </summary>
    /// <param name="own">The user's files, which stay where they are; null: the model Studio brings along, fetched when it is not there.</param>
    void ChangeModel(ModelFiles? own);

    void StopChangingModel();

    /// <summary>The user has read how the last change ended.</summary>
    void DismissModelChange();

    /// <summary>What Studio has fetched into the engine's folder and does not use any more; null: nothing.</summary>
    Task<UnusedModel?> LookForUnusedModelAsync(CancellationToken ct = default);

    /// <summary>Deletes it for good. It can be fetched again.</summary>
    /// <returns>Null: it is gone. Otherwise the sentence for the page.</returns>
    Task<string?> RemoveUnusedModelAsync(CancellationToken ct = default);

    /// <summary>Measures what <see cref="RemoveAsync"/> would delete.</summary>
    Task<EngineContents> LookAtContentsAsync(CancellationToken ct = default);

    /// <summary>Stops the engine and deletes its folder for good.</summary>
    /// <returns>Null: it is gone. Otherwise the sentence for the page: why it is still there, or what Windows kept of it.</returns>
    Task<string?> RemoveAsync(CancellationToken ct = default);

    /// <summary>Done when it is on, or when it could not be started.</summary>
    Task TurnOnAsync();

    Task TurnOffAsync();

    /// <summary>Studio is closing: an installation is ended so that the next start knows of it, and the engine is stopped.</summary>
    Task EndAsync();
}
