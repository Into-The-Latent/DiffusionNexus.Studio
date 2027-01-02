using DiffusionNexus.Studio.Civitai.Training;
using DiffusionNexus.Studio.Electron.Services.Training;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Training;

/// <summary>What Civitai is asked for, when, and what of it may be shown (#182).</summary>
public sealed class CivitaiPricesTests : IDisposable
{
    private readonly FakeCivitaiTraining _civitai = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly CivitaiPrices _prices;
    private int _changes;

    public CivitaiPricesTests() => _prices = new CivitaiPrices(_civitai, _clock, _log.For<CivitaiPrices>(), () => _changes++);

    public void Dispose() => _prices.Dispose();

    private static TrainingRun Run(string id, int steps = 2000) => TrainingRun.Of(TrainingBases.Of(id)!, steps, 57, 2);

    private static IReadOnlyList<TrainingRun> All(int steps = 2000) => [.. TrainingBases.All.Select(b => TrainingRun.Of(b, steps, 57, 2))];

    private void Ask(string id = "illustrious", int steps = 2000, BuzzKind kind = BuzzKind.Blue, bool typed = false) => _prices.Ask(Run(id, steps), All(steps), kind, typed);

    // ---------- what is asked ----------

    [Fact]
    public void EveryBase_IsAskedOnce_TheChosenOneFirst()
    {
        Ask("klein-9b");

        _civitai.AskedFor.Should().HaveCount(9).And.OnlyHaveUniqueItems().And.HaveElementAt(0, "klein-9b");
        _prices.Of(Run("flux1-dev"))!.Buzz.Should().Be(1900);
        _prices.Of(Run("klein-9b"))!.Buzz.Should().Be(1000);
        _changes.Should().BeGreaterThan(0);
    }

    [Fact]
    public void ThreeAtATime()
    {
        _civitai.IsHeld = true;

        Ask("pony");

        _civitai.Held.Select(h => h.Run.Base.Id).Should().Equal("pony", "illustrious", "sdxl");
        _civitai.AnswerOne("illustrious");
        _civitai.Held.Select(h => h.Run.Base.Id).Should().Equal("pony", "sdxl", "noobai");
    }

    [Fact]
    public void TheSameAgain_AsksNothing()
    {
        Ask();
        _civitai.Forget();

        Ask();
        Ask(typed: true);
        _clock.Advance(TimeSpan.FromSeconds(1));

        _civitai.Asked.Should().BeEmpty();
    }

    [Fact]
    public void AnotherBase_ShowsThePriceOfTheList()
    {
        Ask();
        _civitai.Forget();

        Ask("pony");

        _prices.Of(Run("pony"))!.Buzz.Should().Be(500);
        _civitai.AskedFor.Should().BeEmpty("its price is there, asked for a moment ago with the same numbers");
    }

    [Fact]
    public void AnotherKind_AsksForTheChosenBaseAlone()
    {
        Ask();
        _civitai.Forget();

        Ask(kind: BuzzKind.Yellow);

        _civitai.Asked.Should().Equal((Run("illustrious"), BuzzKind.Yellow));
    }

    [Fact]
    public void WhatIsTyped_IsAskedOnce_AfterTheLastKey()
    {
        Ask();
        _civitai.Forget();

        foreach (var steps in new[] { 3, 30, 300, 3000 })
        {
            Ask(steps: steps, typed: true);
            _clock.Advance(TimeSpan.FromMilliseconds(400));
        }

        _civitai.Asked.Should().BeEmpty();
        _prices.Of(Run("illustrious", 3000)).Should().BeNull("a price of other numbers is none of these");

        _clock.Advance(TimeSpan.FromMilliseconds(100));

        _civitai.Asked.Should().HaveCount(9).And.OnlyContain(a => a.Run.Steps == 3000);
        _prices.Of(Run("illustrious", 3000))!.Buzz.Should().Be(750);
    }

    [Fact]
    public void AnAnswerForOtherNumbers_IsNeverShown()
    {
        _civitai.IsHeld = true;
        Ask();
        Ask(steps: 4000);

        _civitai.Held.Where(h => h.Run.Steps == 2000).Should().HaveCount(3).And.OnlyContain(h => h.IsStopped, "nobody waits for them any more");
        _civitai.Held.Count(h => h.Run.Steps == 4000).Should().Be(3);
        var before = _changes;
        _civitai.AnswerOne("illustrious");

        _prices.Of(Run("illustrious", 4000)).Should().BeNull();
        _prices.Of(Run("illustrious")).Should().BeNull();
        _changes.Should().Be(before);
    }

