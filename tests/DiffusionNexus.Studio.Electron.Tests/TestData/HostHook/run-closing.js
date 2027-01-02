// Runs the part of Studio's host hook that holds the closing of its window (#191) in plain Node, for HostHookTests: node run-closing.js <hook folder>
// Prints one JSON object: for each scene what the window did, in order. There is no Electron here: "electron" is the stand-in below, and the time
// is moved by the scene.
"use strict";
const { EventEmitter } = require("events");
const Module = require("module");
const path = require("path");

const [hookFolder] = process.argv.slice(2);

let world;
const load = Module._load;
Module._load = function (request, ...rest) {
    if (request === "electron") return world.electron;
    if (request === "socket.io") return {};
    if (!request.startsWith(".") && !path.isAbsolute(request) && !Module.isBuiltin(request)) throw new Error(`The hook asks for "${request}".`);
    return load.call(this, request, ...rest);
};
console.error = message => world.did.push("error: " + message);

let timers = [], now = 0;
globalThis.setTimeout = (call, after) => {
    const timer = { call, at: now + after };
    timers.push(timer);
    return timer;
};
globalThis.clearTimeout = timer => (timers = timers.filter(t => t !== timer));
function pass(ms) {
    now += ms;
    const due = timers.filter(t => t.at <= now);
    timers = timers.filter(t => t.at > now);
    due.forEach(t => t.call());
}

function scene(play) {
    timers = [];
    now = 0;
    const did = [];
    const window = new EventEmitter();
    let isGone = false, isCrashed = false;
    const end = how => {
        if (isGone) throw new Error("Object has been destroyed");
        isGone = true;
        did.push(how);
        window.emit("closed");
    };
    Object.assign(window, {
        isDestroyed: () => isGone,
        isMinimized: () => world.isMinimized === true,
        restore: () => did.push("restored"),
        show: () => did.push("shown"),
        focus: () => did.push("in front"),
        destroy: () => end("destroyed"),
        close() {
            if (isGone) throw new Error("Object has been destroyed");
            let isHeld = false;
            window.emit("close", { preventDefault: () => (isHeld = true) });
            if (isHeld) did.push("held");
            else end("closed");
        },
        webContents: Object.assign(new EventEmitter(), { isCrashed: () => isCrashed })
    });
    world = {
        did,
        window,
        crash() {
            isCrashed = true;
            window.webContents.emit("render-process-gone", {}, { reason: "crashed" });
        },
        electron: {
            BrowserWindow: { getFocusedWindow: () => null, fromId: id => (id === 1 ? window : null) },
            autoUpdater: new EventEmitter(),
            nativeImage: {}
        }
    };
    for (const file of Object.keys(require.cache)) if (file.startsWith(path.resolve(hookFolder))) delete require.cache[file];
    const { HookService } = require(path.join(hookFolder, "index.js"));
    const heard = {};
    const socket = { on: (name, handler) => (heard[name] = handler), emit: (...answer) => did.push("sent " + answer[0]) };
    new HookService(socket, { quit: () => did.push("quit") }).onHostReady();

    // As Electron.NET sends it: the arguments of the call as one array, and the id of the call.
    const say = (name, ...args) => heard[name](args, "id of the call");
    play({
        world,
        electron: world.electron,
        window,
        press: () => window.close(),
        hold: (isOn = true, number = 1, id = 1) => say("dnx-closing-hold", id, isOn, number),
        shown: () => say("dnx-closing-shown"),
        answered: closes => say("dnx-closing-answered", closes),
        close: () => say("dnx-closing-close"),
        disconnect: () => heard["disconnect"]("transport close"),
        pass
    });
    return did;
}

const scenes = {
    nobodySaidAnything: s => s.press(),
    off: s => { s.hold(false); s.press(); },
    held: s => { s.hold(); s.press(); },
    minimised: s => { s.world.isMinimized = true; s.hold(); s.press(); },
    offAgain: s => { s.hold(); s.hold(false, 2); s.press(); },
    olderNumberLast: s => { s.hold(true, 2); s.hold(false, 1); s.press(); },
    noSuchWindow: s => { s.hold(true, 1, 7); s.press(); },

    almostTenSeconds: s => { s.hold(); s.press(); s.pass(9999); },
    noAnswer: s => { s.hold(); s.press(); s.pass(10000); },
    noAnswerAndPressedAgain: s => { s.hold(); s.press(); s.pass(6000); s.press(); s.pass(4000); },
    shown: s => { s.hold(); s.press(); s.shown(); s.pass(3600000); },
    shownAndThenDead: s => { s.hold(); s.press(); s.shown(); s.pass(60000); s.press(); s.pass(10000); },
    goOn: s => { s.hold(); s.press(); s.shown(); s.answered(false); s.pass(60000); s.press(); },
    close: s => { s.hold(); s.press(); s.shown(); s.close(); s.pass(60000); },
    closeAfterAnOlderAnswer: s => { s.hold(); s.press(); s.shown(); s.press(); s.answered(false); s.shown(); s.close(); s.pass(60000); },
    nothingToAsk: s => { s.hold(); s.press(); s.answered(true); s.pass(60000); },
    answerWithoutAQuestion: s => { s.hold(); s.answered(true); s.press(); },
    closeTwice: s => { s.hold(); s.press(); s.close(); s.close(); s.shown(); },

    update: s => { s.hold(); s.electron.autoUpdater.emit("before-quit-for-update"); s.press(); },
    windowsAsks: s => { s.hold(); s.window.emit("query-session-end", { preventDefault: () => s.world.did.push("in the way of Windows") }); s.press(); },
    windowsAskedLongAgo: s => { s.hold(); s.window.emit("query-session-end", {}); s.pass(60000); s.press(); },
    windowsEnds: s => { s.hold(); s.window.emit("session-end", {}); s.pass(3600000); s.press(); },

    crashedBefore: s => { s.hold(); s.world.crash(); s.press(); },
    crashedWhileAsked: s => { s.hold(); s.press(); s.shown(); s.world.crash(); },
    connectionGone: s => { s.hold(); s.disconnect(); s.press(); },
    connectionGoneWhileHeld: s => { s.hold(); s.press(); s.disconnect(); },
    connectionGoneWhileAsked: s => { s.hold(); s.press(); s.shown(); s.disconnect(); },
    connectionGoneAfterGoOn: s => { s.hold(); s.press(); s.shown(); s.answered(false); s.disconnect(); },

    errorWhileAsked: s => { s.hold(); s.window.webContents.isCrashed = () => { throw new Error("no answer today"); }; s.press(); },
    errorInFront: s => { s.hold(); s.window.focus = () => { throw new Error("no front today"); }; s.press(); s.pass(10000); },
    noUpdater: s => { delete s.electron.autoUpdater; s.hold(); s.press(); }
};
const result = {};
for (const [name, play] of Object.entries(scenes)) result[name] = scene(play);
process.stdout.write(JSON.stringify(result));
