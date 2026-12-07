// The shell's only JavaScript, keys that work from anywhere in the app:
//   Ctrl K (Cmd K)               opens the search palette;
//   Ctrl Shift N (Cmd Shift N)   flips the SFW / NSFW mode, also inside a text box (no "N" is typed).
//                                Held down, it flips once, not at key-repeat rate.
//   Ctrl A inside a selectable grid only stops the browser from selecting the page's text; the grid
//                                itself (C#) selects all its tiles.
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
                } else if (!e.shiftKey && key === 'a') {
                    const t = e.target;
                    const editable = t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.isContentEditable);
                    if (!editable && t && t.closest && t.closest('.sgrid')) e.preventDefault();
                } else if (e.shiftKey && key === 'n') {
                    e.preventDefault();
                    if (e.repeat) return;
                    // Commit an edit in progress first: blur fires 'change', which Blazor sends before
                    // this call, so a caption typed for an NSFW version is saved to that version and
                    // the box is not carried over to the version the page moves to.
                    const active = document.activeElement;
                    if (active && (active.tagName === 'TEXTAREA' || active.tagName === 'INPUT')
                        && !active.classList.contains('palette-input')) {
                        active.blur();
                    }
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
