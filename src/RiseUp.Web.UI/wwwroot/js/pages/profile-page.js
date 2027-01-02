// Startup and investor profiles: links each investment row to its chart slice, opens the full list and plays the demo in place.
// Without this script every row, amount and link is still on the page.
const section = document.querySelector('.sp-inv');
const donut = section?.querySelector('.sp-donut:not(.sp-private)');
const rows = [...(section?.querySelectorAll('.sp-row') ?? [])];

if (donut) {
    const slices = [...donut.querySelectorAll('circle')];
    const amount = donut.querySelector('b');
    const label = donut.querySelector('[data-label]');
    const hidden = donut.querySelector('.sp-hidden');
    const write = (money, text) => {
        amount.textContent = money;
        amount.classList.toggle('long', money.length > 12);
        label.textContent = text;
    };
    const clear = () => {
        rows.forEach(row => row.classList.remove('on'));
        slices.forEach(slice => slice.classList.remove('on'));
        donut.classList.remove('pick');
        if (hidden) hidden.hidden = false;
        write(amount.dataset.total, label.dataset.label);
    };
    const pick = (key, source) => {
        clear();
        rows.forEach(row => row.classList.toggle('on', source ? row === source : row.dataset.key === key));
        const slice = slices.find(item => item.dataset.key === key);
        if (!slice) return;
        slice.classList.add('on');
        donut.classList.add('pick');
        if (hidden) hidden.hidden = true;
        write((source ?? slice).dataset.amount, (source ?? slice).dataset.name);
    };
    clear();
    rows.forEach(row => {
        row.addEventListener('pointerenter', () => pick(row.dataset.key, row));
        row.addEventListener('focusin', () => pick(row.dataset.key, row));
        row.addEventListener('pointerleave', clear);
        row.addEventListener('focusout', clear);
    });
    slices.forEach(slice => {
        slice.addEventListener('pointerenter', () => pick(slice.dataset.key));
        slice.addEventListener('pointerleave', clear);
    });
}

const more = section?.querySelector('.sp-more');
if (more) {
    const extra = rows.filter(row => row.hidden);
    more.addEventListener('click', () => {
        const open = more.getAttribute('aria-expanded') !== 'true';
        more.setAttribute('aria-expanded', open);
        more.textContent = open ? 'Show fewer' : more.dataset.more;
        extra.forEach(row => { row.hidden = !open; });
    });
}

document.querySelector('[data-demo]')?.addEventListener('click', event => {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
    event.preventDefault();
    const link = event.currentTarget;
    const frame = document.createElement('div');
    frame.className = 'sp-video';
    const video = document.createElement('video');
    Object.assign(video, { src: link.href, controls: true, autoplay: true, playsInline: true });
    video.setAttribute('aria-label', 'Product demo');
    frame.append(video);
    link.replaceWith(frame);
    video.focus();
});
