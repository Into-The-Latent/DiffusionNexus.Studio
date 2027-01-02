// Run by HoldPlaceTests in plain Node: what stays where it is on the screen while the rows of a list get higher (dnShell.holdPlace in shell.js), with a
// stand-in for the page: rows one below the other, each with a text box 20 px below its top. Arguments: shell.js, and one JSON:
// { rows: [height], gap, top, height, scrollTop, watch, steps: [[what, ...]] }. Written out: where the watched row's top is after each step, on the screen.
// What the browser does by itself is in it only as far as it counts here: a scroll event comes with the next frame, and before the sizes are told; a list
// that has become too short for its place is scrolled back, which is told like any other scrolling; and the mouse is heard by the whole page.
const fs = require('fs');
const vm = require('vm');

const [script, asked] = process.argv.slice(2);
const { rows: heights, gap, top, height, scrollTop, watch, steps, head = 0 } = JSON.parse(asked);

const view = { top, height };
const observed = new Map();
const timers = new Map();
let sizes = null, children = null, last = 0, isScrolled = false, at = scrollTop;

class ResizeObserver {
    constructor(changed) { this.changed = changed; sizes = this; }
    observe(e) { observed.set(e, null); }
    unobserve(e) { observed.delete(e); }
}
class MutationObserver {
    constructor(changed) { this.changed = changed; children = this; }
    observe() { }
}

const listeners = {};
const body = { parentElement: null };
const heard = {};
const document = {
    body, activeElement: body,
    addEventListener: (name, handler) => { (heard[name] ??= new Set()).add(handler); },
    removeEventListener: (name, handler) => { heard[name]?.delete(handler); }
};
const rect = (from, size) => ({ left: 0, right: 500, top: from, bottom: from + size, height: size });
const contentTop = row => view.top - list.scrollTop + head + rows.slice(0, rows.indexOf(row)).reduce((sum, r) => sum + r.size + gap, 0);
const end = () => Math.max(0, head + rows.reduce((sum, r) => sum + r.size + gap, -gap) - view.height);
const list = {
    parentElement: body, style: {}, isConnected: true,
    get scrollHeight() { return end() + view.height; },
    get clientHeight() { return view.height; },
    get children() { return rows; },
    get scrollTop() { return Math.min(at, end()); },
    set scrollTop(value) {
        const before = at;
        at = Math.max(0, Math.min(end(), value));
        if (at !== before) isScrolled = true;
    },
    getBoundingClientRect: () => rect(view.top, view.height),
    contains: e => { for (; e; e = e.parentElement) if (e === list) return true; return false; },
    addEventListener: (name, handler) => { (listeners[name] ??= []).push(handler); }
};
// Other things above the rows that scroll with them: then the rows have a parent of their own.
const inner = head ? { parentElement: list, get children() { return rows; }, getBoundingClientRect: () => rect(view.top - list.scrollTop + head, 1) } : undefined;
const rowOf = size => {
    const row = { size, nodeType: 1, parentElement: inner || list, tagName: 'DIV', get isConnected() { return rows.includes(this); }, getBoundingClientRect() { return rect(contentTop(this), this.size); } };
    row.box = { parentElement: row, tagName: 'TEXTAREA', get isConnected() { return row.isConnected; }, getBoundingClientRect: () => rect(contentTop(row) + 20, row.size - 40) };
    return row;
};
const rows = heights.map(rowOf);

const say = (name, event = {}) => (listeners[name] || []).forEach(handler => handler(event));
const tell = (name, event) => (heard[name] || []).forEach(handler => handler(event));
const frame = () => {
    if (at > end()) { at = end(); isScrolled = true; }
    // One the sizes brought about comes with the next frame.
    for (let i = 0; i < 2; i++) {
        if (isScrolled) { isScrolled = false; say('scroll'); }
        let isOther = false;
        for (const [e, before] of observed) {
            const size = JSON.stringify([e.getBoundingClientRect().height]);
            if (size !== before) { observed.set(e, size); isOther = true; }
        }
        if (isOther) sizes.changed([], sizes);
    }
};

const window = { addEventListener() { } };
vm.runInNewContext(fs.readFileSync(script, 'utf8'), {
    window, document, console, Map, Array, Math, ResizeObserver, MutationObserver,
    setTimeout: run => { timers.set(++last, run); return last; }, clearTimeout: id => timers.delete(id)
});
window.dnShell.holdPlace(list, inner);
frame();

const acts = {
    frame,
    // In the page's own memory; nobody has drawn or measured it yet.
    grow: (row, by) => { rows[row].size += by; },
    focus: row => { document.activeElement = row === null ? body : rows[row].box; say(row === null ? 'focusout' : 'focusin'); },
    mouse: (y, buttons = 0) => tell('pointermove', { clientX: 10, clientY: y, buttons }),
    press: (row, y) => say('pointerdown', { clientX: 10, clientY: y, target: rows[row].box }),
    type: () => say('input'),
    close: () => { list.isConnected = false; },
    scroll: by => { list.scrollTop += by; },
    // Nothing has happened for a while.
    rest: () => { const due = [...timers.values()]; timers.clear(); due.forEach(run => run()); },
    bar: by => { view.top += by; view.height -= by; },
    add: (before, size) => { const row = rowOf(size); rows.splice(before, 0, row); children.changed([{ addedNodes: [row], removedNodes: [] }]); }
};
const watched = rows[watch];
process.stdout.write(JSON.stringify({
    tops: steps.map(([what, ...rest]) => { acts[what](...rest); return watched.getBoundingClientRect().top; }),
    anchor: list.style.overflowAnchor || '',
    listening: heard.pointermove?.size ?? 0
}));
