const editor = document.querySelector('[data-profile-editor]');
if (editor) {
    const links = [...editor.querySelectorAll('[data-profile-step]')];
    const panels = [...editor.querySelectorAll('[data-profile-panel]')];
    const career = editor.querySelector('.career-editor');
    const controls = editor.querySelector('[data-profile-controls]');
    const previous = controls.querySelector('[data-profile-previous]');
    const next = controls.querySelector('[data-profile-next]');
    const progress = controls.querySelector('[data-profile-progress]');
    const dirty = new Set();
    let current = 0;

    function show(id, focus = false) {
        const index = links.findIndex(link => link.dataset.profileStep === id);
        current = index < 0 ? 0 : index;
        const active = links[current].dataset.profileStep;
        for (const panel of panels) panel.hidden = panel.id !== active;
        if (career) {
            career.hidden = !career.querySelector('[data-profile-panel]:not([hidden])');
            career.elements.returnStep.value = active;
        }
        for (const link of links) {
            if (link.dataset.profileStep === active) link.setAttribute('aria-current', 'step');
            else link.removeAttribute('aria-current');
        }
        // Keep the selected step visible on narrow screens, including after a save redirect.
        const stepList = links[current].closest('ol');
        if (stepList.scrollWidth > stepList.clientWidth) {
            const selected = links[current].getBoundingClientRect();
            const list = stepList.getBoundingClientRect();
            stepList.scrollLeft += selected.left - list.left - (stepList.clientWidth - selected.width) / 2;
        }
        previous.disabled = current === 0;
        next.disabled = current === links.length - 1;
        progress.textContent = `Step ${current + 1} of ${links.length}`;
        controls.hidden = false;
        if (focus) {
            history.replaceState(null, '', `#${active}`);
            document.getElementById(active).querySelector('h2')?.focus({ preventScroll: true });
            links[current].scrollIntoView({ block: 'nearest', inline: 'nearest' });
        }
    }

    for (const link of links) link.addEventListener('click', event => {
        event.preventDefault();
        show(link.dataset.profileStep, true);
    });
    previous.addEventListener('click', () => show(links[current - 1].dataset.profileStep, true));
    next.addEventListener('click', () => show(links[current + 1].dataset.profileStep, true));
    window.addEventListener('hashchange', () => show(location.hash.slice(1)));

    for (const form of editor.querySelectorAll('form')) {
        form.addEventListener('input', () => dirty.add(form));
        form.addEventListener('change', () => dirty.add(form));
        // Reveal the relevant step before native validation focuses an invalid field.
        // Without JavaScript every section stays visible and native validation still works.
        form.noValidate = true;
        form.addEventListener('submit', event => {
            const invalid = form.querySelector('input:invalid, select:invalid, textarea:invalid');
            if (invalid) {
                event.preventDefault();
                show(invalid.closest('[data-profile-panel]').id, true);
                invalid.reportValidity();
                return;
            }
            dirty.delete(form);
        });
        if (form.querySelector('.validation-summary-errors')) dirty.add(form);
    }
    window.addEventListener('beforeunload', event => {
        if (!dirty.size) return;
        event.preventDefault();
        event.returnValue = '';
    });
    show(editor.dataset.initialStep || location.hash.slice(1));
}
