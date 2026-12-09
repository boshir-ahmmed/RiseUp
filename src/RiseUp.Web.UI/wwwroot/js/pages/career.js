let next = 0;
for (const section of document.querySelectorAll('[data-career-section]')) {
    const rows = section.querySelector('[data-rows]');
    section.querySelector('[data-add]').addEventListener('click', () => {
        const row = section.querySelector('template').content.cloneNode(true);
        const key = 'new' + next++;
        for (const input of row.querySelectorAll('[name]')) {
            input.name = input.name.replace('__key__', key);
            if (input.type === 'hidden') input.value = key;
        }
        rows.append(row);
        rows.lastElementChild.querySelector('input:not([type=hidden]), select')?.focus();
    });
    rows.addEventListener('click', event => {
        const button = event.target.closest('[data-remove]');
        if (button) {
            button.closest('.career-row').remove();
            section.querySelector('[data-add]').focus();
        }
    });
}
