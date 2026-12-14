using DiffusionNexus.Studio.Core.Selection;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Selection;

/// <summary>One selection for every list in Studio: Explorer clicks over the visible items only.</summary>
public class SelectionModelTests
{
    private static readonly string[] All = ["a", "b", "c", "d", "e", "f"];

    private static SelectionModel<string> Create(params string[] items)
    {
        var model = new SelectionModel<string>();
        model.SetItems(items.Length == 0 ? All : items);
        return model;
    }

    [Fact]
    public void Click_selects_only_that_item_and_sets_the_anchor()
    {
        var model = Create();
        model.Click("b");

        model.Click("d");

        model.SelectedInOrder.Should().Equal("d");
        model.Anchor.Should().Be("d");
        model.IsSelected("b").Should().BeFalse();
    }

    [Fact]
    public void CtrlClick_toggles_and_moves_the_anchor()
    {
        var model = Create();
        model.Click("b");

        model.CtrlClick("d");
        model.SelectedInOrder.Should().Equal("b", "d");
        model.Anchor.Should().Be("d");

        model.CtrlClick("b");
        model.SelectedInOrder.Should().Equal("d");
        model.Anchor.Should().Be("b");
    }

    [Fact]
    public void ShiftClick_replaces_with_the_range_in_list_order()
    {
        var model = Create();
        model.Click("b");

        model.ShiftClick("e");
        model.SelectedInOrder.Should().Equal("b", "c", "d", "e");

        model.ShiftClick("a");
        model.SelectedInOrder.Should().Equal("a", "b");
        model.Anchor.Should().Be("b");
    }

    [Fact]
    public void CtrlShiftClick_adds_the_range()
    {
        var model = Create();
        model.Click("a");
        model.CtrlClick("d");

        model.CtrlShiftClick("f");

        model.SelectedInOrder.Should().Equal("a", "d", "e", "f");
    }

    [Fact]
    public void ShiftClick_without_an_anchor_is_a_click()
    {
        var model = Create();

        model.ShiftClick("c");

        model.SelectedInOrder.Should().Equal("c");
        model.Anchor.Should().Be("c");
    }

    [Fact]
    public void ShiftClick_after_the_anchor_left_the_list_is_a_click()
    {
        var model = Create();
        model.Click("b");

        model.SetItems(["a", "c", "d", "e"]);
        model.ShiftClick("d");

        model.SelectedInOrder.Should().Equal("d");
        model.Anchor.Should().Be("d");
    }

    [Fact]
    public void SetItems_drops_hidden_items_and_keeps_the_rest()
    {
        var model = Create();
        model.Click("b");
        model.CtrlClick("d");
        var changed = 0;
        model.Changed += () => changed++;

        model.SetItems(["a", "b", "c"]);

        model.SelectedInOrder.Should().Equal("b");
        changed.Should().Be(1);
    }

    [Fact]
    public void SetItems_with_the_same_items_keeps_selection_and_anchor()
    {
        var model = Create();
        model.Click("b");
        model.CtrlClick("c");
        var changed = 0;
        model.Changed += () => changed++;

        model.SetItems(All.ToArray());

        model.SelectedInOrder.Should().Equal("b", "c");
        model.Anchor.Should().Be("c");
        changed.Should().Be(0);
    }

    [Fact]
    public void SelectAll_takes_every_visible_item_and_Clear_empties()
    {
        var model = Create("a", "b", "c");

        model.SelectAll();
        model.Count.Should().Be(3);

        model.Clear();
        model.Count.Should().Be(0);
        model.Selected.Should().BeEmpty();
    }

    [Fact]
    public void SelectedInOrder_follows_list_order_not_click_order()
    {
        var model = Create();

        model.CtrlClick("d");
        model.CtrlClick("a");

        model.SelectedInOrder.Should().Equal("a", "d");
    }

    [Fact]
    public void Changed_only_on_a_real_change()
    {
        var model = Create();
        var changed = 0;
        model.Changed += () => changed++;

        model.Click("a");
        model.Click("a");
        changed.Should().Be(1);

        model.Clear();
        model.Clear();
        changed.Should().Be(2);
    }

