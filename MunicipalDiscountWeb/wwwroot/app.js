// Date cell behaviour, matching the desktop's masked dd/MM/yy editor:
// the separators appear as the worker types, nothing is completed from today,
// and an empty box stays empty.
window.municipalDiscount = {

    // Rewrites the box to dd/MM/yy while typing. Digits only; the two slashes
    // are inserted, never typed. Backspacing through a slash removes the digit
    // before it, because the slash is not part of what was entered.
    maskDate: function (el) {
        if (!el) return;

        const digits = el.value.replace(/\D/g, '').slice(0, 6);

        let out = digits;
        if (digits.length >= 5)      out = digits.slice(0, 2) + '/' + digits.slice(2, 4) + '/' + digits.slice(4);
        else if (digits.length >= 3) out = digits.slice(0, 2) + '/' + digits.slice(2);

        // Only touch the DOM when it actually changed, so the caret does not
        // jump while the worker is mid-field.
        if (el.value !== out) {
            el.value = out;
            el.setSelectionRange(out.length, out.length);
        }
    },

    focusAndSelect: function (el) {
        if (!el) return;
        el.focus();
        el.select();
    },

    // Enter walks the worker on to the next thing to type. The income boxes are
    // generated per family member, so they are reached by selector rather than
    // by holding a reference to each one.
    // Opens the print dialog WITHOUT holding up the server's call. window.print()
    // blocks until the dialog closes; saving a PDF (choosing a folder, a name)
    // easily takes over a minute, the server's JS call times out, and the
    // unhandled timeout ends the Blazor connection - the page dies and the form
    // is lost. setTimeout lets the call return at once.
    printDocument: function () {
        setTimeout(function () { window.print(); }, 0);
    },

    focusSelector: function (selector) {
        const el = document.querySelector(selector);
        if (!el) return false;
        el.focus();
        if (el.select) el.select();
        return true;
    }
};

// Column widths on the collection calls page: drag a header's edge to resize,
// double-click it to go back to automatic widths. Remembered in this browser.
//
// The widths live in a stylesheet of our own and not on the cells, so Blazor can
// redraw, sort or add a table without losing them, and both tables on the page
// (waiting / answered) always line up.
(function () {
    const KEY = 'municipalDiscount.callsColumns';
    const MIN = 40;
    const sheet = new CSSStyleSheet();
    document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];

    let widths = load();
    apply();

    function load() {
        const clean = {};
        try {
            const saved = JSON.parse(localStorage.getItem(KEY)) || {};
            for (const col in saved)
                if (/^\w+$/.test(col) && saved[col] >= MIN) clean[col] = Number(saved[col]);
        } catch { /* storage blocked or damaged: automatic widths */ }
        return clean;
    }

    function save() {
        try { localStorage.setItem(KEY, JSON.stringify(widths)); } catch { }
    }

    function apply() {
        if (Object.keys(widths).length === 0) { sheet.replaceSync(''); return; }

        // width: 1px + fixed layout = the table is exactly as wide as its columns.
        // The plain th width is for a column that was not on screen when measured.
        let css =
            '.calls-grid { table-layout: fixed; width: 1px; }' +
            '.calls-grid th { width: 130px; }' +
            '.calls-grid th[data-col="select"] { width: 30px; }' +
            '.calls-grid th[data-col="n"] { width: 44px; }' +
            '.calls-grid th, .calls-grid td { overflow: hidden; text-overflow: ellipsis; }' +
            '.calls-grid td.select-cell { padding: 3px 0; }' +
            '.calls-grid select { width: 100%; min-width: 0; }';
        for (const col in widths)
            css += `.calls-grid th[data-col="${col}"] { width: ${widths[col]}px; }`;
        sheet.replaceSync(css);
    }

    // Fixing one column's width fixes them all, so the others start from what
    // the worker sees now.
    function measure(table) {
        for (const t of [table, ...document.querySelectorAll('.calls-grid')])
            for (const th of t.querySelectorAll('th[data-col]'))
                if (th.querySelector('.col-resizer') && !(th.dataset.col in widths))
                    widths[th.dataset.col] = Math.max(MIN, Math.round(th.getBoundingClientRect().width));
    }

    document.addEventListener('pointerdown', function (e) {
        const grip = e.target.closest?.('.calls-grid .col-resizer');
        if (!grip || e.button !== 0) return;
        e.preventDefault();

        const th = grip.closest('th');
        const col = th.dataset.col;
        const startX = e.clientX;
        const startWidth = th.getBoundingClientRect().width;
        const sign = getComputedStyle(th).direction === 'rtl' ? -1 : 1;
        let moved = false;

        function move(ev) {
            if (ev.pointerId !== e.pointerId) return;
            const dx = ev.clientX - startX;
            if (!moved) {
                if (Math.abs(dx) < 3) return;
                moved = true;
                measure(th.closest('table'));
                document.documentElement.classList.add('col-resizing');
            }
            widths[col] = Math.max(MIN, Math.round(startWidth + sign * dx));
            apply();
        }

        function end(ev) {
            if (ev.pointerId !== e.pointerId) return;
            window.removeEventListener('pointermove', move);
            window.removeEventListener('pointerup', end);
            window.removeEventListener('pointercancel', end);
            document.documentElement.classList.remove('col-resizing');
            if (!moved) return;
            save();
            // The mouse may be let go over a header, which would count as a click
            // and sort the table.
            window.addEventListener('click', swallow, true);
            setTimeout(() => window.removeEventListener('click', swallow, true), 0);
        }

        window.addEventListener('pointermove', move);
        window.addEventListener('pointerup', end);
        window.addEventListener('pointercancel', end);
    });

    function swallow(e) { e.stopImmediatePropagation(); e.preventDefault(); }

    // A click on the edge itself never sorts. On window, ahead of Blazor's listener.
    window.addEventListener('click', function (e) {
        if (e.target.closest?.('.calls-grid .col-resizer')) swallow(e);
    }, true);

    document.addEventListener('dblclick', function (e) {
        if (!e.target.closest?.('.calls-grid .col-resizer')) return;
        widths = {};
        try { localStorage.removeItem(KEY); } catch { }
        apply();
    });
})();
