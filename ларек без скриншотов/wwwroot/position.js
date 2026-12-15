// Keep one pending position per tab. Ordinary navigation and native Back remain independent.
(() => {
    const notice = document.querySelector('.flash[role=status]');
    if (notice) setTimeout(() => notice.remove(), 4500);

    const key = 'larek:pending-position';
    const view = document.getElementById('game-shell').dataset.view;
    const sections = () => [...document.querySelectorAll('details:not(.reset-progress)')];
    const tables = () => [...document.querySelectorAll('.scroll')];

    function remember() {
        try {
            sessionStorage.setItem(key, JSON.stringify({
                view, at: Date.now(), x: window.scrollX, y: window.scrollY,
                expanded: sections().map(section => section.open),
                left: tables().map(table => table.scrollLeft)
            }));
        } catch { /* Storage may be disabled in a private tab. */ }
    }

    document.addEventListener('submit', event => {
        // Inline purchases prevent the native submit and already stay on this document.
        if (!event.defaultPrevented && event.target.method !== 'dialog') remember();
    });
    document.addEventListener('click', event => {
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey ||
            event.shiftKey || event.altKey) return;
        if (event.target.closest('.districts a, .pagination a, .shelf-filters a')) remember();
    });

    let saved;
    try {
        saved = JSON.parse(sessionStorage.getItem(key));
        sessionStorage.removeItem(key);
    } catch { return; }
    if (!saved || saved.view !== view || Date.now() - saved.at > 60000 ||
        performance.getEntriesByType('navigation')[0]?.type === 'back_forward') return;

    // Suppress only the automatic redirect anchor. Explicit links to shelves still work.
    if (location.hash) history.replaceState(history.state, '', location.pathname + location.search);
    sections().forEach((section, i) => {
        if (saved.expanded[i] !== undefined) section.open = saved.expanded[i];
    });
    function restore() {
        tables().forEach((table, i) => table.scrollLeft = saved.left[i] ?? 0);
        window.scrollTo({ left: saved.x, top: saved.y, behavior: 'instant' });
    }
    restore();
    window.addEventListener('pageshow', restore, { once: true });
})();