    [Fact]
    public void GoingBackToOlderNumbers_AsksAnew()
    {
        Ask();
        Ask(steps: 4000);
        _civitai.Forget();

        Ask();

        _civitai.Asked.Should().HaveCount(9);
    }

    [Fact]
    public void WithoutNumbers_NothingIsAskedOrShown()
    {
        Ask();
        _civitai.Forget();

        _prices.Ask(null, [], BuzzKind.Blue, false);

        _civitai.Asked.Should().BeEmpty();
        _prices.Of(Run("illustrious")).Should().BeNull();
    }

    // ---------- what goes wrong ----------

    [Fact]
    public void ABaseThatIsRefused_LeavesTheOthers()
    {
        _civitai.Price = (run, _) => run.Base.Id == "sd15" ? new PriceAnswer(PriceState.Refused, Said: "Taken offline.", Status: 400) : FakeCivitaiTraining.Priced(500);

        Ask();

        _prices.Of(Run("sd15")).Should().Be(new PriceAnswer(PriceState.Refused, Said: "Taken offline.", Status: 400));
        All().Count(r => _prices.Of(r)!.State == PriceState.Priced).Should().Be(8);
    }

    [Fact]
    public void AKeyThatIsRefused_EndsTheAsking()
    {
        _civitai.Price = (_, _) => new PriceAnswer(PriceState.KeyRefused, Status: 401);

        Ask();

        _prices.KeyProblem.Should().Be(PriceState.KeyRefused);
        _civitai.Asked.Count.Should().BeLessThanOrEqualTo(3, "one is enough to know it, and no more than three are on their way");
        Ask(steps: 3000);
        _civitai.Asked.Count.Should().BeLessThanOrEqualTo(3);
    }

    [Fact]
    public void WithoutAKey_NothingMoreIsAskedEither()
    {
        _civitai.Price = (_, _) => new PriceAnswer(PriceState.NoKey);

        Ask();

        _prices.KeyProblem.Should().Be(PriceState.NoKey, "Civitai has refused nothing");
        _civitai.Asked.Count.Should().BeLessThanOrEqualTo(3);
    }

    // Review round 1: the price of blue stood there as that of green, with "Enough".
    [Fact]
    public void TheAnswerForTheChosenKind_IsTheOneThatIsShown()
    {
        var no = new PriceAnswer(PriceState.Refused, Said: "Not with green.", Status: 400);
        _civitai.Price = (_, kind) => kind == BuzzKind.Green ? no : FakeCivitaiTraining.Priced(500);
        _prices.AskBalance();
        Ask();

        Ask(kind: BuzzKind.Green);

        _prices.Of(Run("illustrious")).Should().Be(no);
        _prices.Look(BuzzKind.Green).Should().Be(new BuzzLook(BuzzEnough.NoPrice, null));

        Ask(kind: BuzzKind.Blue);

        _prices.Of(Run("illustrious"))!.Buzz.Should().Be(500);
        _prices.Look(BuzzKind.Green).Should().Be(new BuzzLook(BuzzEnough.NotTaken, null), "the number is enough, and Civitai has said no to it");
    }

    [Fact]
    public void APriceThatIsNotConfirmed_IsNotShownAnyMore()
    {
        Ask();
        Ask(kind: BuzzKind.Green);
        _civitai.Price = (_, _) => new PriceAnswer(PriceState.NotReachable);

        _prices.Renew();

        _prices.Of(Run("illustrious"))!.State.Should().Be(PriceState.NotReachable, "the older one was for blue");
    }

    [Fact]
    public void BackInTheWindow_WhatFailedIsAskedForAgain()
    {
        _civitai.Price = (run, _) => run.Base.Id == "illustrious" ? FakeCivitaiTraining.Priced(500) : new PriceAnswer(PriceState.NotReachable, Status: 429);
        Ask();
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500);
        _civitai.Forget();

        _prices.Renew();

