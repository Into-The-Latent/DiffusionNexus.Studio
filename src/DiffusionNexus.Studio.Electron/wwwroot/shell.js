// The shell's only JavaScript, keys that work from anywhere in the app:
//   Ctrl K (Cmd K)               goes into the search box;
//   Ctrl Shift N (Cmd Shift N)   flips the SFW / NSFW mode, also inside a text box (no "N" is typed).
//                                Held down, it flips once, not at key-repeat rate.
//   Ctrl A inside a selectable grid only stops the browser from selecting the page's text; the grid
//                                itself (C#) selects all its tiles.
// And what C# cannot do: scroll a marked row or a tile into view.
// MainLayout registers itself once its first interactive render is done and unregisters on dispose.
window.dnShell = (() => {
    let handler = null;

    return {
        registerHotkeys(dotNetRef) {
            if (handler) document.removeEventListener('keydown', handler);
            handler = e => {
                // ↑ and ↓ walk the search box's list; the browser would also move the text cursor, ↑ to the start.
                if ((e.key === 'ArrowUp' || e.key === 'ArrowDown') && e.target && e.target.classList
                    && e.target.classList.contains('app-search-input')) {
                    e.preventDefault();
                    return;
                }
                if (!(e.ctrlKey || e.metaKey) || e.altKey) return;
                const key = e.key.toLowerCase();
                if (!e.shiftKey && key === 'k') {
                    e.preventDefault();
                    // Here and at once, not through C#: a key typed during the round trip would go nowhere.
                    // The text is selected, so typing starts a new search. Disabled: a docked viewer is open.
                    const box = document.querySelector('.app-search-input:not(:disabled)');
                    if (box) {
                        box.focus();
                        box.select();
                    }
                } else if (!e.shiftKey && key === 'a') {
                    const t = e.target;
                    const editable = t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.isContentEditable);
                    if (!editable && t && t.closest && t.closest('.sgrid')) e.preventDefault();
                } else if (e.shiftKey && key === 'n') {
                    e.preventDefault();
                    if (e.repeat) return;
                    // Commit an edit in progress first: blur fires 'change', which Blazor sends before
                    // this call, so a caption typed for an NSFW version is saved to that version and
                    // the box is not carried over to the version the page moves to. The search box keeps
                    // its text and its focus: it belongs to no page, and its list follows the mode.
                    const active = document.activeElement;
                    if (active && (active.tagName === 'TEXTAREA' || active.tagName === 'INPUT')
                        && !active.classList.contains('app-search-input')) {
                        active.blur();
                    }
                    dotNetRef.invokeMethodAsync('ToggleContentMode');
                }
            };
            document.addEventListener('keydown', handler);
        },

        unregisterHotkeys() {
            if (handler) document.removeEventListener('keydown', handler);
            handler = null;
        },

        scrollToMarkedRow(list) {
            const row = list && list.querySelector('[aria-selected="true"]');
            if (row) row.scrollIntoView({ block: 'nearest' });
        },

        scrollToTile(grid, index) {
            const tile = grid && grid.querySelectorAll(':scope > .sgrid-tile')[index];
            if (tile) tile.scrollIntoView({ block: 'center' });
        }
    };
})();
