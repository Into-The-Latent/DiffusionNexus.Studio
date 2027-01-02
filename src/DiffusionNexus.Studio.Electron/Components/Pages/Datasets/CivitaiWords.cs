using System.Globalization;
using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Electron.Services.Training;

namespace DiffusionNexus.Studio.Electron.Components.Pages.Datasets;

/// <summary>The sentences of "Train at Civitai" (#182). The owner went through them one by one in the mock-up.</summary>
internal static class CivitaiWords
{
    public const string KeyPage = "https://civitai.com/user/account", BuzzPage = "https://civitai.com/user/buzz-dashboard", TrainerPage = "https://civitai.com/models/train";

    public const string CreateKey = "Create a key on Civitai", CreateKeyTip = "Opens Civitai's account page in your browser.";

    /// <summary>1,000 bought Buzz cost one dollar.</summary>
    private const decimal BuzzForADollar = 1000;

    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>"blue Buzz".</summary>
    public static string Buzz(BuzzKind kind) => $"{kind.ToString().ToLowerInvariant()} Buzz";

    /// <summary>Where one gets it, and what it is not for.</summary>
    public static string From(BuzzKind kind) => kind switch
    {
        BuzzKind.Blue => "Earned on Civitai, cannot be bought",
        BuzzKind.Green => "Bought by card, not for mature pictures",
        _ => "Bought with crypto",
    };

    /// <summary>A base model in the list, with its price.</summary>
    /// <param name="isAsked">False: with the numbers below nobody can train this one, so there is nothing to ask.</param>
    public static string Option(TrainingBase of, PriceAnswer? answer, bool isAsked) => answer switch
    {
        null => isAsked ? $"{of.Name} · asking…" : of.Name,
        { State: PriceState.Priced } => $"{of.Name} · {Number(answer.Buzz)} Buzz",
        { State: PriceState.Refused, IsTooLittle: not true } => $"{of.Name} · refused by Civitai",
        _ => $"{of.Name} · no price",
    };

    public static string Have(BuzzBalance? balance, BuzzKind kind) =>
        balance is null ? "Asking…" : balance.Of(kind) is { } have ? $"You have {Number(have)}" : "Amount not told";

    public static string Enough(BuzzLook look, BuzzBalance? balance, BuzzKind kind) => look switch
    {
        { Enough: BuzzEnough.Enough, Amount: { } left } => $"Enough. {Number(left)} left afterwards",
        { Enough: BuzzEnough.Enough } => "Enough for this training",
        { Enough: BuzzEnough.TooLittle, Amount: { } missing } => $"{Number(missing)} too little for this training",

        // The number beside it says something else.
        { Enough: BuzzEnough.TooLittle } => balance?.Of(kind) is null ? "Too little for this training" : "Civitai says: too little for this training",
        { Enough: BuzzEnough.NotTaken } => "Civitai does not take it for this training",
        { Enough: BuzzEnough.NotTold } => "Civitai does not say whether it is enough",
        _ => "",
    };

    /// <summary>Why there is no price.</summary>
    public static string WhyNoPrice(PriceAnswer answer) => answer switch
    {
        { State: PriceState.Refused, IsTooLittle: true } => "You have too little of this Buzz, so Civitai names no price.",
        { State: PriceState.Refused, Said: { } said } => $"Civitai says: “{said}”",
        { State: PriceState.NotReachable, Status: 429 } => "Civitai asks to wait a moment before it gives more prices.",
        { State: PriceState.NotReachable } => "Civitai does not answer right now.",
        { State: PriceState.KeyUnread } => "Your key could not be read right now.",
        _ => "There was no price in Civitai's answer.",
    };

    public static string Dollars(BuzzKind kind, long buzz) =>
        kind == BuzzKind.Blue ? "none, it is earned" : "about $" + (buzz / BuzzForADollar).ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>"about 35×".</summary>
    public static string Seen(TrainingRun run)
    {
        var times = (double)run.Steps * run.Batch / Math.Max(1, run.Pictures);
        return $"about {times.ToString(times < 10 ? "0.#" : "N0", CultureInfo.InvariantCulture)}×";
    }
}
