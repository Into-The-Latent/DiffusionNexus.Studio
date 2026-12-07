// The shell's only JavaScript, keys that work from anywhere in the app:
//   Ctrl K (Cmd K)               opens the search palette;
//   Ctrl Shift N (Cmd Shift N)   flips the SFW / NSFW mode, also inside a text box (no "N" is typed).
// MainLayout registers itself once its first interactive render is done and unregisters on dispose.
window.dnShell = (() => {
    let handler = null;

    return {
        registerHotkeys(dotNetRef) {
            if (handler) document.removeEventListener('keydown', handler);
            handler = e => {
                if (!(e.ctrlKey || e.metaKey) || e.altKey) return;
                const key = e.key.toLowerCase();
                if (!e.shiftKey && key === 'k') {
                    e.preventDefault();
                    dotNetRef.invokeMethodAsync('OpenSearch');
                } else if (e.shiftKey && key === 'n') {
                    e.preventDefault();
                    dotNetRef.invokeMethodAsync('ToggleContentMode');
                }
            };
            document.addEventListener('keydown', handler);
        },

        unregisterHotkeys() {
            if (handler) document.removeEventListener('keydown', handler);
            handler = null;
        }
    };
})();
