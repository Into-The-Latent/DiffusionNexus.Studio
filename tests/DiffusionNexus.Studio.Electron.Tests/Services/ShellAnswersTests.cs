using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>
/// The page says that the question before Studio closes is on the screen (#191, <c>dnShell.answers</c>), and from then on nothing closes the window by itself. So it has to be true: a video in full
/// screen lies above every dialog.
/// </summary>
public class ShellAnswersTests
{
    [Theory]
    [InlineData("plain", "focus in the dialog", "answered")]
    [InlineData("film", "focus in the dialog", "left full screen", "focus in the dialog", "answered")]
    [InlineData("stuck", "focus in the dialog", "error: not now")]
    public async Task The_question_can_be_seen_before_the_page_answers(string page, params string[] did) =>
        (await NodeScript.RunAsync<string[]>(Path.Combine("Shell", "run-answers.js"), AppContext.BaseDirectory, Path.Combine(StartUpScreenTests.FindProjectFolder(), "wwwroot", "shell.js"), page))
            .Should().Equal(did);
}