        _civitai.Asked.Should().HaveCount(9).And.OnlyHaveUniqueItems();
        All().Should().OnlyContain(r => _prices.Of(r)!.State == PriceState.Priced);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOldPriceOfTheList_IsAskedForAnew(bool isBack)
    {
        Ask();
        Ask(kind: BuzzKind.Green);
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(900);
        _civitai.Forget();
        _clock.Advance(TimeSpan.FromSeconds(61));

        if (isBack) _prices.Renew();
        else Ask("pony", kind: BuzzKind.Green);

        _civitai.AskedFor.Should().HaveCount(9).And.OnlyHaveUniqueItems("each once, and not for ever");
        _prices.Of(Run("pony"))!.Buzz.Should().Be(900);
        _prices.Of(Run("flux1-dev"))!.Buzz.Should().Be(900);
        Ask("klein-9b");
        _prices.Of(Run("flux1-dev"))!.Buzz.Should().Be(900, "the older one was asked for with blue");
    }

    [Fact]
    public void AnOldPrice_IsNotTheHeadlineOfAnotherBase()
    {
        Ask();
        _clock.Advance(TimeSpan.FromSeconds(61));
        _civitai.IsHeld = true;

        Ask("pony");

        _prices.Of(Run("pony")).Should().BeNull("it may be another one by now");
    }

    [Fact]
    public void AnotherKey_BeginsAnew()
    {
        _civitai.Price = (_, _) => new PriceAnswer(PriceState.KeyRefused, Status: 401);
        Ask();
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(7);

        _prices.Forget();
        Ask();

        _prices.KeyProblem.Should().BeNull();
        _prices.Of(Run("illustrious"))!.Buzz.Should().Be(7);
    }

    [Fact]
    public void AnError_IsAnAnswerLikeAnyOther()
    {
        _civitai.Price = (run, _) => run.Base.Id == "pony" ? throw new InvalidOperationException("boom") : FakeCivitaiTraining.Priced(500);

        Ask();

        _prices.Of(Run("pony"))!.State.Should().Be(PriceState.Unreadable);
        _prices.Of(Run("flux1-dev"))!.State.Should().Be(PriceState.Priced);
    }

    [Fact]
    public void TryAgain_AsksForWhatIsMissing()
    {
        _civitai.Price = (run, _) => run.Base.Id == "pony" ? new PriceAnswer(PriceState.NotReachable) : FakeCivitaiTraining.Priced(500);
        Ask();
        _civitai.Forget();
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500);

        _prices.AskAgain();

