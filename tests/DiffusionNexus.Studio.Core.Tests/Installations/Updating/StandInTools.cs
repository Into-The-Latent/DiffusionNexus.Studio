using System.Diagnostics;
using System.Text;
using DiffusionNexus.Studio.Core.Installations.Updating;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>Git is the real one. Python, pip and uv are stand-ins: they do what the test says, and nothing else.</summary>
internal sealed class StandInTools : IUpdateTools
{
    /// <summary>What a stand-in answers to these arguments; null: it was glad to.</summary>
    public Func<string, string, ToolAnswer?> Answers { get; set; } = (_, _) => null;

    /// <summary>Right after the real git has ended, with its arguments.</summary>
    public Action<string> After { get; set; } = _ => { };

    /// <summary>Git has nothing new to say, and says it at once: for what is about the packages alone.</summary>
    public bool HasNoNews { get; init; }

    public List<ToolCall> Calls { get; } = [];

    /// <summary>Those of Python, pip and uv, as one line each: "python -m pip check".</summary>
    public IEnumerable<string> Packages => Calls.Where(c => c.Program != "git").Select(Line);

    public List<string> Steps { get; } = [];

    public List<string> Told { get; } = [];

    public static string Line(ToolCall call) => $"{Path.GetFileNameWithoutExtension(call.Program)} {string.Join(' ', call.Arguments)}";

    public static ToolAnswer Bad(string error) => new(1, "", error);

    public Task<ToolAnswer> AskAsync(ToolCall call, CancellationToken cancellationToken) => AnswerAsync(call, cancellationToken);

    public Task<ToolAnswer> RunAsync(ToolCall call, CancellationToken cancellationToken) => AnswerAsync(call, cancellationToken);

    public void Step(string words) => Steps.Add(words);

    public void Tell(string text) => Told.Add(text);

    private async Task<ToolAnswer> AnswerAsync(ToolCall call, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add(call);
        var arguments = string.Join(' ', call.Arguments);
        if (Answers(call.Program, arguments) is { } said) return said;

        // Nobody has one unless the test says so.
        if (call.Program != "git") return call.Program == "uv" ? ToolAnswer.Missing : new ToolAnswer(0, "", "");

        if (HasNoNews) return new ToolAnswer(0, arguments.Contains("symbolic-ref") ? "main\n" : arguments.Contains("rev-list") ? "0\n" : "1111111\n", "");

        var start = new ProcessStartInfo("git") { WorkingDirectory = call.Folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var argument in call.Arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in MadeRepository.Own) start.Environment[name] = value;
        foreach (var (name, value) in call.Variables)
        {
            if (value is null) start.Environment.Remove(name);
            else start.Environment[name] = value;
        }

        using var git = Process.Start(start)!;
        var (output, error) = (git.StandardOutput.ReadToEndAsync(cancellationToken), git.StandardError.ReadToEndAsync(cancellationToken));
        await git.WaitForExitAsync(cancellationToken);
        var answer = new ToolAnswer(git.ExitCode, await output, await error);
        After(arguments);
        return answer;
    }
}