    [Fact]
    public void Items_not_in_the_list_are_ignored()
    {
        var model = Create();
        model.Click("a");

        var act = () =>
        {
            model.Click("zz");
            model.CtrlClick("zz");
            model.ShiftClick("zz");
            model.Toggle("zz");
        };

        act.Should().NotThrow();
        model.SelectedInOrder.Should().Equal("a");
    }

    [Fact]
    public void Toggle_is_a_ctrl_click()
    {
        var model = Create();
        model.Click("a");

        model.Toggle("c");

        model.SelectedInOrder.Should().Equal("a", "c");
        model.Anchor.Should().Be("c");
    }

    [Fact]
    public void Reference_types_compare_by_reference()
    {
        var first = new Box(1);
        var twin = new Box(1);
        var model = new SelectionModel<Box>();
        model.SetItems([first, twin]);

        model.Click(twin);

        model.IsSelected(first).Should().BeFalse();
        model.IsSelected(twin).Should().BeTrue();
    }

    // Review round 1 of #12: value types have no null, so "no anchor" needs its own flag.
    [Fact]
    public void Value_types_shift_click_without_an_anchor_is_a_click()
    {
        var model = new SelectionModel<int>();
        model.SetItems([10, 11, 12, 13]);

        model.ShiftClick(12);

        model.SelectedInOrder.Should().Equal(12);
    }

    [Fact]
    public void Value_types_lose_a_hidden_anchor()
    {
        var model = new SelectionModel<int>();
        model.SetItems([0, 1, 2, 3]);
        model.Click(1);

        model.SetItems([0, 2, 3]);
        model.ShiftClick(3);

        model.SelectedInOrder.Should().Equal(3);
    }

    // Review round 1 of #12: the model keeps its own copy of the visible list.
    [Fact]
    public void SetItems_keeps_a_copy_not_the_callers_list()
    {
        var list = new List<string> { "a", "b", "c" };
        var model = new SelectionModel<string>();
        model.SetItems(list);

        list.Reverse();

        model.Items.Should().Equal("a", "b", "c");
    }

    // Review round 2 of #12: Ctrl+Shift only ever adds, also without an anchor (after Ctrl+A).
    [Fact]
    public void CtrlShiftClick_without_an_anchor_only_adds()
    {
        var model = Create("a", "b", "c", "d");
        model.SelectAll();

        model.CtrlShiftClick("c");

        model.SelectedInOrder.Should().Equal("a", "b", "c", "d");
        model.Anchor.Should().Be("c");
    }

    [Fact]
    public void Selection_state_exposes_count_total_and_commands()
    {
        var model = Create("a", "b", "c");
        ISelectionState state = model;

        state.SelectAll();
        state.Count.Should().Be(3);
        state.Total.Should().Be(3);
        state.Clear();
        state.Count.Should().Be(0);
    }

    // Slice 5: the viewer link follows list changes through ItemsChanged.
    [Fact]
    public void ItemsChanged_only_when_the_sequence_changes()
    {
        var model = Create("a", "b", "c");
        var changes = 0;
        model.ItemsChanged += () => changes++;

        model.SetItems(new[] { "a", "b", "c" });
        changes.Should().Be(0);

        model.SetItems(["a", "c"]);
        changes.Should().Be(1);

        model.SetItems(["c", "a"]);
        changes.Should().Be(2);
    }

    private sealed record Box(int Value);

    // #36: "Select" beside a count picks exactly the pictures that were counted.
    [Fact]
    public void Select_replaces_the_selection_with_the_given_items()
    {
        var model = new SelectionModel<string>();
        model.SetItems(["a", "b", "c"]);
        model.Click("a");
        var changes = 0;
        model.Changed += () => changes++;

        model.Select(["c", "b", "not in the list"]);

        model.SelectedInOrder.Should().Equal("b", "c");
        changes.Should().Be(1);
        model.ShiftClick("c");
        model.SelectedInOrder.Should().Equal(["b", "c"], "a range begins at the first of them");
    }
}
