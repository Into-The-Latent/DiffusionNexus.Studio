using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using FluentAssertions;
using Xunit;
using Item = DiffusionNexus.Studio.Electron.Tests.Services.Viewer.ViewerSessionTests.Item;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Viewer;

/// <summary>Grid and viewer follow each other; dock, undock and close go through one link per grid.</summary>
public class ViewerLinkTests
{
    internal sealed class FakeWindows : IViewerWindowHost
    {
        public List<string> Calls { get; } = [];
        public bool IsAvailable => true;

        /// <summary>Set it to keep OpenAsync waiting, as a real window takes a moment to open.</summary>
        public TaskCompletionSource? Opening { get; set; }

        public Task OpenAsync(ViewerSession session)
        {
            Calls.Add("open");
            return Opening?.Task ?? Task.CompletedTask;
        }

        public Task CloseAsync(ViewerSession session)
        {
            Calls.Add("close");
            return Task.CompletedTask;
        }
    }

    private static readonly Item A = new("a"), B = new("b"), C = new("c"), D = new("d");
    private readonly SelectionModel<Item> _selection = new();
    private readonly ViewerSessions _sessions = new();
    private readonly DockedViewerHost _docked = new();
    private readonly FakeWindows _windows = new();
    private readonly Queue<Func<Task>> _queued = new();
    private bool _queue;
    private int _dispatched;

    public ViewerLinkTests() => _selection.SetItems([A, B, C, D]);

    // Runs the work at once, or (for the dispatcher test) keeps it until RunQueued.
    private Task Dispatch(Func<Task> work)
    {
        _dispatched++;
        if (_queue)
        {
            _queued.Enqueue(work);
            return Task.CompletedTask;
        }

        return work();
    }

    private async Task RunQueued()
    {
        while (_queued.Count > 0) await _queued.Dequeue()();
    }

    // Review round 2 of #74: only the opener knows whether SFW mode is why its list is empty.
    [Fact]
    public void An_emptied_list_says_what_the_opener_says_and_nothing_without_one()
    {
        var link = Link();
        link.Open(A);
        _selection.SetItems([]);
        link.Session!.EmptyText.Should().BeNull("the viewer has a sentence of its own");
        link.Dispose();

        _selection.SetItems([A, B]);
        var telling = new ViewerLink<Item>(_selection, _sessions, _docked, _windows, [], Dispatch, whyEmpty: () => "They went.");
        telling.Open(A);
        telling.Session!.EmptyText.Should().BeNull();
        _selection.SetItems([]);
        telling.Session.EmptyText.Should().Be("They went.");
        _selection.SetItems([A]);
        telling.Session.EmptyText.Should().BeNull();
    }

    private ViewerLink<Item> Link() => new(_selection, _sessions, _docked, _windows, Destinations.SendTo, Dispatch);

    [Fact]
    public void Open_shows_the_item_docked_and_selects_it()
    {
        var link = Link();

        link.Open(C);

        link.Session!.Current.Should().BeSameAs(C);
        _docked.Session.Should().BeSameAs(link.Session);
        _selection.SelectedInOrder.Should().Equal(C);
    }

    private sealed class Markable : IViewerItem, INsfwMarkItem, IFavoriteItem, IBlurredItem
    {
        public bool IsBlurred => true;
        public string Key => "m.png";
        public string Title => Key;
        public double AspectRatio => 1;
        public ViewerPicture Picture { get; } = new(null, 1);
        public DiffusionNexus.Studio.Core.Gallery.GalleryVerdict Verdict { get; } = new(false, DiffusionNexus.Studio.Core.Gallery.GalleryVerdictSource.NotChecked, null);
        public string? WhyNotKnown => null;
        public bool Favorite => false;
    }

