// Runs Studio's host hook (#81) in plain Node, for HostHookTests: node run-hook.js <hook folder> <file> <file> <folder> <missing file>
// Prints one JSON object: for each case the drags Electron would have been asked for. There is no Electron here and no real drag: "electron" and
// "socket.io" are the stand-ins below, and any other package is an error.
"use strict";
const Module = require("module");
const path = require("path");

const [hookFolder, first, second, folder, missing] = process.argv.slice(2);

let focused = null;
let fails = false;
let drags = [];
const messages = [];
const answers = [];
const window = {
    webContents: {
        startDrag(item) {
            if (fails) throw new Error("no drag today");
            drags.push({ file: item.file, files: item.files, icon: item.icon.name });
        }
    }
};
const standIns = {
    electron: {
        BrowserWindow: { getFocusedWindow: () => focused },
        nativeImage: {
            createFromDataURL: url => ({ name: url, isEmpty: () => !url.startsWith("data:image/png;base64,") }),
            createFromBitmap: (_, size) => ({ name: `${size.width}x${size.height}`, isEmpty: () => false })
        }
    },
    "socket.io": {}
};
const load = Module._load;
Module._load = function (request, ...rest) {
    if (Object.hasOwn(standIns, request)) return standIns[request];
    if (!request.startsWith(".") && !path.isAbsolute(request) && !Module.isBuiltin(request)) throw new Error(`The hook asks for "${request}".`);
    return load.call(this, request, ...rest);
};
console.error = message => messages.push(String(message));

const { HookService } = require(path.join(hookFolder, "index.js"));
const heard = {};
new HookService({ on: (name, handler) => (heard[name] = handler), emit: (...answer) => answers.push(answer) }, {}).onHostReady();

const icon = "data:image/png;base64,AAAA";
function drag(...args) {
    drags = [];
    heard["dnx-start-drag"](...args, "id of the call");
    return drags;
}
// As Electron.NET sends it: the arguments of the call as one array.
const nested = (files, picture = icon) => drag([files, picture]);

const result = { events: Object.keys(heard) };
result.noWindow = nested([first]);
focused = window;
result.existing = nested([first, second]);
result.mixed = nested([path.basename(first), folder, missing, 7, null, second]);
result.noneLeft = nested([path.basename(first), folder, missing]);
result.flat = drag([first, second], icon);
result.noList = nested(first);
result.empty = nested([]);
result.most = nested(Array(5000).fill(first)).map(d => d.files.length);
result.tooMany = nested(Array(5001).fill(first)).length;
result.badPicture = nested([first], "nonsense");
fails = true;
result.failing = nested([first]);
result.messages = messages;
result.answers = answers;
process.stdout.write(JSON.stringify(result));
