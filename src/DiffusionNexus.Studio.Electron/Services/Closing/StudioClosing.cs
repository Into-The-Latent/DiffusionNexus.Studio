using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Engine;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Closing;

public enum ClosingStanding
{
    Installing,

    /// <summary>It has not begun: another one is installed before it.</summary>
    Waiting,

    /// <summary>It ended while the question was open, whatever came of it.</summary>
    Over
}

/// <summary>Something that would end with Studio.</summary>
/// <param name="Name">What the user calls it: a detail in the log, never in a message.</param>
/// <param name="EngineStep">Only of Studio's engine: the step it is at.</param>
public sealed record ClosingItem(string Id, string Name, ClosingStanding Standing, int? EngineStep = null);

/// <summary>What the user is asked.</summary>
/// <param name="IsRestart">Studio wants to restart for an update; else the window is to be closed.</param>
/// <param name="Press">Which closing of the window it is about. 0: none.</param>
public sealed record ClosingQuestion(bool IsRestart, int Press, IReadOnlyList<ClosingItem> Items)
{
    /// <summary>Nothing of it is under way any more.</summary>
    public bool IsOver => Items.All(i => i.Standing == ClosingStanding.Over);
}

/// <summary>
/// An installation ends with Studio, because its programs are Studio's. So Studio asks before its window closes, and before it restarts for an update, while a program or its own engine is being
/// installed (#191). One for the app, as its window is. Making it starts nothing.
/// </summary>
/// <remarks>
/// The window is told beforehand whether a closing has to wait (<see cref="IWindowDoor.Hold"/>), so one without an installation waits for nobody. Nothing in here may keep Studio from closing: whatever
/// does not get through to the window lets it close.
/// </remarks>
public sealed class StudioClosing
{
    internal const string EngineId = "engine";

    // The question comes under the mouse: the second click of a double-click is no answer.
    private static readonly TimeSpan TooSoon = TimeSpan.FromMilliseconds(400);

    private readonly IInstallations _programs;
    private readonly IEngine _engine;
    private readonly TimeProvider _clock;
    private readonly ILogger _log;
    private readonly FirstOfARow _notTold = new();

    // All of it under _gate. Nobody is called while it is held.
    private readonly Lock _gate = new();
    private IWindowDoor? _door;
    private ClosingQuestion? _question;
    private Action? _restart;
    private long _askedAt;
    private bool _isHeld, _wasEverHeld, _isClosing;
    private int _number, _press;

    public StudioClosing(IInstallations programs, IEngine engine, TimeProvider clock, ILogger<StudioClosing>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(programs);
        ArgumentNullException.ThrowIfNull(engine);
        (_programs, _engine, _clock, _log) = (programs, engine, clock, logger ?? NullLogger<StudioClosing>.Instance);
        programs.Changed += Follow;
        engine.Changed += Follow;
    }

    /// <summary>What the user is to answer now.</summary>
    public ClosingQuestion? Question
    {
        get { lock (_gate) return _question; }
    }

    /// <summary><see cref="Question"/> is another one. Raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>The main window is there.</summary>
    public void Watch(IWindowDoor door)
    {
        lock (_gate) _door = door;
        Follow();
    }

    /// <summary>The window is being closed, by whatever way. Comes also for a closing that was not held.</summary>
    public void Pressed()
    {
        List<ClosingItem> items;
        lock (_gate)
        {
            if (!_wasEverHeld || _isClosing) return;

            items = UnderWay();
            if (items.Count == 0) (_question, _restart, _isClosing) = (null, null, true);
            else
            {
                if (_question is not { IsRestart: false }) _askedAt = _clock.GetTimestamp();
                else items = Followed(_question.Items, items);
                (_question, _restart) = (new ClosingQuestion(false, ++_press, items), null);
            }
        }

        // It ended a moment ago, and the window had not heard of it.
        if (items.Count == 0) Tell(door => door.Answer(closes: true));
        else Say(items, "Studio's window is to be closed");
        Changed?.Invoke();
    }

    /// <summary>Restarts for an update, at once or when the user has agreed. Does nothing while they are asked about the closing of the window.</summary>
    public void Restart(Action restart)
    {
        ArgumentNullException.ThrowIfNull(restart);
        List<ClosingItem> items;
        lock (_gate)
        {
            // The window is being closed and waits for the answer to that: without one it would close, whatever is said to the restart.
            if (_question is { IsRestart: false }) return;

            items = UnderWay();
            if (items.Count > 0) (_question, _restart, _askedAt) = (new ClosingQuestion(true, 0, items), restart, _clock.GetTimestamp());
        }

        if (items.Count == 0)
        {
            RestartNow(restart);
            return;
        }

        Say(items, "Studio is to restart for an update");
        Changed?.Invoke();
    }

