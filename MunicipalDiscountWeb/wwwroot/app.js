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
