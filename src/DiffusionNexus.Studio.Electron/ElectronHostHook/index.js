// @ts-nocheck
"use strict";

// Studio's own part of Electron's main process (#81, #191). Electron.NET loads it as "electron-host-hook" and calls it over its socket.
// Nothing compiles this folder: index.js and connector.js are what ships. The .ts files are the same bytes under another name, because
// Electron.NET counts them to see that there is a hook at all; HostHookTests compares them. Change both.

Object.defineProperty(exports, "__esModule", { value: true });
exports.HookService = void 0;

const electron = require("electron");
const { BrowserWindow, nativeImage } = electron;
const fs = require("fs");
const path = require("path");
const { Connector } = require("./connector");

const MAX_FILES = 5000;

/** Only what is a file right now: Electron throws for a drag of anything else. */
function isFile(file) {
    if (typeof file !== "string" || !path.isAbsolute(file)) return false;

    try {
        return fs.statSync(file).isFile();
    } catch {
        return false;
    }
}

/** Windows starts no drag without a picture: one transparent pixel stands in for one that cannot be read. */
function pictureOf(dataUrl) {
    const picture = nativeImage.createFromDataURL(typeof dataUrl === "string" ? dataUrl : "");
    return picture.isEmpty() ? nativeImage.createFromBitmap(Buffer.alloc(4), { width: 1, height: 1 }) : picture;
}

/** Electron's own file drag, out of the window that has the focus. Answers nothing and never throws. */
function startDrag(files, iconDataUrl) {
    try {
        const window = BrowserWindow.getFocusedWindow();
        if (!window || !Array.isArray(files) || files.length < 1 || files.length > MAX_FILES) return;

        const existing = files.filter(isFile);
        if (existing.length === 0) return;

        window.webContents.startDrag({ file: existing[0], files: existing, icon: pictureOf(iconDataUrl) });
    } catch (error) {
        console.error("dnx-start-drag: " + (error && error.message));
    }
}

/** How long the page may take to show its question. */
const MOST_WAIT = 10000;

/** Another program can refuse the end of Windows. Until then every closing may be a part of it. */
const WINDOWS_ENDS = 60000;

/**
 * Holds the closing of Studio's window while something is being installed (#191), so that the page can ask. Only here can it be held: Electron.NET
 * only tells Studio of it (BrowserWindow.OnClose), and that is how Studio hears of it too.
 *
 * It must never be possible that Studio cannot be closed. So it holds nothing unless Studio has said so before, and whatever goes wrong after that
 * ends in a closed window: a page that does not answer in time or has crashed, a lost connection, an error in here.
 */
class ClosingGuard {
    constructor(app) {
        this.app = app;
        this.window = null;
        this.isOn = false;
        this.number = -1;

        // From now on nothing is held any more.
        this.isOver = false;
        this.windowsEnds = null;

        // The user wants to close it and has not been answered yet.
        this.isAsked = false;
        this.timer = null;
    }

    /** Messages may overtake each other: an older number says nothing any more. */
    hold(windowId, isOn, number) {
        if (number <= this.number) return;

        this.number = number;
        if (isOn && !this.window) this.watch(BrowserWindow.fromId(windowId));
        this.isOn = isOn === true && this.window !== null;
    }

    watch(window) {
        if (!window) return;

        // The setup program runs already when electron-updater closes the windows, and waits for them. It says so right before.
        electron.autoUpdater.on("before-quit-for-update", () => (this.isOver = true));
        window.on("close", event => this.onClose(event));
        window.on("closed", () => this.rest());
        window.on("session-end", () => (this.isOver = true));
        window.on("query-session-end", () => {
            clearTimeout(this.windowsEnds);
            this.windowsEnds = setTimeout(() => (this.windowsEnds = null), WINDOWS_ENDS);
        });
        window.webContents.on("render-process-gone", () => {
            if (this.isAsked) this.force();
        });
        this.window = window;
    }

    onClose(event) {
        try {
            if (!this.isOn || this.isOver || this.windowsEnds !== null || this.window.webContents.isCrashed()) return;

            // Not anew with every press, or somebody who presses again and again would never get out.
            if (this.timer === null) this.timer = setTimeout(() => this.force(), MOST_WAIT);
            event.preventDefault();
            this.isAsked = true;

            // The taskbar can close a window nobody sees.
            if (this.window.isMinimized()) this.window.restore();
            this.window.focus();
        } catch (error) {
            console.error("dnx-closing: " + (error && error.message));
        }
    }

    /** The question is on the screen: the user takes the time they need. */
    shown() {
        clearTimeout(this.timer);
        this.timer = null;
    }

    /** Nothing without a closing that waits for it: Studio also answers one that was not held, and closing it again would never end. */
    answered(closes) {
        const wasAsked = this.isAsked;
        this.rest();
        if (closes !== true || !wasAsked) return;

        this.close();
    }

    /** The user said so. Also when no closing waits any more: an older answer may have let go of it. */
    close() {
        this.rest();
        this.isOver = true;
        if (this.window && !this.window.isDestroyed()) this.window.close();
    }

    disconnected() {
        this.isOn = false;
        if (this.isAsked) this.force();
    }

    rest() {
        this.isAsked = false;
        this.shown();
    }

    /** Nobody is there who could ask or answer. Not with close(): that would wait for the page once more. */
    force() {
        this.isOver = true;
        this.rest();
        if (this.window && !this.window.isDestroyed()) this.window.destroy();
        this.app.quit();
    }
}

/** What Studio sent. Electron.NET 0.7.0 sends the arguments of HostHook.Call as one array. The last one here is the connector's callback for an answer, which nobody waits for. */
function sentWith(args) {
    const sent = args.slice(0, -1);
    return sent.length === 1 && Array.isArray(sent[0]) ? sent[0] : sent;
}

class HookService extends Connector {
    constructor(socket, app) {
        super(socket, app);
        this.app = app;
    }

    onHostReady() {
        this.on("dnx-start-drag", (...args) => {
            const [files, iconDataUrl] = sentWith(args);
            startDrag(files, iconDataUrl);
        });

        // An error that got out of these would be shown in a box, and would change nothing.
        const guard = new ClosingGuard(this.app);
        const quietly = work => (...args) => {
            try {
                work(...sentWith(args));
            } catch (error) {
                console.error("dnx-closing: " + (error && error.message));
            }
        };
        this.on("dnx-closing-hold", quietly((windowId, isOn, number) => guard.hold(windowId, isOn, number)));
        this.on("dnx-closing-shown", quietly(() => guard.shown()));
        this.on("dnx-closing-answered", quietly(closes => guard.answered(closes)));
        this.on("dnx-closing-close", quietly(() => guard.close()));
        this.socket.on("disconnect", () => guard.disconnected());
    }
}
exports.HookService = HookService;
