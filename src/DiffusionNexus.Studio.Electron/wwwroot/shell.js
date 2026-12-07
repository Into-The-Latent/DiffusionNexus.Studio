// The shell's only JavaScript: Ctrl K (Cmd K) opens the search palette from anywhere in the app.
// MainLayout registers itself once its first interactive render is done and unregisters on dispose.
window.dnShell = (() => {
    let handler = null;

    return {
        registerHotkeys(dotNetRef) {
            if (handler) document.removeEventListener('keydown', handler);
            handler = e => {
                if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && e.key.toLowerCase() === 'k') {
                    e.preventDefault();
                    dotNetRef.invokeMethodAsync('OpenSearch');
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