    // Review round 1 of #75. The item is the one the click was made on: in SFW mode a mark moves the viewer on at once.
    [Fact]
    public void A_mark_reaches_the_page_for_the_picture_it_was_asked_for_and_never_after_the_viewer_closed()
    {
        Markable first = new(), second = new();
        var selection = new SelectionModel<IViewerItem>();
        selection.SetItems([first, second, A]);
        var link = new ViewerLink<IViewerItem>(selection, _sessions, _docked, _windows, [], Dispatch);
        var asked = new List<(IViewerItem, bool?)>();
        link.MarkRequested += (item, isNsfw) => asked.Add((item, isNsfw));
        link.Open(second);
        var session = link.Session!;

        session.RequestMark(first, true);
        session.RequestMark(second, null);
        session.RequestMark(A, true);
        asked.Should().Equal((first, (bool?)true), (second, (bool?)null));

        // The session itself is silent: an undocked viewer may ask before the page has heard that it was closed.
        session.MarkRequested += (item, isNsfw) => asked.Add((item, isNsfw));
        session.Close();
        session.RequestMark(first, false);
        asked.Should().HaveCount(2);
    }

    [Fact]
    public void A_star_reaches_the_page_for_the_picture_it_was_asked_for_and_never_after_the_viewer_closed()
    {
        Markable first = new(), second = new();
        var selection = new SelectionModel<IViewerItem>();
        selection.SetItems([first, second, A]);
        var link = new ViewerLink<IViewerItem>(selection, _sessions, _docked, _windows, [], Dispatch);
        var asked = new List<(IViewerItem, bool)>();
        link.FavoriteRequested += (item, favorite) => asked.Add((item, favorite));
        link.Open(second);
        var session = link.Session!;

        session.RequestFavorite(first, true);
        session.RequestFavorite(second, false);
        session.RequestFavorite(A, true);
        asked.Should().Equal((first, true), (second, false));

        session.FavoriteRequested += (item, favorite) => asked.Add((item, favorite));
        session.Close();
        session.RequestFavorite(first, true);
        asked.Should().HaveCount(2);
    }

    [Fact]
    public void Show_picture_reaches_the_page_for_the_picture_it_was_asked_for_and_never_after_the_viewer_closed()
    {
        Markable first = new(), second = new();
        var selection = new SelectionModel<IViewerItem>();
        selection.SetItems([first, second, A]);
        var link = new ViewerLink<IViewerItem>(selection, _sessions, _docked, _windows, [], Dispatch);
        var asked = new List<IViewerItem>();
        link.UnblurRequested += asked.Add;
        link.Open(second);
        var session = link.Session!;

        session.RequestUnblur(first);
        session.RequestUnblur(second);
        session.RequestUnblur(A);
        asked.Should().Equal(first, second);

        session.Close();
        session.RequestUnblur(first);
        asked.Should().HaveCount(2);
    }

    [Fact]
    public void Next_in_the_viewer_selects_the_next_tile()
    {
        var link = Link();
        link.Open(B);

        link.Session!.Next();

        _selection.SelectedInOrder.Should().Equal(C);
    }

    [Fact]
    public void Grid_click_while_open_shows_that_picture()
    {
        var link = Link();
        link.Open(A);

        _selection.Click(D);

        link.Session!.Current.Should().BeSameAs(D);
    }

    [Fact]
    public void Several_selected_keep_the_viewer_where_it_is()
    {
        var link = Link();
        link.Open(A);

        _selection.CtrlClick(C);

        link.Session!.Current.Should().BeSameAs(A);
        _selection.Count.Should().Be(2);
    }

    [Fact]
    public void Hidden_items_follow_into_the_viewer()
    {
        var link = Link();
        link.Open(B);

        _selection.SetItems([A, C, D]);

        link.Session!.Current.Should().BeSameAs(C);
        link.Session.HiddenNote.Should().Be("b is hidden by SFW mode");
        _selection.SelectedInOrder.Should().Equal(C);
    }

    [Fact]
    public void Undock_opens_a_window_and_frees_the_main_window()
    {
        var link = Link();
        link.Open(A);
        var session = link.Session!;

        session.RequestUndock();

        _windows.Calls.Should().Equal("open");
        _docked.Session.Should().BeNull();
        session.IsClosed.Should().BeFalse();
        session.Placement.Should().Be(ViewerPlacement.Undocked);
    }