    /// <summary>The page has the question on the screen.</summary>
    public void Shown(int press)
    {
        lock (_gate)
        {
            if (press == 0 || _question?.Press != press) return;
        }

        Tell(door => door.Shown());
    }

    public void GoOn()
    {
        ClosingQuestion question;
        lock (_gate)
        {
            if (_question is null) return;

            (question, _question, _restart) = (_question, null, null);
        }

        if (!question.IsRestart) Tell(door => door.Answer(closes: false));
        _log.Info(question.IsOver ? "Studio stays open." : $"Studio stays open, and {Those(question.Items)} on.");
        Changed?.Invoke();

        static string Those(IReadOnlyList<ClosingItem> items) => Left(items) == 1 ? "the installation goes" : "the installations go";
    }

    /// <summary>The red button: closes the window, or restarts for the update.</summary>
    public void CloseAllTheSame()
    {
        ClosingQuestion question;
        Action? restart;
        lock (_gate)
        {
            if (_question is null || _clock.GetElapsedTime(_askedAt) < TooSoon) return;

            (question, restart, _question, _restart) = (_question, _restart, null, null);

            // Not for an update: when its setup program cannot be started, Studio goes on.
            _isClosing = !question.IsRestart;
        }

        var does = question.IsRestart ? "restarts" : "closes";
        _log.Info(question.IsOver ? $"Studio {does}." : $"Studio {does}, and {(Left(question.Items) == 1 ? "the installation ends" : "the installations end")} with it.");
        if (restart is not null) RestartNow(restart);
        else Tell(door => door.Close());
        Changed?.Invoke();
    }

    private void RestartNow(Action restart)
    {
        try
        {
            restart();
        }
        catch (Exception ex)
        {
            _log.Error("Studio could not restart for its update.", ex);
        }
    }

    // From any thread, during a download several times a second.
    private void Follow()
    {
        bool isNews, isHeld;
        var (isToTell, number) = (false, 0);
        lock (_gate)
        {
            var now = UnderWay();
            isHeld = now.Count > 0;
            if (_door is not null && !_isClosing && isHeld != _isHeld) (isToTell, _isHeld, number) = (true, isHeld, ++_number);
            _wasEverHeld |= _isHeld;

            var items = _question is null ? null : Followed(_question.Items, now);
            isNews = items is not null && !items.SequenceEqual(_question!.Items);
            if (isNews) _question = _question! with { Items = items! };
        }

        // Not told: the next change tries it again. Until then the window closes without a question.
        if (isToTell && !Tell(door => door.Hold(isHeld, number)))
            lock (_gate)
                if (number == _number) _isHeld = !isHeld;

        if (isNews) Changed?.Invoke();
    }

    // Reads two values that are always there: no lock of anybody else's.
    private List<ClosingItem> UnderWay()
    {
        // Not one the user is stopping already, and not one another Studio is at work on: its row says so.
        var items = _programs.Current.Rows
            .Where(r => r is { Installing: not null, Said: null, State: ProgramState.Installing or ProgramState.Waiting })
            .Select(r => new ClosingItem(r.Installation.Id, r.Installation.Name, r.State == ProgramState.Waiting ? ClosingStanding.Waiting : ClosingStanding.Installing)).ToList();
        if (_engine.Current is { Stage: EngineStage.Installing, Install: { IsStopping: false } install })
            items.Add(new ClosingItem(EngineId, ClosingWords.Engine, install.WaitsFor is null ? ClosingStanding.Installing : ClosingStanding.Waiting, install.Step));
        return items;
    }

    // A row that is there stays, so that nothing moves under the mouse.
    private static List<ClosingItem> Followed(IReadOnlyList<ClosingItem> before, List<ClosingItem> now) =>
        [.. before.Select(b => now.FirstOrDefault(n => n.Id == b.Id) ?? b with { Standing = ClosingStanding.Over }), .. now.Where(n => before.All(b => b.Id != n.Id))];

    private static int Left(IReadOnlyList<ClosingItem> items) => items.Count(i => i.Standing != ClosingStanding.Over);

    // Not "Studio asks": the window tells of its closing also when an update ends Studio, and nobody is asked then.
    private void Say(IReadOnlyList<ClosingItem> items, string what)
    {
        var left = Left(items);
        _log.Info($"{what}, and {LogText.Count(left, "installation is", "installations are")} not finished.", LogText.List(items.Select(i => i.Name)));
    }

    private bool Tell(Action<IWindowDoor> what)
    {
        IWindowDoor? door;
        lock (_gate) door = _door;
        try
        {
            if (door is not null) what(door);
            _notTold.Worked();
            return true;
        }
        catch (Exception ex)
        {
            // Electron's side closes the window then: it has lost Studio as well.
            if (_notTold.Failed()) _log.Warning("Studio's window could not be told about its closing.", exception: ex);
            return false;
        }
    }
}
