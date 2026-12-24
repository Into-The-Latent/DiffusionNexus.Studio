// The shell's only JavaScript, keys that work from anywhere in the app:
//   Ctrl K (Cmd K)               goes into the search box;
//   Ctrl Shift N (Cmd Shift N)   flips the SFW / NSFW mode, also inside a text box (no "N" is typed).
//                                Held down, it flips once, not at key-repeat rate.
//   Ctrl A inside a selectable grid only stops the browser from selecting the page's text; the grid
//                                itself (C#) selects all its tiles;
//   End inside a windowed grid   jumps to its last tile (windowGrid).
// And what C# cannot do: scroll a marked row or a tile into view, keep a list's place, follow the console's end, and find out which files were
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

    // The windowed grids (SelectableGrid's Windowed, #74), by their element.
    const windowedGrids = new Map();

    // The element that scrolls a grid: the grid itself or the nearest one around it, else the page.
    const scrollerOf = grid => {
        for (let e = grid; e; e = e.parentElement) {
            const overflow = getComputedStyle(e).overflowY;
            if (overflow === 'auto' || overflow === 'scroll') return e;
        }
        return document.scrollingElement;
    };
    const viewOf = scroller => scroller === document.scrollingElement
        ? { top: 0, bottom: window.innerHeight }
        : scroller.getBoundingClientRect();

    // One check per frame, however many events ask for it.
    const askCheck = state => {
        if (!state.frame) state.frame = requestAnimationFrame(() => { state.frame = 0; checkGrid(state); });
    };

    // A masonry wall (#84): C# places the tiles, so each block has a box of its own, and its tiles lie in no rows.
    const isMasonry = grid => grid.classList.contains('sgrid-masonry');

    // How wide the wall can be, which C# works it out from: the grid without its padding and its scroll bar. Whole px, rounded down: a
    // wall that is a part of a px too wide would bring a scroll bar at the bottom.
    const innerWidthOf = grid => {
        const { paddingLeft, paddingRight } = getComputedStyle(grid);
        return Math.floor(grid.getBoundingClientRect().width - (grid.offsetWidth - grid.clientWidth) - parseFloat(paddingLeft) - parseFloat(paddingRight));
    };

    // A windowed grid keeps its place (keepScroll) by its tile and not by its scroll offset: the blocks that are not drawn are
    // only about as high as their tiles, so the same offset is another tile the next time. Put back in two steps, first the
    // tile's block, and once that is drawn the tile itself.
    const putPlaceBack = ({ grid, scroller }, view) => {
        const place = grid.dnRestore;
        const tile = grid.querySelector(`.sgrid-tile[data-i="${place.tile}"]`);
        const block = grid.querySelector(`.sgrid-block.far[data-b="${place.block}"]`);
        if (tile) {
            // One that was cut off by the view's edge is cut off by the same part of it, also at another tile size. Not moved by
            // less than a pixel: the browser rounds it away, and the scroll would ask for the next check for ever.
            const { top, height } = tile.getBoundingClientRect();
            const by = top - view.top - (place.offset < 0 ? place.offset * height / place.height : place.offset);
            if (Math.abs(by) >= 1) scroller.scrollTop += by;
        }
        if (!tile && block) scroller.scrollTop += block.getBoundingClientRect().top - view.top;
        // Done, or the list is shorter now.
        if (tile || !block) grid.dnRestore = null;
    };

    // The first tile, in the list's order, that is not above the view.
    const firstInView = (grid, view) => {
        const isInView = e => e.getBoundingClientRect().bottom > view.top;
        if (isMasonry(grid)) {
            // A later tile may end higher than an earlier one, so they are asked one by one: only those of the blocks that reach into the view.
            for (const block of grid.querySelectorAll('.sgrid-block.near')) {
                const tile = isInView(block) && Array.from(block.children).find(isInView);
                if (tile) return tile;
            }
            return null;
        }

        // The tiles lie in rows, so their lower edges never go up again: found by halving.
        const tiles = grid.querySelectorAll('.sgrid-tile');
        let from = 0, to = tiles.length;
        while (from < to) {
            const middle = (from + to) >> 1;
            if (isInView(tiles[middle])) to = middle;
            else from = middle + 1;
        }
        return tiles[from];
    };

    const notePlace = (grid, view) => {
        const first = firstInView(grid, view);
        if (!first) return;
        const { top, height } = first.getBoundingClientRect();
        places.set(grid.dnKeep.key, {
            identity: grid.dnKeep.identity,
            tile: Number(first.dataset.i),
            block: Number(first.parentElement.dataset.b),
            offset: top - view.top,
            height
        });
    };

    // A grid at its end stays there when its height changes: the heights of the blocks that are not drawn are estimates, so the
    // end lies elsewhere once others are drawn, and one press of End must reach the last tile. True when the grid was moved.
    const followEnd = state => {
        const { grid, scroller } = state;
        const end = scroller.scrollHeight - scroller.clientHeight;
        const moves = end !== state.end && state.atEnd && scroller.scrollTop > 0 && !grid.dnRestore && !state.held;
        if (moves) scroller.scrollTop = end;
        state.end = end;
        state.atEnd = scroller.scrollTop > 0 && scroller.scrollTop >= end - 1;
        return moves;
    };

    // The grid's TileSize (#76); empty without one.
    const tileSizeOf = grid => grid.style.getPropertyValue('--tile');

    // How many columns there are, and in Showcase where each drawn block's first tile lies in its row: app.css keeps it there
    // when the block before it is no longer drawn. A block that came after a far one without that being known started a row,
    // and is told to go on doing so. All of it is only true of one width, one tile size and one list: another order of the same
    // number of items is another list (keepScroll's identity).
    const noteRows = state => {
        const { grid, rows } = state;
        const style = getComputedStyle(grid);
        const total = grid.querySelector('.sgrid-tile')?.getAttribute('aria-setsize');
        const kind = `${style.display} ${grid.clientWidth} ${tileSizeOf(grid)} ${total} ${grid.dnKeep ? grid.dnKeep.identity : ''}`;
        if (kind !== state.kind) {
            for (const name of rows) grid.style.removeProperty(name);
            rows.clear();
            state.kind = kind;
        }
        // C# knows where every tile of a wall lies.
        if (isMasonry(grid)) return;
        const note = (name, value) => {
            rows.add(name);
            if (grid.style.getPropertyValue(name) !== value) grid.style.setProperty(name, value);
        };
        if (style.display === 'grid') {
            note('--columns', String(style.gridTemplateColumns.split(' ').length));
            return;
        }

        const left = grid.getBoundingClientRect().left + parseFloat(style.paddingLeft);
        for (const block of grid.querySelectorAll('.sgrid-block + .sgrid-block.near')) {
            const [lead, start] = [`--lead-${block.dataset.b}`, `--break-${block.dataset.b}`];
            if (rows.has(start)) continue;
            if (block.previousElementSibling.classList.contains('near')) {
                note(lead, `${(block.firstElementChild.getBoundingClientRect().left - left).toFixed(2)}px`);
            } else if (!rows.has(lead)) {
                note(start, '""');
            }
        }
    };

    // Which blocks are near the view, and how high a tile is with its share of its row. C# draws the near blocks; the others are
    // empty elements of about their height. It is told only when something is different, so a grid at rest is quiet.
    const checkGrid = state => {
        const { grid, scroller } = state;
        const view = viewOf(scroller);
        const height = view.bottom - view.top;
        if (!windowedGrids.has(grid) || height <= 0 || grid.offsetWidth === 0) return;

        // Bigger or smaller tiles put other pictures at the same scroll offset: the first one in the view stays there, for as long as
        // the size slider moves and nobody scrolls. Its place is the last check's, from before the first change; noted anew at each
        // step, it would be the first tile of its row by then, a few pictures earlier. A grid at its end follows the end instead.
        // On a masonry wall another width does the same: every tile gets another height, and most of them another column.
        const masonry = isMasonry(grid);
        const [size, width] = [tileSizeOf(grid), innerWidthOf(grid)];
        const isOther = (size !== state.size && state.size !== undefined) || (masonry && width !== state.width && state.width !== undefined);
        if (isOther && grid.dnKeep && !grid.dnRestore && !state.held && !state.atEnd && scroller.scrollTop > 0) {
            const place = places.get(grid.dnKeep.key);
            if (place && place.identity === grid.dnKeep.identity) state.held = place;
        }
        state.size = size;
        state.width = width;
        if (state.held) grid.dnRestore = state.held;

        if (grid.dnRestore) putPlaceBack(state, view);
        followEnd(state);

        let first = -1, last = -1, nearFirst = -1, nearLast = -1, firstTile = null, lastTile = null, tiles = 0;
        for (const block of grid.querySelectorAll('.sgrid-block')) {
            // A near block has no box of its own (display: contents): it reaches from its first tile to its last. On a masonry wall it has
            // one, and its last tile is seldom its lowest.
            const near = block.classList.contains('near') && block.firstElementChild;
            const byTiles = near && !masonry;
            const top = (byTiles ? block.firstElementChild : block).getBoundingClientRect().top;
            const bottom = (byTiles ? block.lastElementChild : block).getBoundingClientRect().bottom;
            const index = Number(block.dataset.b);
            if (near) {
                if (nearFirst < 0) nearFirst = index;
                nearLast = index;
                firstTile ??= block.firstElementChild;
                lastTile = block.lastElementChild;
                tiles += block.childElementCount;
            }

            // Drawn from two screens away, dropped from three: a block at the edge does not flip back and forth.
            const reach = height * (near ? 3 : 2);
            if (bottom >= view.top - reach && top <= view.bottom + reach) {
                if (first < 0) first = index;
                last = index;
            }
        }
        if (first < 0) return;

        noteRows(state);
        // The rows may have moved the end once more: the next check looks at what is near it.
        if (followEnd(state)) askCheck(state);
        if (grid.dnKeep && !grid.dnRestore && !state.held) notePlace(grid, view);

        // C# knows the heights of a masonry wall, and needs the width instead.
        const gap = parseFloat(getComputedStyle(grid).rowGap) || 0;
        const perItem = tiles === 0 || masonry ? 0
            : (lastTile.getBoundingClientRect().bottom - firstTile.getBoundingClientRect().top + gap) / tiles;

        // What was asked for last; after a render, what is really drawn.
        const now = state.sent || { first: nearFirst, last: nearLast };
        const sameHeight = Math.abs(perItem - state.perItem) <= state.perItem * 0.02;
        const sameWidth = !masonry || width === state.sentWidth;
        if (first === now.first && last === now.last && sameHeight && sameWidth) return;

        state.sent = { first, last };
        state.perItem = perItem;
        state.sentWidth = width;
        // With the number of the cut the blocks are of: by the time this arrives the list may be cut elsewhere, and then nobody takes
        // it; windowGridRendered asks for the next look. Refused when the grid went meanwhile: nothing is left to draw then.
        state.dotNetRef.invokeMethodAsync('NearAsync', Number(grid.dataset.cut), first, last, perItem, width).catch(() => { });
    };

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
                    // the box is not carried over to the version the page moves to. That is about a field
                    // that is saved when it is left. Not left are those that hold nothing unsaved: the
                    // search box, which belongs to no page and whose list follows the mode; the Gallery's
                    // box over its list of tags, which narrows with every key; and any checkbox, which has
                    // said its change already. Their focus is still needed: Esc closes the Tags panel only
                    // from inside it, and its rows are checkboxes (#83).
                    const active = document.activeElement;
                    if (active && (active.tagName === 'TEXTAREA' || active.tagName === 'INPUT')
                        && !active.matches('.app-search-input, .ga-tags-text, [type="checkbox"]')) {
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

        // What had the focus is gone from the page (the star of a tile that left the Gallery's grid, #77), and the keys would reach
        // nobody. Nothing happens when the user has gone somewhere else meanwhile.
        focusIfNone(element) {
            const focused = document.activeElement;
            if (element && (!focused || focused === document.body)) element.focus({ preventScroll: true });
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

        // A windowed grid (#74): from here on it is told which of its blocks are near the view.
        windowGrid(grid, dotNetRef) {
            if (!grid || windowedGrids.has(grid)) return;
            const scroller = scrollerOf(grid);
            const state = { grid, scroller, dotNetRef, perItem: 0, sent: null, frame: 0, rows: new Set(), kind: '', atEnd: false, end: 0, held: null };
            state.ask = () => askCheck(state);
            state.source = scroller === document.scrollingElement ? document : scroller;
            state.source.addEventListener('scroll', state.ask, { passive: true });

            // The browser glides to where the end was when the key was pressed, and stops there although it has moved meanwhile.
            // So End jumps, and followEnd keeps the grid there.
            state.toEnd = e => {
                if (e.key !== 'End' || e.shiftKey || e.altKey || e.metaKey) return;
                e.preventDefault();
                scroller.scrollTop = scroller.scrollHeight;
                grid.dnRestore = null;
                state.atEnd = scroller.scrollTop > 0;
            };
            grid.addEventListener('keydown', state.toEnd);

            // The user scrolls, or is about to: no tile is held any more.
            state.letGo = () => { state.held = null; };
            for (const name of ['wheel', 'pointerdown', 'keydown']) state.source.addEventListener(name, state.letGo, { passive: true });
            state.sizes = new ResizeObserver(() => {
                // At once, before the new width is painted.
                noteRows(state);
                state.ask();
            });
            state.sizes.observe(grid);

            // A masonry wall that starts anew (StartsAnew) starts at its top: at once, before anything is measured or painted. Until keepScroll
            // says so too the grid would still be at its old place, and that would be drawn again.
            state.anew = grid.dataset.anew;
            state.starts = new MutationObserver(() => {
                const anew = grid.dataset.anew;
                if (!anew || anew === state.anew) return;
                state.anew = anew;
                state.held = null;
                state.atEnd = false;
                grid.dnRestore = null;
                scroller.scrollTop = 0;
                state.ask();
            });
            state.starts.observe(grid, { attributes: true, attributeFilter: ['data-anew'] });
            if (scroller !== grid) state.sizes.observe(scroller);
            windowedGrids.set(grid, state);
            state.ask();
        },

        // It drew other blocks, or was given other items: what was measured is no longer true.
        windowGridRendered(grid) {
            const state = windowedGrids.get(grid);
            if (!state) return;
            state.sent = null;
            state.ask();
        },

        unwindowGrid(grid) {
            const state = windowedGrids.get(grid);
            if (!state) return;
            windowedGrids.delete(grid);
            state.source.removeEventListener('scroll', state.ask);
            grid.removeEventListener('keydown', state.toEnd);
            for (const name of ['wheel', 'pointerdown', 'keydown']) state.source.removeEventListener(name, state.letGo);
            state.sizes.disconnect();
            state.starts.disconnect();
            if (state.frame) cancelAnimationFrame(state.frame);
        },

        // The tile of the item with this place in the list, in a windowed grid: only some tiles are there to count.
        scrollToTileAt(grid, index) {
            const tile = grid && grid.querySelector(`.sgrid-tile[data-i="${index}"]`);
            if (!tile) return;
            const state = windowedGrids.get(grid);
            if (state) {
                state.atEnd = false;
                state.held = null;
            }
            tile.scrollIntoView({ block: 'center' });
        },

        // The console's lines (#99): new ones are followed only while the list is at its end. Opened details are brought into view, and the
        // list is at its end after that, or it is not: a long one must not be pushed away by the next line. Anything else that changes in the
        // rows (the switch to SFW mode takes the details and their buttons away) moves nothing: the browser holds the first row in view.
        followEnd(list) {
            if (!list || list.dnFollows) return;
            list.dnFollows = true;
            const isAtEnd = () => list.scrollHeight - list.scrollTop - list.clientHeight < 8;
            let atEnd = true;
            const follow = () => { if (atEnd) list.scrollTop = list.scrollHeight; };
            list.addEventListener('scroll', () => { atEnd = isAtEnd(); }, { passive: true });
            new MutationObserver(changes => {
                const opened = changes.flatMap(c => [...c.addedNodes]).find(n => n.classList && n.classList.contains('con-detail'));
                if (opened && opened.parentElement) {
                    opened.parentElement.scrollIntoView({ block: 'nearest' });
                    atEnd = isAtEnd();
                    return;
                }

                // Cleared, never full, or shorter by now: there is no scrolling that would say it.
                if (isAtEnd()) atEnd = true;
                follow();
            }).observe(list, { childList: true, subtree: true });
            new ResizeObserver(follow).observe(list);
            follow();
        },

        // A list that keeps its place when its page is left and opened again in the same window (Browse Civitai, #44):
        // the place is noted on every scroll and put back when the list is shown again. Per window, as the page's state.
        // A place belongs to one list (`identity`, the page's search): another list starts at its top and replaces it, so
        // an old search's place is never put onto a new one. One listener per element, whatever the calls.
        keepScroll(element, key, identity) {
            if (!element) return;
            const place = places.get(key);

            // A windowed grid (#74): its checks note the place and put it back.
            if (element.querySelector(':scope .sgrid-block')) {
                element.dnKeep = { key, identity };
                element.dnRestore = place && place.identity === identity ? place : null;
                if (!element.dnRestore) element.scrollTop = 0;
                const state = windowedGrids.get(element);
                if (state) {
                    state.atEnd = false;
                    state.held = null;
                    state.ask();
                }
                return;
            }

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
