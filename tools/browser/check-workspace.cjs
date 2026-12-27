// Run with a locally seeded RiseUp demo. No production credentials or data.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = new URL(process.argv[2] || 'http://127.0.0.1:5194');
assert.ok(['127.0.0.1', 'localhost'].includes(base.hostname));

async function checkStickyHeader(page) {
    const header = page.locator('.workspace-frame .topbar');
    const search = await header.locator('.tb-search').boundingBox();
    const bar = await header.boundingBox();
    assert.ok(search.x >= bar.x && search.x + search.width <= bar.x + bar.width, 'Search should fit inside the header');
    assert.equal(bar.y, 0, 'Desktop header should start at the top of the viewport');
    assert.deepEqual(await header.locator('.tb-nav .lbl:visible').allTextContents(), ['Messages', 'Alerts']);
    await page.evaluate(() => window.scrollTo({ top: innerHeight, behavior: 'instant' }));
    assert.ok(await page.evaluate(() => scrollY > 200), 'The page needs enough content to scroll');
    assert.equal((await header.boundingBox()).y, 0, 'Desktop header scrolled out of reach');
    for (const selector of ['#tbq', '#ask-riseup', 'a[href="/pitches?tab=send"]', 'a[href="/conversations"]', 'a[href="/notifications"]', '.tb-mebtn']) {
        // Hit-test before clicking so Playwright cannot scroll a missing control back into view.
        assert.ok(await (selector === '.tb-mebtn' ? page.locator('.desktop-sidebar .tb-mebtn') : header.locator(selector)).evaluate(el => {
            const rect = el.getBoundingClientRect();
            return el.contains(document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2));
        }), `Header control obscured: ${selector}`);
    }
}

