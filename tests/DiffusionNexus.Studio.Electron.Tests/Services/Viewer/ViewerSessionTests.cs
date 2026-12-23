using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Viewer;

/// <summary>One open viewer: the visible pictures, the current one, and the requests the page handles.</summary>
public class ViewerSessionTests
{
    internal sealed class Item(string key) : IViewerItem
    {
        public string Key { get; } = key;
        public string Title => Key;
        public double AspectRatio => 1.0;
        public ViewerPicture Picture { get; } = new(null, 120);
        public override string ToString() => Key;
    }

    private static readonly Item A = new("a"), B = new("b"), C = new("c"), D = new("d"), E = new("e");
    private static readonly IReadOnlyList<IViewerItem> All = [A, B, C, D, E];

    private sealed class Markable(string key) : IViewerItem, INsfwMarkItem, IFavoriteItem, IBlurredItem
    {
        public bool IsBlurred => true;
        public string Key { get; } = key;
        public string Title => Key;
        public double AspectRatio => 1;
        public ViewerPicture Picture { get; } = new(null, 1);
        public DiffusionNexus.Studio.Core.Gallery.GalleryVerdict Verdict { get; } = new(false, DiffusionNexus.Studio.Core.Gallery.GalleryVerdictSource.NotChecked, null);
        public string? WhyNotKnown => null;
        public bool Favorite => false;
    }

    /// <summary>Asks for a mark, for a star, or to see a blurred picture (#89): the same rule holds for all three.</summary>
    private static Action<IViewerItem> Asking(ViewerSession session, string what, List<IViewerItem> asked)
    {
        session.MarkRequested += (item, _) => asked.Add(item);
        session.FavoriteRequested += (item, _) => asked.Add(item);
        session.UnblurRequested += asked.Add;
        return what switch
        {
            "star" => item => session.RequestFavorite(item, true),
            "unblur" => session.RequestUnblur,
            _ => item => session.RequestMark(item, true)
        };
    }

