// The shell's only JavaScript, keys that work from anywhere in the app:
//   Ctrl K (Cmd K)               goes into the search box;
//   Ctrl Shift N (Cmd Shift N)   flips the SFW / NSFW mode, also inside a text box (no "N" is typed).
//                                Held down, it flips once, not at key-repeat rate.
//   Ctrl A inside a selectable grid only stops the browser from selecting the page's text; the grid
//                                itself (C#) selects all its tiles.
// And what C# cannot do: scroll a marked row or a tile into view, keep a list's place, and find out which files were
// dropped.
// MainLayout registers itself once its first interactive render is done and unregisters on dispose.
window.dnShell = (() => {
    let handler = null;
    let focusHandler = null;

    // Where kept lists were scrolled to, by their key (keepScroll).
    const places = new Map();

    // A file dropped outside a drop area is ignored. Without this the window would open it in place of the app.
    window.addEventListener('dragover', e => e.preventDefault());
    window.addEventListener('drop', e => e.preventDefault());

    // The path of a dropped file: only Electron knows it. Outside Electron (a browser during development) there is none.
    const pathOf = file => {
        try {
            return window.require('electron').webUtils.getPathForFile(file);
        } catch {
            return '';
        }
    };
    const hasFiles = e => Array.from(e.dataTransfer ? e.dataTransfer.types : []).includes('Files');

    // The window closes, or the page is loaded again, while a text box still has the cursor: leaving the box is what saves
    // a caption, and nobody left it. So it is left here, and the page stays until the text is on its way: without the
    // wait it would be torn down first. Two steps, because the text is only sent once the first one has returned.
    let leftWithChange = false;
    window.addEventListener('beforeunload', () => {
        const box = document.activeElement;
        if (!box || (box.tagName !== 'TEXTAREA' && box.tagName !== 'INPUT')) return;
        const changed = () => { leftWithChange = true; };
        box.addEventListener('change', changed);
        box.blur();
        box.removeEventListener('change', changed);
    });
    window.addEventListener('pagehide', () => {
        if (!leftWithChange) return;
        const until = performance.now() + 300;
        while (performance.now() < until) { /* see above: nothing asynchronous runs any more */ }
    });

    const dropAreas = new Map();
    const dialogs = new Map();

    return {
        // Files dropped on the element go to the component's Dropped(paths). The class "drag-over" marks the element while
        // files are over it; counted, because every child sends its own enter and leave.
        registerDrop(element, dotNetRef) {
            if (!element) return;
            let depth = 0;
            const mark = () => element.classList.toggle('drag-over', depth > 0);
            const listeners = {
                dragenter: e => { if (hasFiles(e)) { depth++; mark(); } },
                dragleave: e => { if (hasFiles(e)) { depth = Math.max(0, depth - 1); mark(); } },
                drop: async e => {
                    depth = 0;
                    mark();
                    if (!hasFiles(e)) return;
                    const paths = Array.from(e.dataTransfer.files).map(pathOf).filter(p => p);

                    // In parts: one message to .NET holds 32 KB, and a bigger one ends the connection. The last part says
                    // that the drop is complete.
                    let part = [], size = 0;
                    for (const path of paths) {
                        if (size + path.length > 6000 && part.length > 0) {
                            await dotNetRef.invokeMethodAsync('Dropped', part, false);
                            part = [];
                            size = 0;
                        }
                        part.push(path);
                        size += path.length;
                    }
                    await dotNetRef.invokeMethodAsync('Dropped', part, true);
                }
            };
            for (const [name, listener] of Object.entries(listeners)) element.addEventListener(name, listener);
            dropAreas.set(element, listeners);
        },

        unregisterDrop(element) {
            const listeners = dropAreas.get(element);
            if (!listeners) return;
            for (const [name, listener] of Object.entries(listeners)) element.removeEventListener(name, listener);
            dropAreas.delete(element);
        },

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

            // Back in the window: pages that show the disk look again.
            if (focusHandler) window.removeEventListener('focus', focusHandler);
            focusHandler = () => dotNetRef.invokeMethodAsync('WindowFocused');
            window.addEventListener('focus', focusHandler);
        },

        unregisterHotkeys() {
            if (handler) document.removeEventListener('keydown', handler);
            handler = null;
            if (focusHandler) window.removeEventListener('focus', focusHandler);
            focusHandler = null;
        },

        // A dialog opened: its first field gets the focus, Tab stays inside, and the element that had the focus gets it
        // back when the dialog goes.
        openDialog(dialog) {
            if (!dialog) return;
            const before = document.activeElement;
            const fields = () => Array.from(dialog.querySelectorAll('input,select,textarea,button')).filter(e => !e.disabled && e.offsetParent !== null);
            dialog.addEventListener('keydown', e => {
                if (e.key !== 'Tab') return;
                const all = fields();
                if (all.length === 0) return;
                const at = all.indexOf(document.activeElement);
                if (e.shiftKey ? at <= 0 : at === all.length - 1) {
                    e.preventDefault();
                    all[e.shiftKey ? all.length - 1 : 0].focus();
                }
            });
            dialogs.set(dialog, before);
            (fields()[0] || dialog).focus();
        },

        // An open dialog went busy, and the button that had the focus went with it: its first field gets the focus, or the
        // dialog itself. Nothing happens while the focus is inside.
        keepDialogFocus(dialog) {
            if (!dialog || dialog.contains(document.activeElement)) return;
            const field = Array.from(dialog.querySelectorAll('input,select,textarea,button')).find(e => !e.disabled && e.offsetParent !== null);
            (field || dialog).focus();
        },

        closeDialog(dialog) {
            const before = dialogs.get(dialog);
            dialogs.delete(dialog);
            if (before && before.isConnected) before.focus();
        },

        scrollToMarkedRow(list) {
            const row = list && list.querySelector('[aria-selected="true"]');
            if (row) row.scrollIntoView({ block: 'nearest' });
        },

        // The tiles in the order of the grid's items, those inside a heading's group too (#49).
        scrollToTile(grid, index) {
            const tile = grid && grid.querySelectorAll(':scope > .sgrid-tile, :scope > .sgrid-group > .sgrid-tile')[index];
            if (tile) tile.scrollIntoView({ block: 'center' });
        },

        // A list that keeps its place when its page is left and opened again in the same window (Browse Civitai, #44):
        // the place is noted on every scroll and put back when the list is shown again. Per window, as the page's state.
        // A place belongs to one list (`identity`, the page's search): another list starts at its top and replaces it, so
        // an old search's place is never put onto a new one. One listener per element, whatever the calls.
        keepScroll(element, key, identity) {
            if (!element) return;
            const place = places.get(key);
            if (place && place.identity === identity) {
                element.scrollTop = place.top;
            } else {
                element.scrollTop = 0;
                places.set(key, { identity, top: 0 });
            }
            element.dnKeep = { key, identity };
            if (!element.dnKeepListening) {
                element.dnKeepListening = true;
                element.addEventListener('scroll', () => {
                    const kept = element.dnKeep;
                    places.set(kept.key, { identity: kept.identity, top: element.scrollTop });
                }, { passive: true });
            }
        }
    };
})();
