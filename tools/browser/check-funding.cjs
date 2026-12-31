// Mutates a disposable, business-verified RiseUp SQLite demo. No provider or bank requests.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const base = new URL(process.argv[2]);
assert.ok(['127.0.0.1', 'localhost'].includes(base.hostname) && !base.username && !base.password);
assert.equal(process.argv[3], '--disposable-demo');
const reference = 'TEST-' + Date.now();
const day = new Date().toISOString().slice(0, 10);
const errors = [];
const artifacts = process.env.RISEUP_REHEARSAL_DIR;
async function checkPage(page, name) {
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), name + ' overflow');
    if (artifacts) await page.screenshot({path: artifacts + '/' + name + '.png', fullPage: true});
    console.log('Checked ' + name);
}
async function login(browser, user) {
    const page = await browser.newPage({baseURL:base.origin, viewport:{width:1440,height:960}});
    page.setDefaultTimeout(12000);
    page.on('pageerror', err => errors.push(err.message));
    await page.route('**/*', r => new URL(r.request().url()).origin === base.origin ? r.continue() : r.abort());
    await page.goto('/login');
    assert.equal(await page.locator('form[action="/login"]').getAttribute('data-local-demo'), 'true');
    await page.fill('#Identifier', user);
    await page.fill('#Password', 'Demo#2026pass');
    await page.click('form[action="/login"] button');
    await page.waitForURL(url => url.pathname !== '/login');
    if (new URL(page.url()).pathname.startsWith('/account/mfa')) {
        await page.fill('#Code','123456');
        await page.press('#Code','Enter');
        await page.waitForURL(url => !url.pathname.startsWith('/account/mfa'));
    }
    return page;
}
async function run(browser) {
    const investor = await login(browser, 'sadia@padmavc.example');
    const founder = await login(browser, 'farhan@nodifreight.example');
    const finance = await login(browser, 'finance@riseup.example');
    for (const [page, role] of [[investor, 'investor'], [founder, 'founder'], [finance, 'finance']]) {
        await page.goto('/funding');
        await page.locator('.fund-tabs').waitFor();
        for (const tab of await page.locator('.fund-tabs a').all()) {
            const view = await tab.getAttribute('data-show');
            await tab.click();
            await page.locator('[data-view="' + view + '"]').waitFor();
            for (const width of [390, 768, 1440]) {
                await page.setViewportSize({width, height: 960});
                await checkPage(page, role + '-' + view + '-' + width);
            }
        }
    }
    await investor.goto('/funding#connections');
    await investor.locator('a[href="/funding/start/1/1"]').first().click();
    await investor.waitForURL('**/funding/start/1/1');
    assert.equal(new URL(investor.url()).pathname, '/funding/start/1/1', 'Use a demo with no open case');
    const proposal = investor.locator('form[action="/funding/start/1/1"]');
    await proposal.locator('[name=InvestmentType]').selectOption('Equity');
    await proposal.locator('[name=Round]').selectOption('Seed');
    for (const [key,val] of Object.entries({Agreement:reference, Purpose:'Fleet expansion', AgreedOn:day, Amount:'1200000', AgreementTotal:'1500000'}))
        await proposal.locator('[name='+key+']').fill(val);
    await proposal.locator('[name=Declared]').check();
    await checkPage(investor,'proposal');
    await proposal.locator('button.btn.pri').click();
    await investor.waitForURL(/\/funding\/\d+$/);
    const room = new URL(investor.url()).pathname;
    async function act(page, cmd) {
        await page.goto(room);
        const button = page.locator('button[name=Command][value="'+cmd+'"]');
        const form = button.locator('xpath=ancestor::form');
        await button.waitFor();
        if (cmd === 'deposit') assert.ok(!(await page.content()).includes(reference + '-TX'));
        if (cmd === 'receipt' || cmd === 'deposit') {
            await form.locator('[name=Amount]').fill('1200000');
            await form.locator('[name=Reference]').fill(reference + '-TX');
            await form.locator('[name=ValueDate]').fill(day);
            await form.locator('[name=Sample]').check();
        }
        if (cmd === 'visibility') {
            await form.locator('[name=List]').check();
            await form.locator('[name=Disclose]').check();
        }
        if (await form.locator('[name=Declared]').count()) await form.locator('[name=Declared]').check();
        await checkPage(page, cmd);
        const response = page.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname === room+'/act');
        await button.click();
        assert.equal((await response).status(),302,cmd);
    }
    await act(founder,'accept');
    await act(investor,'bank');
    await act(investor,'receipt');
    await act(founder,'deposit');
    for (const page of [founder, finance]) {
        await page.goto(room);
        assert.ok(!(await page.content()).includes(reference + '-TX'));
    }
    await act(finance,'claim');
    await act(finance,'match');
    await act(investor,'agree');
    await act(founder,'confirm');
    await act(investor,'visibility');
    await investor.goto(room);
    const choices = investor.locator('.publication-panel');
    assert.match(await choices.innerText(), /Awaiting founder approval/);
    assert.ok(!(await choices.locator('[name=List]').isVisible()));
    await choices.locator('summary').click();
    assert.ok(await choices.locator('button[value=visibility]').isDisabled());
    await choices.locator('[name=List]').uncheck();
    assert.ok(await choices.locator('[name=Disclose]').isDisabled());
    await choices.locator('[data-cancel-approval]').click();
    await act(founder,'visibility');
    await investor.reload();
    assert.match(await choices.innerText(), /Amount publicly visible/);
    for (const [page,url,name] of [[investor,'/investors/1','investor'],[founder,'/startups/1','startup']]) {
        await page.goto(url);
        assert.match(await page.locator('#confirmed-investments').innerText(), /Demo total/i);
        await checkPage(page,name);
        await page.goto('/funding');
        await page.locator('.fund-overview').waitFor();
        await checkPage(page,name+'-dashboard');
    }
    for (const [url,name] of [[room+'/receipt','acknowledgment'],['/funding/statement','statement']]) {
        await investor.goto(url);
        await investor.locator('[data-print-receipt]').waitFor();
        assert.ok(!(await investor.locator('main').innerText()).includes(reference+'-TX'));
        await checkPage(investor,name);
        const pdf = await investor.pdf({format:'A4',path:artifacts ? artifacts+'/'+name+'.pdf' : undefined});
        assert.ok(pdf.length > 1000);
    }
    assert.deepEqual(errors,[]);
}
(async () => {
    const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH || '/usr/bin/chromium'});
    try { await run(browser); } finally { await browser.close(); }
})().catch(err => { console.error(err); process.exitCode = 1; });
