// Tabs and the case panel for /funding. Without this script every tab and case is a normal link.
const views = [...document.querySelectorAll('[data-view]')];
const tabs = document.querySelector('.fund-tabs');
const panel = document.querySelector('.fund-panel');
const plain = event => event.button === 0 && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey;

function show(name) {
    views.forEach(view => { view.hidden = view.dataset.view !== name; });
    tabs.querySelectorAll('a').forEach(tab => {
        if (tab.dataset.show !== name) return tab.removeAttribute('aria-current');
        tab.setAttribute('aria-current', 'page');
        tabs.scrollLeft += tab.getBoundingClientRect().left - tabs.getBoundingClientRect().left - 60;
    });
}

// Older links such as /funding#agreements point inside a tab, so open that tab first.
function follow() {
    const target = location.hash.length > 1 && document.getElementById(location.hash.slice(1));
    const inside = target && target.closest('[data-view]');
    const query = new URLSearchParams(location.search);
    const asked = views.find(view => view.dataset.view === query.get('view'));
    const filtered = ['tab', 'q', 'round', 'type'].some(key => query.get(key));
    show(inside ? inside.dataset.view : asked ? asked.dataset.view : filtered ? 'cases' : views[0].dataset.view);
    if (inside) target.scrollIntoView();
}

function closeMenus(except) {
    document.querySelectorAll('.fund-pop[open]').forEach(menu => { if (menu !== except) menu.open = false; });
}

document.addEventListener('click', event => {
    closeMenus(event.target.closest('.fund-pop'));
    if (event.target === panel || event.target.closest('[data-close]')) return panel.close();
    if (!plain(event)) return;
    const tab = event.target.closest('[data-show]');
    if (tab) {
        event.preventDefault();
        if (tab.href !== location.href) history.pushState(null, '', tab.href);
        show(tab.dataset.show);
        return;
    }
    const row = event.target.closest('[data-case]');
    const details = row && document.getElementById('case-' + row.dataset.case);
    if (!details) return;
    event.preventDefault();
    panel.replaceChildren(details.content.cloneNode(true));
    panel.showModal();
});
document.addEventListener('keydown', event => {
    const menu = event.key === 'Escape' && document.querySelector('.fund-pop[open]');
    if (!menu) return;
    menu.open = false;
    menu.querySelector('summary').focus();
});
addEventListener('popstate', () => { if (panel.open) panel.close(); follow(); });
follow();