    [Fact]
    public void Dock_closes_the_window_and_reopens_docked()
    {
        var link = Link();
        link.Open(A);
        var session = link.Session!;
        session.RequestUndock();

        session.RequestDock();

        _windows.Calls.Should().Equal("open", "close");
        _docked.Session.Should().BeSameAs(session);
        session.Placement.Should().Be(ViewerPlacement.Docked);
    }

    [Fact]
    public void Window_close_ends_the_session_and_the_grid_stays_usable()
    {
        var link = Link();
        link.Open(A);
        link.Session!.RequestUndock();

        // The window's own ✕: the window host ends the session.
        link.Session!.Close();
        var act = () => _selection.Click(C);

        act.Should().NotThrow();
        link.Session.Should().BeNull();
        _selection.SelectedInOrder.Should().Equal(C);
    }

    [Fact]
    public async Task Viewer_moves_go_through_the_dispatcher()
    {
        var link = Link();
        link.Open(A);
        _queue = true;
        var before = _dispatched;

        link.Session!.Next();

        _dispatched.Should().BeGreaterThan(before);
        _selection.SelectedInOrder.Should().Equal(A);

        await RunQueued();
        _selection.SelectedInOrder.Should().Equal(B);
    }

    [Fact]
    public void Send_and_edit_requests_reach_the_page()
    {
        var link = Link();
        (Destination, Item)? sent = null;
        Item? edited = null;
        link.SendRequested += (d, i) => sent = (d, i);
        link.Edited += i => edited = i;
        link.Open(B);

        link.Session!.RequestSend(Destinations.Comparer, link.Session.Current!);
        link.Session.NotifyEdited(B);

        sent.Should().Be((Destinations.Comparer, B));
        edited.Should().BeSameAs(B);
    }

    [Fact]
    public void Dispose_closes_the_session()
    {
        var link = Link();
        link.Open(A);
        var session = link.Session!;

        link.Dispose();

        session.IsClosed.Should().BeTrue();
        _docked.Session.Should().BeNull();
    }

    [Fact]
    public void Opening_twice_reuses_the_session()
    {
        var link = Link();
        link.Open(A);
        var first = link.Session;

        link.Open(D);

        link.Session.Should().BeSameAs(first);
        first!.Current.Should().BeSameAs(D);
    }

    // Review round 1 of #14: a session closed by its window, before the page heard of it, is not reused.
    [Fact]
    public void Open_after_a_close_not_yet_dispatched_opens_a_new_viewer()
    {
        var link = Link();
        link.Open(A);
        var first = link.Session!;
        _queue = true;
        first.Close();

        _queue = false;
        link.Open(C);

        link.Session.Should().NotBeSameAs(first);
        link.Session!.IsClosed.Should().BeFalse();
        link.Session.Current.Should().BeSameAs(C);
    }

    [Fact]
    public void Docking_a_closed_session_shows_nothing()
    {
        var link = Link();
        link.Open(A);
        var session = link.Session!;
        session.RequestUndock();
        _queue = true;

        session.RequestDock();
        session.Close();
        _queue = false;
        while (_queued.Count > 0) _queued.Dequeue()();

        _docked.Session.Should().BeNull();
    }

    [Fact]
    public void Closing_leaves_the_last_picture_selected()
    {
        var link = Link();
        link.Open(B);
        _selection.CtrlClick(D);

        link.Session!.Close();

        _selection.SelectedInOrder.Should().Equal(B);
    }

    [Fact]
    public async Task Errors_in_dispatched_work_reach_the_page()
    {
        var errors = new List<Exception>();
        var link = new ViewerLink<Item>(_selection, _sessions, _docked, _windows, Destinations.SendTo, Dispatch, ex =>
        {
            errors.Add(ex);
            return Task.CompletedTask;
        });
        link.SendRequested += (_, _) => throw new InvalidOperationException("page failed");
        link.Open(A);

        link.Session!.RequestSend(Destinations.Comparer, link.Session.Current!);
        await Task.Yield();

        errors.Should().ContainSingle().Which.Message.Should().Be("page failed");
    }

