// Saved state comes from the server. Only transient editing and submission states live here.
for (const form of document.querySelectorAll('form[data-approval]')) {
    const list = form.querySelector('[data-list]');
    const amount = form.querySelector('[data-amount]');
    const submit = form.querySelector('button');
    const editor = form.closest('details');
    const cancel = form.querySelector('[data-cancel-approval]');
    const saved = form.dataset.saved === 'yes';
    function sync() {
        if (!list.checked) amount.checked = false;
        amount.disabled = !list.checked;
        submit.disabled = saved && list.checked === list.defaultChecked && amount.checked === amount.defaultChecked;
        submit.textContent = !list.checked ? 'Keep private' : saved ? 'Save changes' : 'Save my approval';
    }
    form.addEventListener('change', sync);
    editor.addEventListener('toggle', () => {
        if (!editor.open) form.reset();
        sync();
    });
    if (cancel) {
        cancel.hidden = false;
        cancel.addEventListener('click', () => {
            editor.open = false;
            editor.querySelector('summary').focus();
        });
    }
    sync();
}

// Only opt in single-action preference forms that were rendered from persisted values.
for (const form of document.querySelectorAll('form[data-edits]')) {
    if (document.querySelector('.flash.flame, .validation-summary-errors')) continue;
    const submit = form.querySelector('button:not([type]),button[type=submit]');
    if (!submit) continue;
    const label = submit.textContent;
    const fields = [...form.elements].filter(x => x.name && x.type !== 'hidden' && !x.disabled);
    const changed = x => {
        if (x.type === 'checkbox' || x.type === 'radio') return x.checked !== x.defaultChecked;
        if (x.tagName === 'SELECT') {
            if (!x.multiple && !x.querySelector('option[selected]')) return x.selectedIndex > 0;
            return [...x.options].some(opt => opt.selected !== opt.defaultSelected);
        }
        return x.value !== x.defaultValue;
    };
    function sync() {
        const dirty = fields.some(changed);
        submit.disabled = !dirty;
        submit.textContent = dirty ? label : form.dataset.edits || 'Saved';
    }
    form.addEventListener('input', sync);
    form.addEventListener('change', sync);
    window.addEventListener('pageshow', sync);
    sync();
}

// Never disable a named submitter before the browser builds its POST body.
// In particular, accept/decline and draft/submit share a form on several screens.
const pending = new Map();
function restore(form) {
    const entry = pending.get(form);
    if (!entry) return;
    clearTimeout(entry.timeout);
    entry.button?.removeAttribute('data-sending');
    form.removeAttribute('aria-busy');
    pending.delete(form);
}
window.addEventListener('submit', event => {
    const form = event.target;
    const button = event.submitter;
    if (event.defaultPrevented || !(form instanceof HTMLFormElement) || form.method !== 'post' ||
        form.matches('[data-checkout], [target="_blank"]') || button?.formTarget === '_blank' ||
        /\/(download|preview|nda|export)$/.test(new URL(button?.getAttribute('formaction') || form.action, location.href).pathname)) return;
    if (pending.has(form)) {
        event.preventDefault();
        return;
    }
    form.setAttribute('aria-busy', 'true');
    button?.setAttribute('data-sending', '');
    // Recover after a cancelled navigation, a file response or a network error.
    pending.set(form, {button, timeout: setTimeout(() => restore(form), 30000)});
});
window.addEventListener('pageshow', () => {
    for (const form of pending.keys()) restore(form);
});
