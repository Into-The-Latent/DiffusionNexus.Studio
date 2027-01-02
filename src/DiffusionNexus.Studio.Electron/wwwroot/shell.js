// The shell's only JavaScript, keys that work from anywhere in the app:
//   Ctrl K (Cmd K)               goes into the search box;
//   Ctrl Shift N (Cmd Shift N)   flips the SFW / NSFW mode, also inside a text box (no "N" is typed).
//                                Held down, it flips once, not at key-repeat rate.
//   Ctrl A inside a selectable grid only stops the browser from selecting the page's text; the grid
//                                itself (C#) selects all its tiles;
//   End inside a windowed grid   jumps to its last tile (windowGrid).
// And what C# cannot do: scroll a marked row or a tile into view, keep a list's place, follow the console's end, hold the caption box with the cursor
// where it is while captions arrive above it (holdPlace), find out which files were dropped, lay the Image Comparer's two pictures over each other under
// the mouse (compareStage), and let its bar hide itself (compareTray).
// MainLayout registers itself once its first interactive render is done and unregisters on dispose.
window.dnShell = (() => {
    let handler = null;
    let focusHandler = null;

    // The Image Comparer's rows of tiles (compareRow): what lets go of each.
    const compareRows = new Map();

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

    // ---------- the Image Comparer's stage (#113) ----------

    // By their root (.cmp). C# draws the pictures and says how (data-view, data-fit, data-blurred); where they lie is written here.
    const stages = new Map();

    // Zoom, place and slider by the stage's data-keep: they stay for the next pair, and for the way back to the page. The place is how far the
    // picture is moved from the middle, in parts of its own size, so that the same spot stays in view at any size.
    const compared = new Map();
    const startOfStage = () => ({ zoom: 1, x: 0, y: 0, slider: 50 });

    const between = (value, low, high) => Math.max(low, Math.min(high, value));
    const isDrawn = img => img && img.naturalWidth > 0;

    // Everything there is to know of a layer to place it; null while none of its pictures is loaded, or the stage has no room.
    const measureLayer = (state, layer) => {
        const imgs = ['before', 'after'].map(side => layer.querySelector(`.cmp-half.${side} img`));
        const [before, after] = imgs.map(img => (isDrawn(img) ? img : null));
        if ((!before && !after) || !state.stage.clientWidth || !state.stage.clientHeight) return null;

        // The picture with more pixels is the frame; After when they are equal.
        const pixels = img => (img ? img.naturalWidth * img.naturalHeight : 0);
        const frame = pixels(before) > pixels(after) ? before : after;
        const [fw, fh] = [frame.naturalWidth, frame.naturalHeight];
        const isSide = layer.dataset.view === 'side';
        const isBlurred = layer.hasAttribute('data-blurred');
        const full = state.stage.clientWidth;
        const [width, height] = [isSide ? full / 2 : full, state.stage.clientHeight];
        const fit = Math.min(width / fw, height / fh);
        const chosen = isBlurred ? 'fit' : state.stage.dataset.fit;
        const start = chosen === 'one' ? 1 / devicePixelRatio : chosen === 'fill' ? Math.max(width / fw, height / fh) : fit;

        // From a tenth of Fit to ten times its own pixels, or where it starts when that is beyond.
        const [least, most] = [Math.min(fit * 0.1, start), Math.max(10 / devicePixelRatio, start)];
        const scale = isBlurred ? start : between(start * state.kept.zoom, least, most);
        const [w, h] = [fw * scale, fh * scale];

        // Only as far as its edge is at the stage's edge.
        const limit = (value, size, room) => { const most = Math.max(0, (size - room) / 2); return between(value, -most, most); };
        const x = isBlurred ? 0 : limit(state.kept.x * w, w, width);
        const y = isBlurred ? 0 : limit(state.kept.y * h, h, height);
        return { imgs, fw, fh, isSide, isBlurred, full, width, height, start, least, most, scale, w, h, x, y };
    };

    const placeLayer = (state, layer) => {
        const m = measureLayer(state, layer);
        if (!m) return null;

        const at = m.full * state.kept.slider / 100;
        // Space is held: the picture of which less is to be seen, in full.
        const only = !state.other || m.isSide || m.isBlurred ? null : at < m.full / 2 ? 'before' : 'after';
        if (only) layer.dataset.only = only;
        else delete layer.dataset.only;

        m.imgs.forEach((img, index) => {
            const isAfter = index === 1;
            const half = layer.querySelector(`.cmp-half.${isAfter ? 'after' : 'before'}`);
            if (!half) return;
            const side = isAfter ? 'after' : 'before';
            const [left, width] = m.isSide ? [isAfter ? m.width : 0, m.width]
                : only ? [0, only === side ? m.full : 0]
                : isAfter ? [at, m.full - at] : [0, at];
            half.style.left = `${left}px`;
            half.style.width = `${width}px`;
            if (!isDrawn(img)) return;

            // It fills the frame when only rounding is between their proportions (StagePicture has the same limit), else it lies whole in its middle.
            const [ow, oh] = [img.naturalWidth, img.naturalHeight];
            const isSame = Math.abs(ow * m.fh / (oh * m.fw) - 1) <= 0.01;
            const own = Math.min(m.w / ow, m.h / oh);
            const [w, h] = isSame ? [m.w, m.h] : [ow * own, oh * own];
            img.style.width = `${w}px`;
            img.style.height = `${h}px`;
            img.style.left = `${(m.width - w) / 2 + m.x - (m.isSide ? 0 : left)}px`;
            img.style.top = `${(m.height - h) / 2 + m.y}px`;
        });

        const line = layer.querySelector('.cmp-line');
        if (line) line.style.left = `${at}px`;
        return m;
    };

    // Only when it is something else: the stage's classes are watched (listenToStage).
    const mark = (element, name, isSet) => {
        if (element.classList.contains(name) !== isSet) element.classList.toggle(name, isSet);
    };

    // The layer the user sees; the other one only waits.
    const shownLayer = state => state.stage.querySelector('.cmp-layer.shown');

    const placeStage = state => {
        for (const layer of state.stage.querySelectorAll('.cmp-layer.waiting')) placeLayer(state, layer);
        const shown = shownLayer(state);
        const m = shown && placeLayer(state, shown);
        mark(state.stage, 'can-pan', Boolean(m) && !m.isBlurred && (m.w > m.width + 1 || m.h > m.height + 1));
        const zoom = state.root.querySelector('.cmp-zoom');
        const text = m && !m.isBlurred ? `${Math.round(m.scale * devicePixelRatio * 100)} %` : '';
        if (zoom && zoom.textContent !== text) zoom.textContent = text;
        return m;
    };

    // What the user can move now; null while nothing is there, and of a blurred pair.
    const movable = state => {
        const shown = shownLayer(state);
        const m = shown && measureLayer(state, shown);
        return m && !m.isBlurred ? m : null;
    };

    // After the user moved it: what is remembered is where the picture lies, not how far beyond the edge he went.
    const moveStage = (state, x, y) => {
        Object.assign(state.kept, { x, y });
        const m = placeStage(state);
        if (m) Object.assign(state.kept, { x: m.x / m.w, y: m.y / m.h });
    };

    // The point (x, y) of the stage stays where it is. Without one, the middle.
    const zoomStage = (state, factor, x, y) => {
        const m = movable(state);
        if (!m) return;
        const scale = between(m.scale * factor, m.least, m.most);
        const by = scale / m.scale;
        const dx = (x === undefined ? m.width / 2 : x % m.width) - m.width / 2 - m.x;
        const dy = (y === undefined ? m.height / 2 : y) - m.height / 2 - m.y;
        state.kept.zoom = scale / m.start;
        moveStage(state, (m.x - dx * (by - 1)) / (m.w * by), (m.y - dy * (by - 1)) / (m.h * by));
    };

    const resetStage = state => {
        Object.assign(state.kept, startOfStage());
        placeStage(state);
    };

    // The page's own controls: its buttons in the header are outside of it.
    const comparerPart = element => element && element.closest && element.closest('.cmp-page, .cmp-head');

    const listenToStage = state => {
        const { root, stage } = state;
        const tell = key => state.dotNetRef.invokeMethodAsync('Key', key).catch(() => { });
        const on = (target, name, listener, options) => {
            target.addEventListener(name, listener, options);
            state.undo.push(() => target.removeEventListener(name, listener, options));
        };

        // ---------- the mouse ----------
        let drag = null;
        const toSlider = e => {
            const { left, width } = stage.getBoundingClientRect();
            state.kept.slider = between((e.clientX - left) / width * 100, 0, 100);
            placeStage(state);
        };
        on(stage, 'wheel', e => {
            if (!movable(state)) return;
            e.preventDefault();
            const { left, top } = stage.getBoundingClientRect();
            // One notch of a wheel is 100 and zooms by 15 %; a touch pad sends many small ones.
            const delta = between(e.deltaY * (e.deltaMode === 1 ? 33 : 1), -300, 300);
            zoomStage(state, Math.exp(-delta * 0.0014), e.clientX - left, e.clientY - top);
        }, { passive: false });
        on(stage, 'pointerdown', e => {
            if (drag || e.button > 1 || e.target.closest('button, a, input, select, .cmp-rest')) return;
            const m = movable(state);
            if (!m) return;
            const isPan = e.button === 1 || m.isSide || (stage.classList.contains('can-pan') && !e.target.classList.contains('cmp-line'));
            drag = { isPan, id: e.pointerId, button: e.button, x: e.clientX, y: e.clientY, px: m.x, py: m.y, moved: false, canClick: !m.isSide && e.button === 0 };
            stage.setPointerCapture(e.pointerId);
            if (!isPan) toSlider(e);
        });
        on(stage, 'pointermove', e => {
            if (!drag || e.pointerId !== drag.id) return;
            const [dx, dy] = [e.clientX - drag.x, e.clientY - drag.y];
            if (Math.abs(dx) + Math.abs(dy) > 3) drag.moved = true;
            if (!drag.isPan) {
                toSlider(e);
                return;
            }
            const m = drag.moved && movable(state);
            if (!m) return;
            mark(stage, 'is-panning', true);
            moveStage(state, (drag.px + dx) / m.w, (drag.py + dy) / m.h);
        });
        const endDrag = e => {
            if (!drag || e.pointerId !== drag.id) return;
            // A click on a picture that could be moved puts the slider there.
            const isClick = e.type === 'pointerup' && drag.isPan && !drag.moved && drag.canClick;
            drag = null;
            mark(stage, 'is-panning', false);
            if (isClick) toSlider(e);
        };
        for (const name of ['pointerup', 'pointercancel', 'lostpointercapture']) on(stage, name, endDrag);
        // The middle button moves the picture; the browser would start to scroll.
        on(stage, 'mousedown', e => { if (e.button === 1) e.preventDefault(); });
        // Another fit, and the same one again, starts without a zoom.
        on(root, 'click', e => {
            if (!e.target.closest('.cmp-fit button')) return;
            Object.assign(state.kept, { zoom: 1, x: 0, y: 0 });
            placeStage(state);
        });

        // ---------- the keys ----------
        // They step through the pairs wherever the user clicked last on the page: a button that is clicked does not keep the focus, and neither does a list
        // that was opened with the mouse. One that was reached with Tab does. The shell's own controls keep it, and have no use for these keys: the menu's
        // link that led here, the button that folds the menu, the content mode.
        const shellPart = element => element.closest('nav.pane, .lead, .mode-wrap');
        on(document, 'mousedown', e => {
            if (!comparerPart(e.target)) {
                const button = e.target.closest && e.target.closest('button');
                if (button) button.dnByMouse = true;
                return;
            }

            const list = e.target.closest('select');
            if (list) list.dnByMouse = true;
            if (list || !e.target.closest('button')) return;
            e.preventDefault();
            if (document.activeElement && document.activeElement !== document.body) document.activeElement.blur();
        });
        on(document, 'change', e => {
            if (e.target.dnByMouse && comparerPart(e.target)) e.target.blur();
        });
        on(document, 'focusout', e => { e.target.dnByMouse = false; });

        const other = isHeld => {
            if (state.other === isHeld) return;
            state.other = isHeld;
            placeStage(state);
        };
        on(document, 'keydown', e => {
            if (e.ctrlKey || e.altKey || e.metaKey || e.defaultPrevented) return;
            const focused = document.activeElement;
            const isFree = !focused || focused === document.body;
            if (!isFree && !comparerPart(focused) && !shellPart(focused)) return;
            if (!isFree && focused.matches('input, textarea, [contenteditable]')) return;
            if (!isFree && focused.tagName === 'SELECT') {
                // Its list was closed without another choice: the arrows would change the source.
                if (!focused.dnByMouse || (e.key !== 'ArrowLeft' && e.key !== 'ArrowRight')) return;
                focused.blur();
            }

            switch (e.key) {
                case 'ArrowLeft': case 'ArrowRight': case 'Home': case 'End': tell(e.key); break;
                case 'x': case 'X': if (!e.repeat) tell('x'); break;
                case '+': case '=': zoomStage(state, 1.25); break;
                case '-': zoomStage(state, 0.8); break;
                case '0': resetStage(state); tell('0'); break;
                case ' ':
                    // On a button that was reached with Tab it is that button's.
                    if (!isFree && focused.matches('button') && !focused.dnByMouse) return;
                    other(true);
                    break;
                default: return;
            }
            e.preventDefault();
        });
        on(document, 'keyup', e => { if (e.key === ' ') other(false); });
        on(window, 'blur', () => other(false));

        // ---------- what changes the place ----------
        const place = () => placeStage(state);
        // Told in the same task as the markup, so nothing is painted before it lies where it belongs.
        const drawn = new MutationObserver(place);
        drawn.observe(stage, { childList: true, subtree: true, attributes: true, attributeFilter: ['class', 'data-view', 'data-fit', 'data-blurred'] });
        const sizes = new ResizeObserver(place);
        sizes.observe(stage);
        state.undo.push(() => drawn.disconnect(), () => sizes.disconnect());
        // Not bubbling, so heard on the way down.
        on(stage, 'load', place, true);
        // Another screen may have other pixels.
        on(window, 'resize', place);
    };

    // ---------- the comparer's bar that hides itself (#113) ----------
    // It opens a moment after the mouse came to the lower edge, so that one passing by does not open it, and stays a little longer than the mouse, which may leave it
    // by mistake. data-open and --cmp-rise are written here alone.
    const trays = new Map();
    const trayOpensAfter = 120, trayClosesAfter = 400, trayAskedForStays = 1500;

    const listenToTray = root => {
        const area = root.closest('.cmp-content'), strip = root.querySelector('.cmp-strip');
        const undo = [];
        const on = (target, name, listener) => {
            target.addEventListener(name, listener);
            undo.push(() => target.removeEventListener(name, listener));
        };

        let timer = 0, wanted = false;
        // The mouse, or the finger that tapped last, is at it. And when the user asked for it with one of the tools: 0 once the mouse or the keys have been at it since.
        let isAtIt = false, askedAt = 0;
        const isOpen = () => root.hasAttribute('data-open');
        // How far the tools go up: they stand on the bar.
        const measure = () => area.style.setProperty('--cmp-rise', `${Math.max(0, strip.offsetHeight - root.offsetHeight)}px`);
        const set = open => {
            clearTimeout(timer);
            wanted = open;
            askedAt = 0;
            measure();
            root.toggleAttribute('data-open', open);
        };
        const want = (open, after) => {
            if (wanted === open) return;
            wanted = open;
            clearTimeout(timer);
            if (isOpen() !== open) timer = setTimeout(() => set(open), after);
        };

        // The bar's edge and what is below it, the window's footer too: a mouse that is thrown to the lower edge ends there. The console between the two is not
        // meant. While the bar is open, the tools above it count as well: they went up with it.
        const isNear = e => {
            if (!e.target.closest || !e.target.closest('.cmp-content, .footer')) return false;
            const box = area.getBoundingClientRect(), footer = document.querySelector('.footer');
            if (e.clientX < box.left || e.clientX > box.right) return false;
            if (e.clientY > box.bottom && !(footer && Math.abs(footer.getBoundingClientRect().top - box.bottom) < 2)) return false;
            const upper = isOpen() && area.querySelector('.cmp-tools') || root;
            return e.clientY >= upper.getBoundingClientRect().top;
        };
        // Whoever came with Tab is in it without a mouse.
        const hasKeys = () => !!root.querySelector(':focus-visible');
        // "Pairs" has one row where "All pictures" has two: the tools drop away from under the mouse that clicked, and it needs the time to follow them.
        const leave = () => want(false, askedAt ? trayAskedForStays : trayClosesAfter);
        const ask = () => {
            set(true);
            askedAt = performance.now();
        };

        on(document, 'pointermove', e => {
            // Something is being dragged: the slider, the picture, the bar's scroll box.
            if (e.pointerType === 'touch' || e.buttons) return;
            isAtIt = isNear(e);
            // Not while the tools are still on their way.
            if (isAtIt && performance.now() - askedAt > 300) askedAt = 0;
            if (isAtIt || hasKeys()) want(true, trayOpensAfter);
            else leave();
        });
        on(document.documentElement, 'pointerleave', e => {
            // A finger that is lifted leaves as well; what it tapped is still meant.
            if (e.pointerType === 'touch') return;
            isAtIt = false;
            if (!hasKeys()) leave();
        });
        on(document, 'pointerdown', e => {
            isAtIt = isNear(e);
            if (isOpen() && !isAtIt) set(false);
        });
        on(root.querySelector('.cmp-grip'), 'click', () => set(true));
        // The focus opens and closes it for the keys alone: the stage takes it from whatever is clicked with the mouse.
        on(document, 'focusin', e => {
            if (root.contains(e.target)) {
                if (e.target.matches(':focus-visible')) set(true);
            } else if (isOpen() && !isAtIt && !e.target.closest('.cmp-tools')) {
                leave();
            }
        });
        on(root, 'focusout', e => { if (!isAtIt && !root.contains(e.relatedTarget)) leave(); });

        // Two rows are higher than one.
        const sizes = new ResizeObserver(measure);
        sizes.observe(strip);
        undo.push(() => {
            clearTimeout(timer);
            sizes.disconnect();
            area.style.removeProperty('--cmp-rise');
        });
        return { ask, undo };
    };

    const dropAreas = new Map();
    const dialogs = new Map();

    // Where Tab stops in a dialog. A group of radios is one stop, the chosen one: with the others in the list, Shift+Tab from the third of them went out of
    // the dialog, and the next key changed the page behind it (#164).
    const stopsOf = dialog => {
        const all = Array.from(dialog.querySelectorAll('input,select,textarea,button')).filter(e => !e.disabled && e.offsetParent !== null);
        return all.filter(e => e.type !== 'radio' || e.checked || !all.some(o => o.type === 'radio' && o.checked && o.name === e.name));
    };

    return {
        // Files dropped on the element go to the component's Dropped(paths). The class "drag-over" marks the element while
        // files are over it; counted, because every child sends its own enter and leave. An area with data-drop-right has two
        // halves (#113): "drag-left" and "drag-right" say which one the files are over, and the drop says it too.
        registerDrop(element, dotNetRef) {
            if (!element) return;
            let depth = 0, right = false;
            const isRight = e => {
                if (!element.hasAttribute('data-drop-right')) return false;
                const { left, width } = element.getBoundingClientRect();
                return e.clientX > left + width / 2;
            };
            const mark = () => {
                element.classList.toggle('drag-over', depth > 0);
                element.classList.toggle('drag-left', depth > 0 && !right);
                element.classList.toggle('drag-right', depth > 0 && right);
            };
            const listeners = {
                dragenter: e => { if (hasFiles(e)) { depth++; right = isRight(e); mark(); } },
                dragover: e => { if (hasFiles(e) && isRight(e) !== right) { right = !right; mark(); } },
                dragleave: e => { if (hasFiles(e)) { depth = Math.max(0, depth - 1); mark(); } },
                drop: async e => {
                    const onRight = isRight(e);
                    depth = 0;
                    mark();
                    if (!hasFiles(e)) return;
                    const paths = Array.from(e.dataTransfer.files).map(pathOf).filter(p => p);

                    // In parts: one message to .NET holds 32 KB, and a bigger one ends the connection. The last part says
                    // that the drop is complete.
                    let part = [], size = 0;
                    for (const path of paths) {
                        if (size + path.length > 6000 && part.length > 0) {
                            await dotNetRef.invokeMethodAsync('Dropped', part, false, onRight);
                            part = [];
                            size = 0;
                        }
                        part.push(path);
                        size += path.length;
                    }
                    await dotNetRef.invokeMethodAsync('Dropped', part, true, onRight);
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
            dialog.addEventListener('keydown', e => {
                if (e.key !== 'Tab') return;
                const all = stopsOf(dialog);
                if (all.length === 0) return;
                const active = document.activeElement;
                const at = all.indexOf(active);

                // A list that scrolls has the focus: Chromium makes it a stop of its own. The browser knows the way on, as long as there is a field there.
                const way = e.shiftKey ? Node.DOCUMENT_POSITION_PRECEDING : Node.DOCUMENT_POSITION_FOLLOWING;
                if (at < 0 && active !== dialog && dialog.contains(active) && all.some(f => active.compareDocumentPosition(f) & way)) return;
                if (e.shiftKey ? at <= 0 : at < 0 || at === all.length - 1) {
                    e.preventDefault();
                    all[e.shiftKey ? all.length - 1 : 0].focus();
                }
            });
            dialogs.set(dialog, before);

            // The browser drops the focus of an element that goes, and then neither Esc nor Tab reaches the dialog (#166). Not into a field: nobody asked for one.
            const watch = new MutationObserver(() => {
                const focused = document.activeElement;
                if (!dialogs.has(dialog)) watch.disconnect();
                else if ((!focused || focused === document.body) && [...dialogs.keys()].pop() === dialog) dialog.focus({ preventScroll: true });
            });
            watch.observe(dialog, { childList: true, subtree: true });
            const first = stopsOf(dialog)[0] || dialog;
            first.focus();

            // A name that is only proposed is written over, not added to.
            if (first.hasAttribute('data-select')) first.select();
        },

        // An open dialog went busy, and the button that had the focus went with it: its first field gets the focus, or the
        // dialog itself. (Mostly openDialog's watch was faster, and the dialog has it.) Nothing happens while the focus is inside.
        keepDialogFocus(dialog) {
            if (!dialog || dialog.contains(document.activeElement)) return;
            (stopsOf(dialog)[0] || dialog).focus();
        },

        scrollIntoView(element) {
            if (element) element.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        },

        // To the top of its list, whatever of it can be seen already (#220).
        scrollToTop(element) {
            if (element) element.scrollIntoView({ block: 'start', inline: 'nearest' });
        },

        // What had the focus is gone from the page (the star of a tile that left the Gallery's grid, #77), and the keys would reach
        // nobody. Nothing happens when the user has gone somewhere else meanwhile.
        focusIfNone(element) {
            const focused = document.activeElement;
            if (element && (!focused || focused === document.body)) element.focus({ preventScroll: true });
        },

        // Says by its return that there is a browser behind the page, and that the question before Studio closes can be seen (#191). A video in full screen lies
        // above every dialog, so it has to go first.
        async answers() {
            if (!document.fullscreenElement) return;
            await document.exitFullscreen();
            const dialog = [...dialogs.keys()].pop();
            if (dialog && !dialog.contains(document.activeElement)) (stopsOf(dialog)[0] || dialog).focus();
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
            }).observe(list, { childList: true, subtree: true, characterData: true });
            new ResizeObserver(follow).observe(list);
            follow();
        },

        // A list whose rows get higher by themselves (#163: captions that arrive, above the one the user is at). What he is at stays where it is on
        // the screen: the text box with the cursor, else the row under the mouse, where his next click goes. The browser's own holding does nothing
        // at the top of a list and does not know where the cursor is; with neither of the two in view the list is left to it.
        // Inner: what holds the rows, when other things scroll with them (the Check step, #220).
        holdPlace(list, inner) {
            if (!list || list.dnHolds) return;
            list.dnHolds = true;
            const holder = inner || list;
            // What is held, where its upper edge belongs on the screen, and how far that may lie above the list's own one.
            let held = null, top = 0, above = 0;
            let mouse = null, pressed = null, scrolled = list.scrollTop, moving = 0, isTyped = false;

            // By its place, not by what is on top there: a window that lies over the list goes, and nothing tells of the mouse then. Between two rows it is the next one.
            const rowAt = ({ x, y }) => {
                const view = list.getBoundingClientRect(), rows = holder.children;
                if (x < view.left || x >= view.right || y < view.top || y >= view.bottom) return null;
                if (inner && y < inner.getBoundingClientRect().top) return null;
                let [from, to] = [0, rows.length];
                while (from < to) {
                    const middle = (from + to) >> 1;
                    if (rows[middle].getBoundingClientRect().bottom > y) to = middle;
                    else from = middle + 1;
                }
                return rows[from];
            };
            const pick = () => {
                // Whoever writes the place ends a scroll that still glides.
                if (moving) return;
                const view = list.getBoundingClientRect();
                const box = document.activeElement;
                const at = box && box.tagName === 'TEXTAREA' && list.contains(box) ? box.getBoundingClientRect() : null;
                // Where a mouse button is down something is pulled, a box by its corner: that has to stay under the mouse.
                const next = pressed && pressed.isConnected ? pressed : at && at.bottom > view.top && at.top < view.bottom ? box : (mouse && rowAt(mouse)) || null;
                if (next === held) return;
                held = next;
                // Two that hold would move the list twice as far.
                list.style.overflowAnchor = held ? 'none' : '';
                if (!held) return;
                top = held.getBoundingClientRect().top;
                above = Math.min(0, top - view.top);
            };
            const settle = () => {
                if (held && !held.isConnected) {
                    held = null;
                    pick();
                    return;
                }

                if (!held) return;
                // The list itself may begin lower by now (the bar of a run): nothing is pushed up behind what is above it.
                const aim = Math.max(top, list.getBoundingClientRect().top + above);
                const by = held.getBoundingClientRect().top - aim;
                // Less than a point is left and not forgotten, or it would add up.
                if (Math.abs(by) < 1) return;
                list.scrollTop += by;
                scrolled = list.scrollTop;
                const now = held.getBoundingClientRect().top;
                // The list could not follow: it is at its top or its end.
                if (Math.abs(now - aim) >= 1) top = now;
            };
            // Somebody scrolls: until it rests the list is the browser's.
            const isScrolled = () => {
                if (list.scrollTop === scrolled) return false;
                // The list is too short for its place by now (a shorter caption near its end), and the browser has put it to its new end: nobody has scrolled.
                const end = list.scrollHeight - list.clientHeight;
                const isCut = scrolled > end && list.scrollTop >= end - 1;
                scrolled = list.scrollTop;
                if (isCut) return false;

                held = null;
                list.style.overflowAnchor = '';
                // The browser has brought the cursor of somebody who types into view. That is over at once.
                if (isTyped && !moving) {
                    isTyped = false;
                    pick();
                    return true;
                }

                clearTimeout(moving);
                moving = setTimeout(() => { moving = 0; pick(); }, 150);
                return true;
            };
            // The mouse and the focus are told before the sizes are, so what has grown since comes first. They are told before the scrolling, too, which is
            // over by then: taken for something that has grown, the wheel would be undone, and so would be what Tab has brought into view.
            const look = () => {
                if (isScrolled()) return;
                settle();
                pick();
            };

            list.addEventListener('scroll', isScrolled, { passive: true });
            list.addEventListener('focusin', look);
            list.addEventListener('focusout', look);
            list.addEventListener('input', () => { isTyped = true; });
            list.addEventListener('pointerdown', e => {
                let row = e.target;
                while (row && row.parentElement !== holder) row = row.parentElement;
                pressed = row;
                look();
            });
            // On the whole page, or a mouse that rests where a window over the list was closed is not known. Until the list has gone.
            const onMouse = e => {
                if (!list.isConnected) {
                    for (const name of ['pointermove', 'pointerup']) document.removeEventListener(name, onMouse);
                    return;
                }

                mouse = { x: e.clientX, y: e.clientY };
                if (!e.buttons) pressed = null;
                look();
            };
            for (const name of ['pointermove', 'pointerup']) document.addEventListener(name, onMouse, { passive: true });

            const sizes = new ResizeObserver(settle);
            sizes.observe(list);
            for (const row of holder.children) sizes.observe(row);
            new MutationObserver(changes => {
                for (const change of changes) {
                    for (const row of change.removedNodes) if (row.nodeType === 1) sizes.unobserve(row);
                    for (const row of change.addedNodes) if (row.nodeType === 1) sizes.observe(row);
                }

                look();
            }).observe(holder, { childList: true });
            pick();
        },

        // The Image Comparer's stage (#113): from here on its pictures lie where they belong, and the mouse and the keys move them.
        compareStage(root, dotNetRef) {
            const stage = root && root.querySelector('.cmp-stage');
            if (!stage || stages.has(root)) return;
            const key = root.dataset.keep || '';
            if (!compared.has(key)) compared.set(key, startOfStage());
            const state = { root, stage, dotNetRef, kept: compared.get(key), other: false, undo: [] };
            stages.set(root, state);
            listenToStage(state);
            placeStage(state);
        },

        uncompareStage(root) {
            const state = stages.get(root);
            if (!state) return;
            stages.delete(root);
            for (const undo of state.undo) undo();
        },

        // The same for whatever is kept under this name, by whoever put it on the stage and took it away again: the stage may be another one by now.
        compareForget(key) {
            const kept = compared.get(key);
            if (!kept) return;
            Object.assign(kept, startOfStage());
            for (const state of stages.values()) if (state.kept === kept) placeStage(state);
        },

        compareReset(root) {
            const state = stages.get(root);
            if (state) resetStage(state);
        },

        // The Image Comparer's bar that hides itself (#113): from here on the mouse opens and closes it.
        compareTray(root) {
            if (root && root.closest('.cmp-content') && !trays.has(root)) trays.set(root, listenToTray(root));
        },

        // The user asked for what is in it.
        compareTrayOpen(root) {
            const tray = trays.get(root);
            if (tray) tray.ask();
        },

        uncompareTray(root) {
            const tray = trays.get(root);
            if (!tray) return;
            trays.delete(root);
            for (const undo of tray.undo) undo();
        },

        // A row of tiles of one width (#113): C# draws those near the view and hears of the view only when others are near. A row has
        // nowhere to go but sideways, so the mouse wheel does that.
        compareRow(root, dotNetRef) {
            if (!root || compareRows.has(root)) return;
            const pitch = Number(root.dataset.pitch);
            let first = -1, count = 0, frame = 0;
            const check = () => {
                frame = 0;
                if (!compareRows.has(root) || root.clientWidth === 0) return;
                const nowFirst = Math.floor(root.scrollLeft / pitch), nowCount = Math.ceil(root.clientWidth / pitch) + 1;

                // One view's width is drawn on either side: half of it may go by.
                if (first >= 0 && nowCount <= count && Math.abs(nowFirst - first) * 2 <= count) return;
                first = nowFirst;
                count = nowCount;
                dotNetRef.invokeMethodAsync('Near', first, count).catch(() => { });
            };
            const ask = () => { if (!frame) frame = requestAnimationFrame(check); };
            const wheel = e => {
                if (!e.deltaY || e.ctrlKey || root.scrollWidth <= root.clientWidth) return;
                e.preventDefault();
                root.scrollLeft += e.deltaY;
            };
            const observer = new ResizeObserver(ask);
            root.addEventListener('scroll', ask);
            root.addEventListener('wheel', wheel, { passive: false });
            observer.observe(root);
            compareRows.set(root, () => {
                root.removeEventListener('scroll', ask);
                root.removeEventListener('wheel', wheel);
                observer.disconnect();
                cancelAnimationFrame(frame);
            });
            check();
        },

        uncompareRow(root) {
            const undo = compareRows.get(root);
            if (!undo) return;
            compareRows.delete(root);
            undo();
        },

        // The tile comes into view, and the one beside it, so that it is seen that the row goes on.
        compareRowTo(root, index) {
            if (!root) return;
            const pitch = Number(root.dataset.pitch), left = (index - 1) * pitch, right = (index + 2) * pitch;
            if (left < root.scrollLeft) root.scrollLeft = left;
            else if (right > root.scrollLeft + root.clientWidth) root.scrollLeft = right - root.clientWidth;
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