    // Review round 2 of #14: the old session's queued close must not unhook the viewer opened after it.
    [Fact]
    public async Task A_stale_close_leaves_the_new_viewer_linked()
    {
        var link = Link();
        link.Open(A);
        var first = link.Session!;
        _queue = true;
        first.Close();
        _queue = false;
        link.Open(C);
        var second = link.Session!;

        await RunQueued();

        link.Session.Should().BeSameAs(second);
        second.RequestUndock();
        _windows.Calls.Should().Equal("open");
        link.Dispose();
        _docked.Session.Should().BeNull();
    }

    [Fact]
    public async Task Undock_clicked_twice_opens_one_window()
    {
        var link = Link();
        link.Open(A);
        var session = link.Session!;
        _windows.Opening = new TaskCompletionSource();

        session.RequestUndock();
        session.RequestUndock();
        _windows.Opening.SetResult();
        await Task.Yield();

        _windows.Calls.Should().Equal("open");
        session.Placement.Should().Be(ViewerPlacement.Undocked);
        _docked.Session.Should().BeNull();
    }

    [Fact]
    public void A_hidden_picture_with_two_selected_still_says_why()
    {
        var link = Link();
        link.Open(B);
        _selection.CtrlClick(D);

        _selection.SetItems([A, C, D]);

        link.Session!.HiddenNote.Should().Be("b is hidden by SFW mode");
        link.Session.Current.Should().BeSameAs(C);
        _selection.SelectedInOrder.Should().Equal(C);
    }

    // Review round 3 of #14: only the viewer's own picture leaving the list holds back a grid pick.
    [Fact]
    public void A_single_pick_left_by_a_list_change_shows_in_the_viewer()
    {
        var link = Link();
        link.Open(A);
        _selection.CtrlClick(C);
        _selection.CtrlClick(D);
        _selection.CtrlClick(A);

        _selection.SetItems([A, B, C]);

        link.Session!.Current.Should().BeSameAs(C);
        link.Session.HiddenNote.Should().BeNull();
        _selection.SelectedInOrder.Should().Equal(C);
    }

    [Fact]
    public void A_viewer_change_without_a_new_picture_keeps_a_multi_selection()
    {
        var link = Link();
        link.Open(A);
        _selection.CtrlClick(C);

        link.Session!.NotifyEdited(A);
        _selection.SetItems([A, B, C]);

        _selection.SelectedInOrder.Should().Equal(A, C);
        link.Session.Current.Should().BeSameAs(A);
    }

    [Fact]
    public void An_old_viewer_still_opening_its_window_does_not_block_a_new_one()
    {
        var link = Link();
        link.Open(A);
        var first = link.Session!;
        _windows.Opening = new TaskCompletionSource();
        first.RequestUndock();
        first.Close();
        link.Open(C);
        var second = link.Session!;
        _windows.Opening = null;

        second.RequestUndock();

        _windows.Calls.Should().Equal("open", "open");
        second.Placement.Should().Be(ViewerPlacement.Undocked);
    }

    [Fact]
    public async Task A_failed_undock_stays_docked_and_says_so()
    {
        var errors = new List<Exception>();
        var link = new ViewerLink<Item>(_selection, _sessions, _docked, new ThrowingWindows(), Destinations.SendTo, Dispatch, ex =>
        {
            errors.Add(ex);
            return Task.CompletedTask;
        });
        link.Open(A);
        var session = link.Session!;

        session.RequestUndock();
        await Task.Yield();

        errors.Should().BeEmpty();
        _docked.Session.Should().BeSameAs(session);
        session.Placement.Should().Be(ViewerPlacement.Docked);
        session.HiddenNote.Should().Be("The viewer window could not open.");
    }

    [Fact]
    public void Double_click_while_undocked_brings_the_window_forward()
    {
        var link = Link();
        link.Open(A);
        link.Session!.RequestUndock();

        link.Open(C);

        _windows.Calls.Should().Equal("open", "open");
        link.Session!.Current.Should().BeSameAs(C);
    }

    private sealed class ThrowingWindows : IViewerWindowHost
    {
        public bool IsAvailable => true;
        public Task OpenAsync(ViewerSession session) => throw new InvalidOperationException("no window");
        public Task CloseAsync(ViewerSession session) => Task.CompletedTask;
    }
}
