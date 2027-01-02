using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Civitai.Training;

/// <summary>What the user can show Civitai for who he is. Today the key of the settings; a sign-in would be another one.</summary>
public interface ICivitaiToken
{
    /// <summary>Null: there is none. Asked anew for every request, and kept by nobody. Throws an IOException when nobody can say right now.</summary>
    Task<string?> GetAsync(CancellationToken ct = default);
}

/// <summary>The Civitai key of the settings.</summary>
public sealed class CivitaiKeyToken(IApiKeys keys) : ICivitaiToken
{
    public async Task<string?> GetAsync(CancellationToken ct = default)
    {
        if (await keys.GetAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false) is { } key) return key;

        // The settings answer "nothing" also for a file another program holds; "saved" means that it has just let go of it.
        return await keys.GetStateAsync(ApiKeyKind.Civitai, ct).ConfigureAwait(false) is ApiKeyState.Unread or ApiKeyState.Saved
            ? throw new IOException("The settings cannot be read right now.")
            : null;
    }
}

/// <summary>What came of asking for a price.</summary>
public enum PriceState
{
    Priced,

    /// <summary>Civitai does not take the key, or it is none that can be sent.</summary>
    KeyRefused,

    /// <summary>There is none. Nobody was asked.</summary>
    NoKey,

    /// <summary>The settings could not be read.</summary>
    KeyUnread,

    /// <summary>Civitai does not take this training: <see cref="PriceAnswer.Said"/> says why, or <see cref="PriceAnswer.IsTooLittle"/> does.</summary>
    Refused,

    /// <summary>No connection, no answer in time, or a server that is busy.</summary>
    NotReachable,

    /// <summary>An answer without a price in it.</summary>
    Unreadable
}

/// <param name="Buzz">Only of a price.</param>
/// <param name="IsTooLittle">Whether the account has too little of the kind that was asked for; null: Civitai did not say.</param>
/// <param name="Said">Civitai's own words, for the page. Never for the log: nobody knows what they name.</param>
/// <param name="Status">The number of the answer, for the log; null: there was none.</param>
public sealed record PriceAnswer(PriceState State, long Buzz = 0, bool? IsTooLittle = null, string? Said = null, int? Status = null);

/// <summary>How much Buzz the account has. Null is "not known", which is never 0. <b>It goes into no log and no file.</b></summary>
public sealed record BuzzBalance(long? Blue, long? Green, long? Yellow)
{
    public static BuzzBalance Unknown { get; } = new(null, null, null);

    public long? Of(BuzzKind kind) => kind switch
    {
        BuzzKind.Blue => Blue,
        BuzzKind.Green => Green,
        BuzzKind.Yellow => Yellow,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Without the numbers, so that none gets into a log by accident.</summary>
    public override string ToString() => nameof(BuzzBalance);
}

/// <summary>Civitai's trainer (#182): what a training would cost. Nothing here can start one, or spend anything.</summary>
public interface ICivitaiTraining
{
    /// <summary>Civitai's own price. Never throws but for the caller's own stop.</summary>
    Task<PriceAnswer> PriceAsync(TrainingRun run, BuzzKind kind, CancellationToken ct = default);

    /// <summary>
    /// What the account has of each kind. Civitai has written this answer down nowhere, so it may be gone tomorrow: then it is
    /// <see cref="BuzzBalance.Unknown"/>, and nothing else may depend on it. Never throws but for the caller's own stop.
    /// </summary>
    Task<BuzzBalance> BalanceAsync(CancellationToken ct = default);
}
