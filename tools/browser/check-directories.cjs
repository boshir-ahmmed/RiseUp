// Desktop navigation regression for the local SQLite demo with network seeding enabled.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = new URL(process.argv[2] || 'http://127.0.0.1:5194');
assert.ok(['127.0.0.1', 'localhost'].includes(base.hostname));

async function checkRole(browser, role, login) {
    const page = await browser.newPage({ baseURL: base.href, viewport: { width: 1366, height: 768 } });
    page.setDefaultTimeout(60000);
    await page.route('**/*', r => new URL(r.request().url()).origin === base.origin ? r.continue() : r.abort());
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    if (login) {
        await page.goto('/login');
        assert.equal(await page.locator('form[action="/login"]').getAttribute('data-local-demo'), 'true', 'Requires the local SQLite demo');
        await page.fill('#Identifier', login);
        await page.fill('#Password', 'Demo#2026pass');
        await page.click('form[action="/login"] button');
        await page.waitForURL(url => url.pathname !== '/login');
    }
    await page.goto('/startups');
    const sidebar = page.locator('.desktop-sidebar nav');
    const tabs = page.locator('.directory-tabs');
    const founder = role === 'founder';
    const investor = role === 'investor';
    const link = (nav, path) => nav.locator('a[href="' + path + '"]');
    if (role === 'guest') {
        const nav = page.locator('.pub-top nav');
        assert.equal(await sidebar.count(), 0);
        assert.equal(await tabs.count(), 0);
        assert.equal(await nav.locator('[aria-current=page]').getAttribute('href'), '/startups');
        await page.locator('.tb-mebtn').click();
        const menu = page.locator('#memenu');
        for (const path of ['/about', '/tools', '/investors']) assert.ok(await link(menu, path).isVisible());
        for (const path of ['/team', '/wallet', '/pitches', '/shortlist']) assert.equal(await link(menu, path).count(), 0);
        await link(menu, '/investors').click();
        await page.waitForURL('**/investors');
        assert.equal(await tabs.count(), 0);
        assert.deepEqual(errors, []);
        await page.close();
        console.log('Guest navigation passed');
        return;
    }
    const sections = {
        founder: ['Explore', 'Fundraising', 'My startup', 'My content'],
        investor: ['Explore', 'Investing', 'Account', 'My content'],
        team: ['Explore', 'Workspace']
    };
    assert.deepEqual(await sidebar.getByRole('heading').allTextContents(), sections[role]);
    for (const title of sections[role]) {
        assert.ok(await sidebar.getByRole('group', { name: title, exact: true }).isVisible(), title);
    }
    const destinations = await sidebar.locator('a').evaluateAll(links => links.map(a => a.getAttribute('href')));
    assert.equal(new Set(destinations).size, destinations.length, 'Duplicate sidebar link');
    assert.equal(destinations.at(-1), '/tools');
    if (founder || investor) {
        const content = sidebar.getByRole('group', { name: 'My content' });
        for (const path of ['/my-posts', '/?tab=saved', '/library']) assert.ok(await link(content, path).isVisible());
        assert.ok(await link(sidebar.getByRole('group', { name: founder ? 'My startup' : 'Account' }), '/verification').isVisible());
    }
    for (const path of ['/team', '/wallet', '/pitches']) assert.equal(await link(sidebar, path).isVisible(), founder, path);
    assert.equal(await link(sidebar, '/shortlist').isVisible(), investor);
    assert.equal(await tabs.isVisible(), founder || investor);
    if (founder || investor) {
        for (const width of [1001, 1024, 1280, 1366, 1440, 1920]) {
            await page.setViewportSize({ width, height: 720 });
            await page.evaluate(() => document.fonts.ready);
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'Overflow at ' + width);
            const obscured = await page.locator('.desktop-sidebar nav a,.directory-tabs a,.startup-filter :is(input,select,button)').evaluateAll(items =>
                items.filter(el => {
                    if (el.closest('.side-nav')) el.scrollIntoView({ block: 'nearest', behavior: 'instant' });
                    const r = el.getBoundingClientRect();
                    return !el.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
                }).map(el => el.name || el.textContent.trim()));
            assert.deepEqual(obscured, [], 'Controls obscured at ' + width + ': ' + obscured.join(', '));
        }
        await page.setViewportSize({ width: 1280, height: 800 });
        for (const path of ['/investors', '/discover', '/discover/connected', '/startups']) {
            await link(tabs, path).click();
            await page.waitForURL(url => url.pathname === path);
            assert.equal(await tabs.locator('[aria-current=page]').getAttribute('href'), path);
            assert.equal(await sidebar.locator('[aria-current=page]').getAttribute('href'), path);
            if (path === '/discover/connected') {
                assert.match(await page.locator('h1').innerText(), founder ? /Connected investors/ : /Connected startups/);
                await page.locator('#main a[href="/conversations/1"]').first().click();
                await page.waitForURL('**/conversations/1');
                await page.locator('.chat-links a[href="#meetings"]').click();
                await page.locator('#meetings').waitFor();
                await page.goBack();
                await page.waitForURL('**/discover/connected');
            }
        }
        if (founder) {
            await link(sidebar, '/team').click();
            await page.waitForURL('**/team');
            await page.locator('#member-form').waitFor();
            await link(sidebar, '/wallet').click();
            for (const id of ['buy', 'orders', 'history']) {
                await page.locator('.task-links a[href="#' + id + '"]').click();
                assert.ok(await page.locator('#' + id).isVisible());
            }
        }
    } else {
        await link(sidebar, '/investors').click();
        await page.waitForURL('**/investors');
        assert.equal(await tabs.count(), 0);
    }
    if (investor) {
        const location = page.locator('.startup-filter [name=Location]');
        await location.fill('Dhak');
        await page.locator('.startup-filter button').click();
        await page.waitForURL(url => url.searchParams.get('Location') === 'Dhak');
        await page.locator('nav[aria-label=Pagination] a').nth(1).click();
        await page.waitForURL(url => url.searchParams.get('Page') === '2');
        assert.equal(await location.inputValue(), 'Dhak');
        await page.locator('.startup-filter a[href="/startups"]').click();
        await page.waitForURL('**/startups');
        assert.equal(await location.inputValue(), '');
    }
    assert.deepEqual(errors, []);
    await page.close();
    console.log(role + ' desktop directory checks passed');
}

(async () => {
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium' });
    try {
        await checkRole(browser, 'founder', 'farhan@nodifreight.example');
        await checkRole(browser, 'investor', 'sadia@padmavc.example');
        await checkRole(browser, 'team', 'rafi.ops');
        await checkRole(browser, 'guest');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
