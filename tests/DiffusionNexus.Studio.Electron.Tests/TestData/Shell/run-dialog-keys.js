// Run by DialogKeysTests in plain Node: who gets the focus when Tab is pressed in a dialog (dnShell.openDialog in shell.js), with a stand-in for the page.
// Arguments: shell.js, and one JSON: { fields: [{ id, type, name, checked, disabled, stop }], focus, shift }. "stop" is something the browser stops at by
// itself, no field: a list that scrolls. Written out: { first, browser, focused }.
const fs = require('fs');
const vm = require('vm');

const [script, asked] = process.argv.slice(2);
const { fields, focus, shift, goes } = JSON.parse(asked);

// "goes": instead of the key, what has the focus is taken off the page.
const observers = [];
class MutationObserver {
    constructor(changed) { this.changed = changed; }
    observe() { observers.push(this); }
    disconnect() { observers.splice(observers.indexOf(this), 1); }
}

const listeners = {};
const document = { body: {}, activeElement: null, addEventListener() { } };
document.activeElement = document.body;
const elements = fields.map((f, i) => ({
    type: 'text', name: '', checked: false, disabled: false, ...f, i,
    offsetParent: {},
    hasAttribute: () => false,
    focus() { document.activeElement = this; },
    compareDocumentPosition: other => other.i < i ? 2 : 4
}));
const dialog = {
    id: 'dialog',
    querySelectorAll: () => elements.filter(e => !e.stop),
    addEventListener: (name, handler) => { listeners[name] = handler; },
    contains: e => e === dialog || elements.includes(e),
    focus() { document.activeElement = this; }
};
const window = { addEventListener() { } };
vm.runInNewContext(fs.readFileSync(script, 'utf8'), { window, document, Node: { DOCUMENT_POSITION_PRECEDING: 2, DOCUMENT_POSITION_FOLLOWING: 4 }, console, Map, Array, MutationObserver });

window.dnShell.openDialog(dialog);
const first = document.activeElement.id;
document.activeElement = [...elements, dialog].find(e => e.id === focus);
let browser = true;
if (goes) {
    document.activeElement = document.body;
    observers.forEach(o => o.changed());
} else listeners.keydown({ key: 'Tab', shiftKey: shift, preventDefault() { browser = false; } });
process.stdout.write(JSON.stringify({ first, browser, focused: document.activeElement.id }));
