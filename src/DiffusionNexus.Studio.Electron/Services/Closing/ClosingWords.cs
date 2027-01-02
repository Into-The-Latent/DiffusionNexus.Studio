namespace DiffusionNexus.Studio.Electron.Services.Closing;

/// <summary>What the question before Studio closes says (#191). The names are shown in both content modes, as on the cards.</summary>
internal static class ClosingWords
{
    public const string Engine = "Studio's engine";

    public static string Title(ClosingQuestion question) => question.IsRestart ? "Restart Studio?" : "Close Studio?";

    public static string Lead(ClosingQuestion question) => question.IsOver ? "This was being installed until a moment ago:" : "This is being installed right now:";

    public static string Of(ClosingStanding standing) => standing switch
    {
        ClosingStanding.Installing => "is being installed",
        ClosingStanding.Waiting => "waits for its turn",
        _ => "is over"
    };

    public static string Hint(ClosingItem item) => item.Standing switch
    {
        ClosingStanding.Installing => "Studio is at work on it. It stops when Studio closes.",
        ClosingStanding.Waiting => "Studio installs one after the other, and another one is before it. It has not begun, and will not when Studio closes.",
        _ => $"Its installation has ended in the meantime. {(item.EngineStep is null ? "Its card" : "Its own page, “Engine”,")} says what came of it."
    };

    /// <summary>What is lost, and what is not.</summary>
    public static string Consequence(ClosingQuestion question)
    {
        if (question.IsOver) return "It has ended in the meantime, so nothing is lost any more.";

        var left = question.Items.Where(i => i.Standing != ClosingStanding.Over).ToList();
        var engine = left.FirstOrDefault(i => i.EngineStep is not null);

        // Its last two steps do not begin anew (RetryPlan).
        var isNearlyDone = engine is { Standing: ClosingStanding.Installing, EngineStep: 6 or 7 };
        var says = new List<string>();
        if (!isNearlyDone || left.Count > 1)
            says.Add($"An installation ends when Studio {(question.IsRestart ? "restarts. You can try it again afterwards" : "closes. You can try it again the next time")}, but it begins anew.");
        if (isNearlyDone)
            says.Add(engine!.EngineStep == 6
                ? $"{Engine} is only getting its model: that goes on by itself the next time Studio starts."
                : $"{Engine} is only being tried out: you can have that done again the next time.");
        return string.Join(" ", says);
    }

    public static string Stay(ClosingQuestion question) => question.IsOver ? "Stay in Studio" : "Go on installing";

    public static string StayHint(ClosingQuestion question) => question.IsOver ? "Studio stays open." : "Studio stays open, and everything goes on as it is.";

    public static string Leave(ClosingQuestion question) => question.IsRestart ? "Restart Studio" : "Close Studio";

    public static string LeaveHint(ClosingQuestion question) => (question.IsRestart, question.IsOver) switch
    {
        (true, true) => "Restarts Studio and installs its update.",
        (true, false) => "Restarts Studio and installs its update. What is being installed stops with it.",
        (false, true) => "Closes Studio.",
        _ => "Closes Studio. What is being installed stops with it."
    };
}