        _civitai.AskedFor.Should().Equal("pony");
        _prices.Of(Run("pony"))!.Buzz.Should().Be(500);
    }

    [Fact]
    public void AfterTheWindowIsClosed_NothingIsSaidOrAsked()
    {
        _civitai.IsHeld = true;
        Ask();
        _prices.Dispose();
        var (before, asked) = (_changes, _civitai.Asked.Count);

        _civitai.Held.Should().OnlyContain(h => h.IsStopped);
        _civitai.AnswerOne("illustrious");
        Ask(steps: 3000);
        _prices.AskAgain();
        _prices.AskBalance();
        _clock.Advance(TimeSpan.FromSeconds(1));

        (_changes, _civitai.Asked.Count).Should().Be((before, asked));
    }

    // ---------- enough or not ----------

    [Fact]
    public void WithABalance_TheNumbersSayIt()
    {
        _civitai.Balance = () => new(600, 500, 499);
        _prices.AskBalance();
        Ask();

        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.Enough, 100));
        _prices.Look(BuzzKind.Green).Should().Be(new BuzzLook(BuzzEnough.Enough, 0));
        _prices.Look(BuzzKind.Yellow).Should().Be(new BuzzLook(BuzzEnough.TooLittle, 1));
        _civitai.Asked.Count(a => a.Kind != BuzzKind.Blue).Should().Be(0);
    }

    [Fact]
    public void CivitaisOwnNo_CountsMoreThanTheNumber()
    {
        // A key may have a limit of its own.
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: true);
        _prices.AskBalance();
        Ask();

        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));
        _prices.Look(BuzzKind.Green).Should().Be(new BuzzLook(BuzzEnough.Enough, 700), "nobody asked for this kind, and the number is enough");
    }

    // Review round 3: a key may not be allowed to spend it, and the number is no newer than that no.
    [Fact]
    public void CivitaisOwnNo_DoesNotWearOff()
    {
        _civitai.Price = (_, kind) => FakeCivitaiTraining.Priced(500, isTooLittle: kind == BuzzKind.Yellow);
        _prices.AskBalance();
        Ask(kind: BuzzKind.Yellow);
        _clock.Advance(TimeSpan.FromSeconds(61));

        Ask(kind: BuzzKind.Blue);

        _prices.Look(BuzzKind.Yellow).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));
    }

    [Fact]
    public void ANoThatIsOlderThanTheBalance_IsAskedForOnceMore_AndNotForEver()
    {
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: true);
        Ask();
        _civitai.Forget();

        _prices.AskBalance();

        _civitai.Asked.Should().Equal((Run("illustrious"), BuzzKind.Blue));
        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null), "a newer no counts again");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BackInTheWindow_ANoStaysUntilSomethingNewerIsKnown(bool hasPrice)
    {
        _civitai.Price = (_, _) => hasPrice ? FakeCivitaiTraining.Priced(500, isTooLittle: true) : new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402);
        _prices.AskBalance();
        Ask();
        _civitai.IsHeld = true;
        _civitai.HoldBalance();

        _prices.Renew();
        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));

        _civitai.AnswerBalance();
        _prices.Look(BuzzKind.Blue).Enough.Should().Be(BuzzEnough.Asking, "the number is newer than the no, and the new answer is on its way");

        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: false);
        _civitai.AnswerOne("illustrious");
        _prices.Look(BuzzKind.Blue).Enough.Should().Be(BuzzEnough.Enough);
    }

    [Fact]
    public void WithoutABalance_EachKindIsAsked()
    {
        _civitai.Balance = () => BuzzBalance.Unknown;
        _civitai.Price = (_, kind) => FakeCivitaiTraining.Priced(500, kind switch { BuzzKind.Blue => true, BuzzKind.Green => false, _ => null });
        _prices.AskBalance();
        Ask();

        _civitai.Asked.Where(a => a.Run.Base.Id == "illustrious").Select(a => a.Kind).Should().Equal(BuzzKind.Blue, BuzzKind.Green, BuzzKind.Yellow);
        _civitai.Asked.Should().HaveCount(11);
        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));
        _prices.Look(BuzzKind.Green).Should().Be(new BuzzLook(BuzzEnough.Enough, null));
        _prices.Look(BuzzKind.Yellow).Should().Be(new BuzzLook(BuzzEnough.NotTold, null));
    }

    [Fact]
    public void OneKindThatIsNotTold_IsAskedFor()
    {
        _civitai.Balance = () => new(600, null, 3500);
        Ask();
        _civitai.Forget();

        _prices.AskBalance();

        _civitai.Asked.Should().Equal((Run("illustrious"), BuzzKind.Green));
    }

    [Fact]
    public void WhileItIsAsked_NothingIsSaidOfIt()
    {
        _civitai.HoldBalance();
        _prices.AskBalance();
        Ask();

        _prices.Balance.Should().BeNull();
        _prices.Look(BuzzKind.Blue).Enough.Should().Be(BuzzEnough.Asking);

        _civitai.AnswerBalance();
        _prices.Look(BuzzKind.Blue).Enough.Should().Be(BuzzEnough.Enough);

        _civitai.IsHeld = true;
        Ask(steps: 3000);
        _prices.Look(BuzzKind.Blue).Enough.Should().Be(BuzzEnough.Asking, "there is no price for these numbers yet");
    }

    [Fact]
    public void WithoutAPrice_NothingIsSaid()
    {
        _civitai.Price = (_, _) => new PriceAnswer(PriceState.Refused, Said: "No.", Status: 400);
        _prices.AskBalance();
        Ask();

        _prices.Look(BuzzKind.Blue).Enough.Should().Be(BuzzEnough.NoPrice);
    }

    [Fact]
    public void TooLittleInPlaceOfAPrice_IsTooLittle()
    {
        _civitai.Price = (_, _) => new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402);
        _prices.AskBalance();
        Ask();

        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));
    }

    // Review round 2: the window said "Choose another kind", and not that green is enough.
    [Fact]
    public void WhenTheChosenKindIsRefused_TheOthersStillSayWhatTheyAre()
    {
        _civitai.Balance = () => BuzzBalance.Unknown;
        _civitai.Price = (_, kind) => kind switch
        {
            BuzzKind.Blue => new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402),
            BuzzKind.Green => FakeCivitaiTraining.Priced(500, isTooLittle: false),
            _ => FakeCivitaiTraining.Priced(500, isTooLittle: true),
        };
        _prices.AskBalance();
        Ask();

        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));
        _prices.Look(BuzzKind.Green).Should().Be(new BuzzLook(BuzzEnough.Enough, null));
        _prices.Look(BuzzKind.Yellow).Should().Be(new BuzzLook(BuzzEnough.TooLittle, null));
    }

    [Fact]
    public void AListWithoutPrices_IsAskedForWithTheOtherKind()
    {
        _civitai.Price = (_, kind) => kind == BuzzKind.Blue ? new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402) : FakeCivitaiTraining.Priced(500);
        Ask();
        _civitai.IsHeld = true;

        Ask(kind: BuzzKind.Green);

        All().Should().OnlyContain(r => _prices.Of(r) == null, "the no was to blue, and green is asked for");
        while (_civitai.Held.Count > 0) _civitai.AnswerOne(_civitai.Held[0].Run.Base.Id);
        All().Should().OnlyContain(r => _prices.Of(r)!.State == PriceState.Priced);
        _civitai.Asked.Should().HaveCount(18, "nine with blue, nine with green");
    }

    // Review round 1: yellow was looked at, blue chosen, yellow bought. "You have 5,000", and still "too little".
    [Fact]
    public void BuzzThatWasBoughtOfAnotherKind_IsSeenToo()
    {
        _civitai.Price = (_, kind) => FakeCivitaiTraining.Priced(500, isTooLittle: kind == BuzzKind.Yellow);
        _civitai.Balance = () => new(1000, 0, 0);
        _prices.AskBalance();
        Ask(kind: BuzzKind.Yellow);
        Ask(kind: BuzzKind.Blue);
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: false);
        _civitai.Balance = () => new(1000, 0, 5000);

        _prices.Renew();

        _prices.Look(BuzzKind.Yellow).Should().Be(new BuzzLook(BuzzEnough.Enough, 4500));
    }

    [Fact]
    public void BackFromTheBrowser_BuzzThatWasBoughtIsSeen()
    {
        _civitai.Price = (run, _) => FakeCivitaiTraining.Priced(500, isTooLittle: run.Base.Id == "illustrious");
        _civitai.Balance = () => new(0, 0, 0);
        _prices.AskBalance();
        Ask();
        _civitai.Forget();
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: false);
        _civitai.Balance = () => new(1000, 0, 0);

        _prices.Renew();

        _civitai.Asked.Should().Equal((Run("illustrious"), BuzzKind.Blue));
        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.Enough, 500));
    }

    // Review round 2: "You have 5,000", and the next model still said "too little".
    [Fact]
    public void BuzzThatWasBought_CountsForTheWholeList()
    {
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: true);
        _civitai.Balance = () => new(0, 0, 0);
        _prices.AskBalance();
        Ask();
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: false);
        _civitai.Balance = () => new(5000, 0, 0);

        _prices.Renew();
        Ask("pony");

        _prices.Look(BuzzKind.Blue).Should().Be(new BuzzLook(BuzzEnough.Enough, 4500));
    }

    [Fact]
    public void AKindThatIsOff_IsNotAskedFor()
    {
        _civitai.Balance = () => BuzzBalance.Unknown;
        _prices.AskBalance();

        _prices.Ask(Run("illustrious"), All(), BuzzKind.Blue, false, notFor: BuzzKind.Green);

        _civitai.Asked.Select(a => a.Kind).Distinct().Should().Equal(BuzzKind.Blue, BuzzKind.Yellow);
    }

    [Fact]
    public void BackFromTheBrowser_WhatIsOnItsWayIsAskedForAnew()
    {
        _civitai.IsHeld = true;
        _civitai.Price = (_, _) => FakeCivitaiTraining.Priced(500, isTooLittle: true);
        Ask();

        _prices.Renew();
        _civitai.Held.Select(h => h.IsStopped).Should().Equal(true, false, false, false);
        _civitai.AnswerOne("illustrious");

        _prices.Of(Run("illustrious")).Should().BeNull("that was asked for before he bought any");
        _civitai.Held.Should().ContainSingle(h => h.Run.Base.Id == "illustrious" && !h.IsStopped);
    }

    [Fact]
    public void ABalanceThatIsNotToldAnyMore_IsNotShownAnyMore()
    {
        _prices.AskBalance();
        Ask();
        _civitai.Balance = () => BuzzBalance.Unknown;

        _prices.Renew();

        _prices.Balance.Should().Be(BuzzBalance.Unknown);
        _prices.Look(BuzzKind.Green).Amount.Should().BeNull();
    }

    // ---------- the log ----------

    [Fact]
    public void TheLog_NamesNoBalanceAndNoneOfCivitaisWords()
    {
        _civitai.Balance = () => new(987654, 876543, 765432);
        _civitai.Price = (run, _) => run.Base.Id == "sd15" ? new PriceAnswer(PriceState.Refused, Said: "You have 987,654.", Status: 400) : FakeCivitaiTraining.Priced(500);
        _prices.AskBalance();
        Ask();
        Ask(steps: 3000);

        var warning = _log.Line("Civitai gave no price for 1 base model");
        warning.Detail.Should().Be("SD 1.5: refused (400)", "said once, and not for every number that is typed");
        string.Join('\n', _log.Log.Lines.Select(l => l.Message + l.Detail)).Should().NotContainAny("987", "876", "765");
        _log.NoMessageHolds("SD 1.5");
    }

    // Review round 3: three are asked at once, and come back in another order each time.
    [Fact]
    public void TheLog_WarnsOfNewsOnly()
    {
        IReadOnlyList<string> failing = ["illustrious", "pony", "sdxl"];
        _civitai.Price = (run, _) => failing.Contains(run.Base.Id) ? new PriceAnswer(PriceState.NotReachable, Status: 503) : FakeCivitaiTraining.Priced(500);
        int Warnings() => _log.Log.Lines.Count(l => l.Message.StartsWith("Civitai gave no price"));
        Ask();
        Warnings().Should().Be(1);

        _civitai.IsHeld = true;
        Ask(steps: 3000);
        foreach (var id in new[] { "sdxl", "pony", "illustrious" }) _civitai.AnswerOne(id);
        while (_civitai.Held.Count > 0) _civitai.AnswerOne(_civitai.Held[0].Run.Base.Id);
        _civitai.IsHeld = false;
        Warnings().Should().Be(1, "the same in another order is nothing new");

        failing = ["illustrious", "pony"];
        Ask(steps: 3100);
        Warnings().Should().Be(1, "fewer than before is none either");

        _prices.Ask(Run("flux1-dev", 7), [Run("flux1-dev", 7)], BuzzKind.Blue, false);
        Ask(steps: 3200);
        Warnings().Should().Be(1, "nobody had asked for the others meanwhile");

        failing = ["illustrious", "pony", "sdxl"];
        Ask(steps: 3300);
        Warnings().Should().Be(2, "that one had worked again");
    }

    [Fact]
    public void TheLog_CountsModelsAndNotAnswers()
    {
        _civitai.Balance = () => BuzzBalance.Unknown;
        _civitai.Price = (run, kind) => run.Base.Id != "illustrious" ? FakeCivitaiTraining.Priced(500)
            : kind == BuzzKind.Blue ? new PriceAnswer(PriceState.Refused, IsTooLittle: true, Status: 402) : new PriceAnswer(PriceState.Refused, Said: "No.", Status: 400);
        _prices.AskBalance();

        Ask();

        _log.Log.Lines.Where(l => l.Message.StartsWith("Civitai gave no price")).Select(l => (l.Message, l.Detail)).Distinct()
            .Should().Equal(("Civitai gave no price for 1 base model", "Illustrious: refused (402)"));
    }

    [Fact]
    public void AKindThatIsNotTaken_IsNoMissingPrice()
    {
        _civitai.Balance = () => BuzzBalance.Unknown;
        _civitai.Price = (_, kind) => kind == BuzzKind.Green ? new PriceAnswer(PriceState.Refused, Said: "No.", Status: 400) : FakeCivitaiTraining.Priced(500);
        _prices.AskBalance();

        Ask();

        _log.Log.Lines.Should().NotContain(l => l.Message.StartsWith("Civitai gave no price"));
    }
}
