// Run by ShellAnswersTests in plain Node: what dnShell.answers does before it says that the question is on the screen, with a stand-in for the page.
// Arguments: shell.js, and how the page is: "plain", "film" (a video is in full screen) or "stuck" (the browser does not leave it).
const fs = require('fs');
const vm = require('vm');

const [script, page] = process.argv.slice(2);
const did = [];
const document = {
    body: {}, activeElement: null, addEventListener() { },
    fullscreenElement: page === 'plain' ? null : {},
    async exitFullscreen() {
        if (page === 'stuck') throw new Error('not now');
        await Promise.resolve();
        this.fullscreenElement = null;
        this.activeElement = this.body;
        did.push('left full screen');
    }
};
const go = { type: 'button', offsetParent: {}, hasAttribute: () => false, focus() { document.activeElement = go; did.push('focus in the dialog'); } };
const dialog = { querySelectorAll: () => [go], addEventListener() { }, contains: e => e === go, focus() { } };
class MutationObserver { observe() { } disconnect() { } }
const window = { addEventListener() { } };
vm.runInNewContext(fs.readFileSync(script, 'utf8'), { window, document, console, Map, Array, MutationObserver, Node: {} });

window.dnShell.openDialog(dialog);
Promise.resolve(window.dnShell.answers()).then(() => did.push('answered'), e => did.push('error: ' + e.message)).then(() => process.stdout.write(JSON.stringify(did)));
