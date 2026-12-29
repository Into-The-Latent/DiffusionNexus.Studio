using Bunit;
using DiffusionNexus.Studio.Electron.Components.Shared;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Shared;

/// <summary>Studio's one modal frame, the pop-up menu and the short notice.</summary>
public class DialogTests : BunitContext
{
    public DialogTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private int _confirmed;
    private int _cancelled;

    private IRenderedComponent<Dialog> RenderDialog(Action<ComponentParameterCollectionBuilder<Dialog>>? more = null) =>
        Render<Dialog>(p =>
        {
            p.Add(d => d.Title, "New dataset").Add(d => d.ConfirmLabel, "Create").AddChildContent("<p>content</p>")
                .Add(d => d.OnConfirm, () => { _confirmed++; }).Add(d => d.OnCancel, () => { _cancelled++; });
            more?.Invoke(p);
        });

    [Fact]
    public void ShowsItsParts_AndAnswers()
    {
        var cut = RenderDialog(p => p.Add(d => d.Summary, "3 pictures"));

        cut.Find("[role=dialog]").GetAttribute("aria-modal").Should().Be("true");
        cut.Find("h3").TextContent.Should().Be("New dataset");
        cut.Find(".dlg-sum").TextContent.Should().Be("3 pictures");
        cut.Find(".dlg-go").Click();
        cut.Find(".dlg-cancel").Click();

        (_confirmed, _cancelled).Should().Be((1, 1));
        JSInterop.VerifyInvoke("dnShell.openDialog");
    }

    [Fact]
    public void Escape_Cancels()
    {
        RenderDialog().Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        _cancelled.Should().Be(1);
    }

    [Fact]
    public void Disabled_CannotBeConfirmed() =>
        RenderDialog(p => p.Add(d => d.ConfirmDisabled, true)).Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();

    // A second click while the first is still at work would make a second dataset, or delete twice.
    [Fact]
    public void ASecondClick_WhileTheFirstIsAtWork_DoesNothing()
    {
        var gate = new TaskCompletionSource();
        var started = 0;
        var cut = Render<Dialog>(p => p.Add(d => d.Title, "x").Add(d => d.ConfirmLabel, "Create").Add(d => d.OnCancel, () => { })
            .Add(d => d.OnConfirm, async () => { started++; await gate.Task; }));

        cut.Find(".dlg-go").Click();
        cut.Find(".dlg-go").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".dlg-go").Click();
        started.Should().Be(1);

        gate.SetResult();
        cut.WaitForAssertion(() => cut.Find(".dlg-go").HasAttribute("disabled").Should().BeFalse());
    }

    [Fact]
    public void Busy_SaysWhatItDoes_AndCanStillBeCancelled()
    {
        var cut = RenderDialog(p => p.Add(d => d.Busy, "12 of 160"));

        cut.Find(".dlg-busy").TextContent.Should().Be("12 of 160");
        cut.FindAll(".dlg-go").Should().BeEmpty();
        cut.Find(".dlg-cancel").Click();
        _cancelled.Should().Be(1);
    }

    // Review round 2 of #73: the confirm button goes when the dialog gets busy, and the focus with it. Outside the dialog,
    // Esc and Tab do not reach it.
    [Fact]
    public void GoingBusy_KeepsTheFocusInside_Once()
    {
        var cut = RenderDialog();
        JSInterop.VerifyNotInvoke("dnShell.keepDialogFocus");

        cut.Render(p => p.Add(d => d.Busy, "0 of 160"));
        cut.Render(p => p.Add(d => d.Busy, "12 of 160"));

        JSInterop.VerifyInvoke("dnShell.keepDialogFocus", 1);

        // Busy a second time: the button came back in between, and goes again.
        cut.Render(p => p.Add(d => d.Busy, null));
        cut.Render(p => p.Add(d => d.Busy, "0 of 160"));

        JSInterop.VerifyInvoke("dnShell.keepDialogFocus", 2);
    }

    [Fact]
    public void NeverBusy_LeavesTheFocusAlone()
    {
        var cut = RenderDialog();

        cut.Render(p => p.Add(d => d.Summary, "3 pictures"));

        JSInterop.VerifyNotInvoke("dnShell.keepDialogFocus");
    }

    // openDialog gave it the focus.
    [Fact]
    public void BusyFromTheStart_LeavesTheFocusAlone()
    {
        var cut = RenderDialog(p => p.Add(d => d.Busy, "0 of 160"));

        cut.Render(p => p.Add(d => d.Busy, "12 of 160"));

        JSInterop.VerifyNotInvoke("dnShell.keepDialogFocus");
    }

    [Fact]
    public async Task Disposed_GivesTheFocusBack()
    {
        RenderDialog();

        await DisposeComponentsAsync();

        JSInterop.VerifyInvoke("dnShell.closeDialog");
    }

    [Fact]
    public void PopMenu_OpensAtThePointer_AndRunsOneEntry()
    {
        var ran = "";
        var cut = Render<PopMenu>();
        cut.Markup.Should().BeEmpty();

        cut.InvokeAsync(() => cut.Instance.Open(new MouseEventArgs { ClientX = 40, ClientY = 50 },
            new PopMenuItem("Open folder", () => { ran = "open"; return Task.CompletedTask; }),
            new PopMenuItem("Delete…", () => { ran = "delete"; return Task.CompletedTask; }, Danger: true)));

        cut.FindAll("[role=menuitem]").Select(i => i.TextContent.Trim()).Should().Equal("Open folder", "Delete…");
        cut.Find("[role=menu]").GetAttribute("style").Should().Contain("40px").And.Contain("50px");
        cut.FindAll("[role=menuitem]")[1].Click();
        ran.Should().Be("delete");
        cut.Markup.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PopMenu_ClosesWithoutRunning(bool byKey)
    {
        var cut = Render<PopMenu>();
        cut.InvokeAsync(() => cut.Instance.Open(new MouseEventArgs(), new PopMenuItem("x", () => throw new InvalidOperationException())));

        if (byKey) cut.Find("[role=menu]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        else cut.Find(".pop-backdrop").Click();

        cut.Markup.Should().BeEmpty();
    }

    [Fact]
    public async Task Toast_GoesAwayByItself_AndAFreshOneStaysItsFullTime()
    {
        var cut = Render<Toast>(p => p.Add(t => t.Duration, TimeSpan.FromMilliseconds(150)));

        // In one go on the renderer's thread, where the notice also goes away: a slow PC could look after its 150 ms.
        await cut.InvokeAsync(() =>
        {
            cut.Instance.Show("first");
            cut.Instance.Show("second");
            cut.Find("[role=status]").TextContent.Should().Be("second");
        });
        cut.WaitForAssertion(() => cut.FindAll(".toast").Should().BeEmpty(), PatientWaits.Guard);
    }
}