    // The second click of a double-click on "NSFW": in SFW mode the next picture is on screen by then (review round 1 of #75). So it
    // is after "★ Unfavorite" while only favorites are shown (#77).
    [Theory]
    [InlineData("hidden", "mark")]
    [InlineData("next", "mark")]
    [InlineData("previous", "mark")]
    [InlineData("shown", "mark")]
    [InlineData("hidden", "star")]
    [InlineData("next", "star")]
    [InlineData("hidden", "unblur")]
    [InlineData("next", "unblur")]
    public void What_is_asked_right_after_another_picture_came_is_ignored(string how, string what)
    {
        var clock = new DiffusionNexus.Studio.Electron.Tests.Support.ManualClock(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        Markable a = new("a.png"), b = new("b.png"), c = new("c.png");
        var session = new ViewerSession([a, b, c], b, [], clock);
        var asked = new List<IViewerItem>();
        var ask = Asking(session, what, asked);
        ask(b);
        asked.Should().Equal([b], "the picture it was opened with came after no other");

        if (how == "hidden") session.SetItems([a, c]);
        if (how == "next") session.Next();
        if (how == "previous") session.Previous();
        if (how == "shown") session.Show(c);
        var now = session.Current!;
        now.Should().NotBeSameAs(b);

        clock.Advance(TimeSpan.FromMilliseconds(100));
        ask(now);
        ask(b);
        clock.Advance(TimeSpan.FromMilliseconds(299));
        ask(now);
        asked.Should().Equal([b]);

        clock.Advance(TimeSpan.FromMilliseconds(101));
        ask(now);
        asked.Should().Equal(b, now);
    }

    [Theory]
    [InlineData("mark")]
    [InlineData("star")]
    [InlineData("unblur")]
    public void A_list_that_keeps_the_picture_on_screen_ignores_nothing_that_is_asked(string what)
    {
        var clock = new DiffusionNexus.Studio.Electron.Tests.Support.ManualClock(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
        Markable a = new("a.png"), b = new("b.png");
        var session = new ViewerSession([a, b], b, [], clock);
        var asked = new List<IViewerItem>();
        var ask = Asking(session, what, asked);

        session.SetItems([b]);
        session.Next();
        ask(b);

        asked.Should().Equal(b);
    }

    [Fact]
    public void Nobody_can_ask_to_see_what_cannot_be_blurred_or_in_a_viewer_that_is_closed()
    {
        Markable a = new("a.png");
        var session = new ViewerSession([a, B], a, []);
        var asked = new List<IViewerItem>();
        session.UnblurRequested += asked.Add;

        session.RequestUnblur(B);
        session.Close();
        session.RequestUnblur(a);

        asked.Should().BeEmpty();
    }

    // It may name a picture, or its folder, that SFW mode hides (review round 1 of #77). Why nothing is left is said in the middle.
    [Fact]
    public void The_note_goes_with_the_last_picture()
    {
        var session = Create(A);
        session.ShowNote("a.png could not be saved.");

        session.SetItems([]);

        session.HiddenNote.Should().BeNull();
    }

    // Review round 2 of #77: in SFW mode the note went on naming a picture that is hidden by then.
    [Fact]
    public void A_note_about_a_picture_goes_with_it()
    {
        var session = Create(A);
        session.ShowNote("b could not be saved.", B);

        session.SetItems([A, B, C]);
        session.HiddenNote.Should().Be("b could not be saved.", "it is still listed");
        session.SetItems([A, C]);

        session.Current.Should().BeSameAs(A);
        session.HiddenNote.Should().BeNull();
    }

    [Fact]
    public void Why_a_picture_left_stands_until_the_next_change_of_the_list()
    {
        var session = Create(C);
        session.SetItems([A, B, D], _ => "c is hidden by your filters.");
        session.HiddenNote.Should().Be("c is hidden by your filters.");

        session.SetItems([A, B, D], _ => "never asked for");

        session.Current.Should().BeSameAs(D);
        session.HiddenNote.Should().BeNull();
    }

    // Review round 3 of #77: "c is hidden by SFW mode" was still said with c on the page.
    [Fact]
    public void Why_a_picture_left_goes_when_it_is_back()
    {
        var session = Create(C);
        session.SetItems([A, B, D]);
        session.HiddenNote.Should().Be("c is hidden by SFW mode");

        session.SetItems([A, B, C, D]);

        session.Current.Should().BeSameAs(D);
        session.HiddenNote.Should().BeNull();
    }

    [Fact]
    public void A_note_about_a_picture_that_stays_is_kept_while_the_list_changes_around_it()
    {
        var session = Create(A);
        session.SetItems([A, B, C]);
        session.ShowNote("b could not be saved.", B);

        session.SetItems([A, B]);
        session.SetItems([D, B, A]);
        session.HiddenNote.Should().Be("b could not be saved.");

        session.SetItems([A, D]);
        session.SetItems([A, B]);
        session.HiddenNote.Should().BeNull("it went with its picture, and does not come back with it");
    }

    [Fact]
    public void A_note_about_no_picture_stays_while_there_is_one()
    {
        var session = Create(A);
        session.ShowNote("The viewer window could not open.");

        session.SetItems([A, B]);

        session.HiddenNote.Should().Be("The viewer window could not open.");
    }

    [Fact]
    public void A_note_about_a_picture_that_is_not_listed_is_not_shown()
    {
        var session = Create(A);
        session.ShowNote("The viewer window could not open.");
        var changes = 0;
        session.Changed += () => changes++;

        session.ShowNote("zz could not be saved.", new Item("zz"));
        (session.HiddenNote, changes).Should().Be(("The viewer window could not open.", 0));

        session.SetItems([]);
        session.ShowNote("a could not be saved.", A);
        session.HiddenNote.Should().BeNull();
    }

    private static ViewerSession Create(IViewerItem current) => new(All, current, Destinations.SendTo);

    [Fact]
    public void Starts_on_the_given_item()
    {
        var session = Create(C);

        session.Current.Should().BeSameAs(C);
        session.Index.Should().Be(2);
        session.HiddenNote.Should().BeNull();
        session.Placement.Should().Be(ViewerPlacement.Docked);
    }

    [Fact]
    public void Next_and_previous_stop_at_the_ends()
    {
        var session = Create(D);

        session.Next();
        session.Current.Should().BeSameAs(E);
        session.Next();
        session.Current.Should().BeSameAs(E);

        var start = Create(A);
        start.Previous();
        start.Current.Should().BeSameAs(A);
        start.Next();
        start.Current.Should().BeSameAs(B);
    }

    [Fact]
    public void First_and_last()
    {
        var session = Create(C);

        session.Last();
        session.Current.Should().BeSameAs(E);
        session.First();
        session.Current.Should().BeSameAs(A);
    }

    [Fact]
    public void Show_moves_and_clears_the_note()
    {
        var session = Create(C);
        session.SetItems([A, B, D, E]);
        session.HiddenNote.Should().NotBeNull();

        session.Show(A).Should().BeTrue();

        session.Current.Should().BeSameAs(A);
        session.HiddenNote.Should().BeNull();
        session.Show(new Item("zz")).Should().BeFalse();
        session.Current.Should().BeSameAs(A);
    }

    [Fact]
    public void A_note_shows_until_the_picture_changes()
    {
        var session = Create(C);
        var changes = 0;
        session.Changed += () => changes++;

        session.ShowNote("The viewer window could not open.");

        session.HiddenNote.Should().Be("The viewer window could not open.");
        changes.Should().Be(1);
        session.Next();
        session.HiddenNote.Should().BeNull();
    }

    [Fact]
    public void SetItems_keeps_the_current_when_still_visible()
    {
        var session = Create(C);

        session.SetItems([C, D]);

        session.Current.Should().BeSameAs(C);
        session.Index.Should().Be(0);
        session.HiddenNote.Should().BeNull();
    }

    [Fact]
    public void SetItems_replaces_a_hidden_current_and_says_so()
    {
        var session = Create(C);

        session.SetItems([A, B, D, E]);

        session.Current.Should().BeSameAs(D);
        session.HiddenNote.Should().Be("c is hidden by SFW mode");
    }

    [Fact]
    public void SetItems_at_the_end_takes_the_last()
    {
        var session = Create(E);

        session.SetItems([A, B]);

        session.Current.Should().BeSameAs(B);
    }

    [Fact]
    public void SetItems_empty_leaves_nothing_current()
    {
        var session = Create(C);

        session.SetItems([]);

        session.Current.Should().BeNull();
        session.Index.Should().Be(-1);
        session.Items.Should().BeEmpty();
    }

    [Fact]
    public void SetItems_copies_the_list()
    {
        var list = new List<IViewerItem> { A, B, C };
        var session = Create(A);
        session.SetItems(list);

        list.Clear();

        session.Items.Should().HaveCount(3);
    }

    [Fact]
    public void Changed_on_every_move_and_not_on_a_no_op()
    {
        var session = Create(D);
        var changed = 0;
        session.Changed += () => changed++;

        session.Next();
        session.Next();

        changed.Should().Be(1);
    }

    [Fact]
    public void RequestSend_raises_for_the_picture_on_screen_and_for_no_other()
    {
        var session = Create(B);
        (Destination, IViewerItem)? sent = null;
        session.SendRequested += (d, i) => sent = (d, i);

        session.RequestSend(Destinations.Captioning, A);
        sent.Should().BeNull();
        session.RequestSend(Destinations.Captioning, B);
        sent.Should().Be((Destinations.Captioning, (IViewerItem)B));

        sent = null;
        session.Close();
        session.RequestSend(Destinations.Captioning, B);
        sent.Should().BeNull();
    }

    [Fact]
    public void Dock_undock_and_edit_requests_are_raised()
    {
        var session = Create(B);
        var docks = 0;
        var undocks = 0;
        IViewerItem? edited = null;
        session.DockRequested += () => docks++;
        session.UndockRequested += () => undocks++;
        session.ItemEdited += i => edited = i;

        session.RequestDock();
        session.RequestUndock();
        session.NotifyEdited(B);

        (docks, undocks).Should().Be((1, 1));
        edited.Should().BeSameAs(B);
    }

    [Fact]
    public void Close_raises_closed_once_and_ignores_later_calls()
    {
        var session = Create(B);
        var closed = 0;
        var changed = 0;
        session.Closed += () => closed++;
        session.Changed += () => changed++;

        session.Close();
        session.Close();
        session.Next();
        session.SetItems([A]);

        closed.Should().Be(1);
        changed.Should().Be(0);
        session.IsClosed.Should().BeTrue();
        session.Current.Should().BeSameAs(B);
    }

    [Fact]
    public async Task Parallel_moves_and_set_items_do_not_throw()
    {
        var session = Create(C);

        var mover = Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++) { session.Next(); session.Previous(); }
        });
        var filter = Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++) session.SetItems(i % 2 == 0 ? [A, B] : All);
        });

        var act = () => Task.WhenAll(mover, filter);
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public void Registry_creates_finds_and_removes_on_close()
    {
        var sessions = new ViewerSessions();

        var session = sessions.Create(All, B, Destinations.SendTo);
        sessions.Find(session.Id).Should().BeSameAs(session);

        session.Close();
        sessions.Find(session.Id).Should().BeNull();
        sessions.Find(Guid.NewGuid()).Should().BeNull();
    }
}
