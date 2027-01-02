using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Electron.Services.Console;

namespace DiffusionNexus.Studio.Electron.Services.Installs;

/// <summary>An AI-Toolkit that may be training is about to be ended.</summary>
/// <param name="Asker">Who has the button that was clicked.</param>
public sealed record EndingQuestion(InstallationRow Row, bool IsTraining, bool IsRestart, object Asker);

/// <summary>
/// "Stop" and "Restart" of the user's programs, for whoever has the buttons (#168, #170): an AI-Toolkit may be training, so it is asked first. One per window, so that the cards and the console know of
/// each other's question, and it is still asked when the console has been closed meanwhile. Used on the window's own thread alone.
/// </summary>
public sealed class ProgramEnding(IInstallations programs, ConsolePanelState panel)
{
    // Those that are being asked whether they train: a busy one takes up to ten seconds for it.
    private readonly HashSet<string> _asked = [];
    private readonly List<EndingQuestion> _questions = [];

    /// <summary><see cref="Question"/> or <see cref="IsAsking"/> changed.</summary>
    public event Action? Changed;

    /// <summary>It is over, whatever came of it: the button that was clicked is gone or was off meanwhile, so whoever has it gives the keyboard focus a place. By the id, and who asked.</summary>
    public event Action<string, object>? Ended;

    /// <summary>What the user is to answer now.</summary>
    public EndingQuestion? Question => _questions.FirstOrDefault();

    public bool IsAsking(string id) => _asked.Contains(id);

    public async Task EndAsync(InstallationRow row, bool isRestart, object asker)
    {
        ArgumentNullException.ThrowIfNull(row);
        var id = row.Installation.Id;
        if (IsAsking(id) || _questions.Any(q => q.Row.Installation.Id == id)) return;

        // One that is being updated, or installed, runs nothing.
        if (row is { IsInstalled: true, Installation.Kind: InstallationKind.AiToolkit, State: not ProgramState.Updating })
        {
            bool? trains;
            _asked.Add(id);
            try
            {
                Changed?.Invoke();
                trains = await programs.TrainsAsync(id);
            }
            finally
            {
                _asked.Remove(id);
            }

            // It may have ended while it was asked.
            var isGone = IsGone(id);
            if (trains is not false && !isGone) _questions.Add(new EndingQuestion(row, trains == true, isRestart, asker));
            Changed?.Invoke();
            if (trains is not false)
            {
                if (isGone) Ended?.Invoke(id, asker);
                return;
            }
        }

        await EndNowAsync(id, isRestart, asker);
    }

    /// <summary>A program that has ended by itself meanwhile needs no answer, and an answer would do nothing.</summary>
    public void DropWhatIsGone()
    {
        var gone = _questions.Where(q => IsGone(q.Row.Installation.Id)).ToList();
        if (gone.Count == 0) return;

        _questions.RemoveAll(gone.Contains);
        Changed?.Invoke();
        foreach (var question in gone) Ended?.Invoke(question.Row.Installation.Id, question.Asker);
    }

    private bool IsGone(string id) => !programs.Current.Rows.Any(r => r.Installation.Id == id && r.State is ProgramState.Starting or ProgramState.Running or ProgramState.Stopping);

    /// <summary>The answer to <see cref="Question"/>.</summary>
    public async Task AnswerAsync(bool isYes)
    {
        if (Question is not { } question) return;

        _questions.Remove(question);
        Changed?.Invoke();
        if (isYes) await EndNowAsync(question.Row.Installation.Id, question.IsRestart, question.Asker);
        else Ended?.Invoke(question.Row.Installation.Id, question.Asker);
    }

    private async Task EndNowAsync(string id, bool isRestart, object asker)
    {
        if (isRestart) panel.OpenProgram(id);
        await (isRestart ? programs.RestartAsync(id) : programs.StopAsync(id));
        Ended?.Invoke(id, asker);
    }
}
