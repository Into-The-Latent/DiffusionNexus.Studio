// @ts-nocheck
"use strict";

// Studio's own part of Electron's main process (#81). Electron.NET loads it as "electron-host-hook" and calls it over its socket.
// Nothing compiles this folder: index.js and connector.js are what ships. The .ts files are the same bytes under another name, because
// Electron.NET counts them to see that there is a hook at all; HostHookTests compares them. Change both.

Object.defineProperty(exports, "__esModule", { value: true });
exports.HookService = void 0;

const { BrowserWindow, nativeImage } = require("electron");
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

class HookService extends Connector {
    constructor(socket, app) {
        super(socket, app);
        this.app = app;
    }

    onHostReady() {
        // Electron.NET 0.7.0 sends the arguments of HostHook.Call as one array. The last one here is the connector's callback for an
        // answer, which nobody waits for.
        this.on("dnx-start-drag", (...args) => {
            const sent = args.slice(0, -1);
            const [files, iconDataUrl] = sent.length === 1 && Array.isArray(sent[0]) ? sent[0] : sent;
            startDrag(files, iconDataUrl);
        });
    }
}
exports.HookService = HookService;
