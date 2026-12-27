// Exercise the desktop guide against a local seeded SQLite demo only.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = new URL(process.argv[2] || 'http://127.0.0.1:5214');
assert.ok(['127.0.0.1', 'localhost'].includes(base.hostname));

(async () => {
  const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium' });
  try {
    const page = await browser.newPage({ baseURL: base.href });
    page.setDefaultTimeout(90000);
    await page.route('**/*', r => new URL(r.request().url()).origin === base.origin ? r.continue() : r.abort());
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.goto('/login');
    assert.equal(await page.locator('form[action="/login"]').getAttribute('data-local-demo'), 'true', 'Requires the local SQLite demo');
    await page.fill('#Identifier', 'farhan@nodifreight.example');
    await page.fill('#Password', 'Demo#2026pass');
    await page.click('form[action="/login"] button');
    await page.waitForURL(url => url.pathname !== '/login');
    await page.goto('/verification');
    await page.evaluate(() => document.fonts.ready);
    const panel = page.locator('#rise-guide');
    const button = page.locator('#ask-riseup');
    for (const width of [1001, 1200, 1440, 1906]) {
      await page.setViewportSize({ width, height: width === 1001 ? 720 : 916 });
      assert.ok(await button.isVisible());
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
      await button.click();
      await panel.locator('textarea').waitFor();
      const box = await panel.boundingBox();
      assert.ok(box.y + box.height <= page.viewportSize().height);
      await page.keyboard.press('Escape');
      assert.ok(await panel.isHidden());
    }
    await button.click();
    async function ask(question, path) {
      await panel.locator('textarea').fill(question);
      await panel.locator('textarea').press('Enter');
      await panel.locator('.guide-links').last().locator('a[href="' + path + '"]').waitFor();
    }
    await ask('Hello', '/pitches');
    assert.match(await panel.innerText(), /Hi!/);
    await ask('RiseUp somporke bolo', '/discover');
    await panel.getByText(/RiseUp holo/).waitFor();
    await ask('Team', '/team#member-form');
    assert.match(await panel.innerText(), /5 jon/);
    await panel.locator('[data-follow]').click();
    await panel.getByText(/Selected groups only/).waitFor();
    await panel.locator('a[href="/team#member-form"]').last().click();
    await page.waitForURL('**/team#member-form');
    assert.ok(await page.locator('#member-form').isVisible());
    await panel.locator('[data-clear]').click();
    await ask('How can I verify my business?', '/profile-evidence');
    await panel.locator('a[href="/profile-evidence"]').click();
    await page.waitForURL('**/profile-evidence');
    await panel.waitFor();
    assert.equal(await panel.locator('.guide-question').count(), 1);
    await panel.locator('[data-clear]').click();
    await ask('Investor ke pitch pathabo kivabe?', '/pitches');
    assert.match(await panel.innerText(), /likhun/);
    await ask('ক্রেডিট কোথায় দেখব?', '/wallet');
    assert.match(await panel.innerText(), /ব্যালেন্স/);
    await panel.locator('[data-clear]').click();
    assert.equal(await panel.locator('.guide-question').count(), 0);
    assert.deepEqual(errors, []);
    console.log('Assistant layout, keyboard, navigation, persistence and three languages passed.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
