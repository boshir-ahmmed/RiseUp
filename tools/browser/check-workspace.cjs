// Run with a locally seeded RiseUp demo. No production credentials or data.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = new URL(process.argv[2] || 'http://127.0.0.1:5194');
assert.ok(['127.0.0.1', 'localhost'].includes(base.hostname));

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
        assert.match(await p.locator('.devbar').innerText(), /SQLite/);
        await p.fill('#Identifier', 'farhan@nodifreight.example');
        await p.fill('#Password', 'Demo#2026pass');
        await p.click('form[action="/login"] button.btn-primary');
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
            if (![1440, 390].includes(width)) continue;

            if (width === 1440) {
                assert.ok(await p.locator('.network-welcome a.btn').isVisible());
                assert.equal(await p.locator('.network-topics').count(), 1);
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
            await p.goto('/conversations');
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