async function check() {
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium' });
    const errors = [];
    const widths = process.argv.includes('--desktop') ? [1001, 1024, 1180, 1440, 1920] : [1440, 390, 320, 768, 1024, 1180, 1920];
    try {
        const p = await browser.newPage({ baseURL: base.href });
        p.setDefaultTimeout(60000);
        p.on('pageerror', error => errors.push(error.message));
        await p.route('**/*', route => new URL(route.request().url()).origin === base.origin ? route.continue() : route.abort());
        await p.goto('/login');
        assert.equal(await p.locator('form[action="/login"]').getAttribute('data-local-demo'), 'true', 'Requires the local SQLite demo');
        await p.fill('#Identifier', 'farhan@nodifreight.example');
        await p.fill('#Password', 'Demo#2026pass');
        await p.click('form[action="/login"] button');
        await p.waitForURL(url => url.pathname !== '/login');
        for (const width of widths) {
            await p.setViewportSize({ width, height: 900 });
            await p.goto('/');
            await p.evaluate(() => document.fonts.ready);
            const cards = await p.locator('.feed-stream > article.pc').evaluateAll(elements =>
                elements.map(el => el.getBoundingClientRect().toJSON()));
            assert.ok(cards.length >= 2, 'Seed at least two public posts');
            for (const [index, card] of cards.entries()) {
                assert.equal(card.left, cards[0].left);
                assert.equal(card.width, cards[0].width);
                if (index) assert.ok(card.top >= cards[index - 1].bottom, 'Adjacent posts overlap');
            }
            assert.ok(await p.locator('.check-links').isVisible());
            assert.ok(await p.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
            console.log(width, cards.length, 'posts, one column');
            if (width > 1000) await checkStickyHeader(p);
            if (![1440, 390].includes(width)) continue;

            if (width === 1440) {
                await p.locator('.tb-mebtn').click();
                assert.ok(await p.locator('#memenu').isVisible());
                const theme = p.getByRole('switch', { name: 'Dark mode' });
                await theme.click();
                assert.equal(await p.locator('html').getAttribute('data-theme'), 'dark');
                await theme.click();
                assert.equal(await p.locator('html').getAttribute('data-theme'), 'light');
                await p.keyboard.press('Escape');
                await p.locator('#memenu').waitFor({ state: 'hidden', timeout: 2000 });
                assert.ok(await p.locator('.welcome a.btn').isVisible());
                assert.equal(await p.locator('.feed-filters').count(), 1);
                assert.ok(await p.locator('#feed-category').isVisible());
                assert.ok(await p.locator('.composer a[href="/my-posts#compose-heading"]').last().isVisible());
                await p.locator('#feed-category').selectOption('Hiring');
                await p.waitForURL(url => url.searchParams.get('category') === 'Hiring');
                assert.equal(await p.locator('#feed-category').inputValue(), 'Hiring');
                await p.locator('.desktop-sidebar a[href="/pitches"]').click();
                await p.waitForURL('**/pitches', { waitUntil: 'domcontentloaded' });
                assert.equal(await p.locator('.studio-tabs a').count(), 4);
                assert.equal(await p.locator('.studio-videos video').count(), 2);
                const tops = await p.locator('.studio-videos .vcard').evaluateAll(cards =>
                    cards.map(card => card.getBoundingClientRect().top));
                assert.equal(tops[0], tops[1]);
                await p.locator('.completion').click();
                await p.waitForURL('**/pitches?tab=guide');
                await p.locator('a[href="/pitches#deck"]').click();
                await p.waitForURL('**/pitches#deck');
                await p.locator('#deck').waitFor();
                assert.ok(await p.evaluate(() => document.querySelector('#deck').getBoundingClientRect().top >=
                    document.querySelector('.tb').getBoundingClientRect().bottom), 'Pitch deck hidden behind header');
                const slides = p.locator('.slide-edit');
                const count = await slides.count();
                await p.getByRole('button', { name: '+ Add slide', exact: true }).click();
                assert.equal(await slides.count(), count + 1);
                await slides.last().locator('textarea').fill('Draft slide');
                await slides.last().locator('.studio-remove').click();
                assert.equal(await slides.count(), count);
                const portion = p.locator('[name=fundPercents]').first();
                const original = await portion.inputValue();
                await portion.fill('0');
                assert.ok(!(await portion.evaluate(input => input.validity.valid)));
                await portion.fill(original);
                assert.match(await p.locator('#allocation').innerText(), /100% allocated/);
                p.on('dialog', dialog => dialog.accept());
                await p.goto('/pitches?tab=send&to=2');
                const note = 'A founder note for review without delivering a pitch.';
                await p.locator('textarea[name="text"]').fill(note);
                await p.locator('[data-review-pitch]').click();
                await p.locator('dialog.pitch-review').waitFor();
                assert.equal(await p.locator('[data-review-text]').innerText(), note);
                await p.locator('[data-review-cancel]').click();
                assert.equal(await p.locator('textarea[name="text"]').inputValue(), note);
                console.log('Founder Studio editor, checklist, allocation and send review passed');
            }
            await p.locator(width === 1440 ? '.desktop-sidebar a[href="/tools"]' : '.tb-nav a[href="/tools"]').click();
            await p.locator('.tools-search input').fill('sent pitches');
            assert.equal(await p.locator('.tool-groups a:visible').count(), 1);
            await p.locator('.tool-groups a:visible').click();
            await p.waitForURL('**/pitches?tab=sent');
            if (width === 1440) {
                await p.locator('.tb-nav a[href="/notifications"]').click();
                await p.waitForURL('**/notifications');
                await p.locator('.tb-nav a[href="/conversations"]').click();
                await p.waitForURL('**/conversations');
            } else await p.goto('/conversations');
            await p.locator('.chat-links a[href="#meetings"]').click();
            assert.ok(await p.locator('#meetings').isVisible());
            await p.locator('#meetings summary').click();
            assert.ok(await p.locator('#meetings input[name="slots"]').first().isVisible());
            await p.goto('/verification');
            assert.ok(await p.locator('#evidence input[name="identity"]').isVisible());
            assert.ok(await p.locator('#evidence input[name="selfie"]').isVisible());
        }
        assert.deepEqual(errors, []);
    } finally {
        await browser.close();
    }
}
check().catch(error => { console.error(error); process.exitCode = 1; });
