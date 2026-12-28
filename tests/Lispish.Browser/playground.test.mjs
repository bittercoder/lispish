// The Playground, used as a person uses it, in the Chrome that is installed. It needs the built site:
//   pnpm site:build && npm ci --prefix tests/Lispish.Browser && node --test "tests/Lispish.Browser/*.test.mjs"
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:net';
import { resolve } from 'node:path';
import { after, before, beforeEach, describe, test } from 'node:test';
import { chromium } from 'playwright-core';

const root = resolve(import.meta.dirname, '../..');

async function freePort() {
    const server = createServer().listen(0, '127.0.0.1');
    await once(server, 'listening');
    const { port } = server.address();
    server.close();
    return port;
}

describe('the Playground', { timeout: 300_000 }, () => {
    let server;
    let browser;
    let page;
    let address;
    const errors = [];

    before(async () => {
        const port = await freePort();
        server = spawn(process.execPath, [`${root}/scripts/serve.mjs`, '--port', String(port)], { stdio: ['ignore', 'pipe', 'inherit'] });
        await once(server.stdout, 'data');
        address = `http://localhost:${port}/lispish/repl.html`;
        browser = await chromium.launch({ channel: 'chrome' });
        page = await browser.newPage({ viewport: { width: 1400, height: 1000 } });
        page.setDefaultTimeout(60_000); // the runtime takes a while to load
        page.on('pageerror', error => errors.push(error.message));
    });

    after(async () => {
        await browser?.close();
        server?.kill();
    });

    beforeEach(async () => {
        errors.length = 0;
        await page.goto(address);
    });

    const button = name => page.getByRole('button', { name, exact: true });
    const output = () => page.getByLabel('Output', { exact: true });
    const story = () => page.locator('.lispish-story');
    const stack = () => page.locator('.lispish-stack li');
    const chooses = name => page.locator('.lispish-samples button', { hasText: name }).click();
    const shows = (locator, text) => locator.filter({ hasText: text }).first().waitFor();

    async function setProgram(code) {
        await page.getByLabel('Lispish program').fill(code);
    }

    async function debugRecursion() {
        await chooses('Watch it recurse');
        await button('Breakpoint on line 2').click();
        await button('Debug step by step').click();
        await shows(story(), '(factorial 5) starts.');
    }

    test('help opens a dialog that says what a REPL is, and runs nothing under it', async () => {
        const dialog = page.getByRole('dialog');
        await button('REPL').click();
        await button('Help').click();
        await shows(dialog, 'What is a REPL?');
        await shows(dialog, 'Recall earlier input');
        assert.doesNotMatch(await dialog.textContent(), /breakpoint/);
        await page.keyboard.press('Escape');
        await dialog.waitFor({ state: 'hidden' });

        await button('Playground').click();
        await button('Help').click();
        await shows(dialog, 'Keyboard shortcuts');
        await shows(dialog, 'Set or clear a breakpoint');
        assert.equal(await dialog.filter({ hasText: 'What is a REPL?' }).count(), 0);
        await page.keyboard.press('F8');
        await button('Close').click();
        await dialog.waitFor({ state: 'hidden' });
        assert.equal(await page.locator('.lispish-story').isVisible(), false);
        assert.deepEqual(errors, []);
    });

    test('a suggestion is previewed with its kind, signature and example, coloured as code', async () => {
        await button('REPL').click();
        await page.getByRole('status').filter({ hasText: /Loading/ }).waitFor({ state: 'hidden' });
        await page.getByLabel('Lispish input').pressSequentially('(for', { delay: 100 });
        const preview = page.locator('.lispish-completion-docs');

        await shows(preview, 'macro');
        await shows(preview.locator('.lispish-preview-signature .lispish-head'), 'for');
        await shows(preview.locator('.lispish-preview-example'), ':when');
        await shows(preview.locator('code.lispish-preview-keyword'), ':let');
        assert.deepEqual(errors, []);
    });

    test('runs a program and shows what it printed and gave', async () => {
        await button('▶ Run').click();
        await shows(output(), 'Hello, Grace!');
        await shows(output(), '(3 5 4)');
        await page.locator('.lispish-party').waitFor();
        assert.deepEqual(errors, []);
    });

    test('starts the debugger at the first breakpoint, with the call that is running', async () => {
        await debugRecursion();

        assert.deepEqual(await stack().allTextContents(), ['(factorial 5)', '<top-level>']);
        assert.equal(await page.locator('.lispish-line-note').textContent(), '(factorial 5)');
        assert.deepEqual(errors, []);
    });

    test('goes forwards and backwards through a recursion, unfolding it', async () => {
        await debugRecursion();
        const unfolded = page.locator('.lispish-unfolded');

        await button('To next breakpoint ⏭').click();
        await button('To next breakpoint ⏭').click();
        await shows(unfolded, '(* 5 (* 4 (factorial 3)))');
        assert.equal(await stack().count(), 4);

        await button('◀ Step back').click();
        await shows(story(), 'Line 4 is next.');
        await button('Step ▶').click();
        await shows(story(), '(factorial 3) starts.');

        // Over the calls on line 4, and then over the last line of this call.
        await button('Step over').click();
        await shows(story(), 'Line 4 is next.');
        await button('Step over').click();
        await shows(story(), '(factorial 3) gave back 6.');
        await shows(unfolded, '(* 5 (* 4 6))');
        assert.deepEqual(errors, []);
    });

    test('the slider moves to any moment, and the output is as it was then', async () => {
        await debugRecursion();
        const slider = page.getByLabel('Move through the run');

        await slider.fill(await slider.getAttribute('max'));
        await shows(story(), 'Finished.');
        await shows(output(), '5! = 120');

        await slider.fill('0');
        await shows(story(), 'Line 1 is next.');
        assert.doesNotMatch(await output().textContent(), /120/);
    });

    test('the function keys work once the focus has fallen back to the page', async () => {
        await debugRecursion();
        await page.evaluate(() => document.activeElement.blur());

        await page.keyboard.press('F8');
        await shows(story(), '(factorial 4) starts.');
        await page.keyboard.press('Shift+F10');
        await shows(story(), 'Line 4 is next.');
        await page.keyboard.press('F11');
        await shows(story(), '(factorial 4) starts.');
    });

    test('a watch is worked out at each step, and can be taken away', async () => {
        await debugRecursion();
        const watched = page.locator('.lispish-row', { hasText: '(* n n)' });

        await page.getByLabel('Add a watch expression').fill('(* n n)');
        await page.getByLabel('Add a watch expression').press('Enter');
        await shows(watched, '25');

        await button('To next breakpoint ⏭').click();
        await shows(watched, '16');

        await button('Stop watching (* n n)').click();
        await watched.waitFor({ state: 'detached' });
    });

    test('shows the items of a flow as they enter its nodes, and breaks on a node', async () => {
        await chooses('Build a pipeline');
        await button('Debug step by step').click();
        const long = page.locator('.lispish-flow button', { hasText: 'long' });

        await long.click();
        await button('To next breakpoint ⏭').click();

        await shows(story(), 'enters long.');
        assert.equal(await long.getAttribute('aria-current'), 'true');
        assert.match(await long.locator('.lispish-item').textContent(), /^"[A-Z]+"$/);
        assert.deepEqual(errors, []);
    });

    test('breaks inside the body of a loop, and shows its variable', async () => {
        const loopVariable = page.locator('.lispish-row').filter({ has: page.locator('dt', { hasText: /^f$/ }) });
        await button('Breakpoint on line 7').click();
        await button('Debug step by step').click();

        await shows(loopVariable, '"Ada"');
        await button('To next breakpoint ⏭').click();
        await shows(loopVariable, '"Grace"');
        assert.deepEqual(errors, []);
    });

    test('breaks in code that another process runs', async () => {
        await setProgram('(defn work []\n  (println "hi"))\n(spawn (fn [] (work)))\n(<! (timeout 300))');
        await button('Breakpoint on line 2').click();
        await button('Debug step by step').click();

        await shows(stack(), '(work)');
        assert.deepEqual(errors, []);
    });

    test('editing while the run is being recorded drops the recording', async () => {
        await button('Debug step by step').click(); // the runtime is still loading
        await setProgram('(+ 1 2)');
        await button('▶ Run').click();
        await shows(output(), '3');

        assert.equal(await page.locator('.lispish-debug-controls').isHidden(), true);
    });

    test('changing the program closes the debugger', async () => {
        await debugRecursion();

        await setProgram('(+ 1 2)');

        await page.locator('.lispish-debug-controls').waitFor({ state: 'hidden' });
        assert.equal(await page.locator('.lispish-line-mark').isHidden(), true);
    });

    test('Stop ends a program that never ends, and Reset brings the example back', async () => {
        await button('▶ Run').click();
        await shows(output(), '(3 5 4)'); // so that the runtime has loaded
        await setProgram('(println "going")\n(defn spin [] (spin))\n(spin)');
        await button('▶ Run').click();
        await shows(output(), 'going');
        await button('Stop').click();
        await shows(output(), 'Stopped.');

        await button('Reset').click();

        assert.match(await page.getByLabel('Lispish program').inputValue(), /def friends/);
    });

    test('the REPL keeps what is defined, behind a short prompt', async () => {
        await button('REPL').click();
        const input = page.getByLabel('Lispish input');
        const log = page.getByRole('log', { name: 'REPL output' });
        await shows(log, 'Type in a lispish form and press enter to execute.');
        assert.equal(await page.locator('.lispish-entry .lispish-prompt').textContent(), '> ');

        await input.fill('(def price 3)');
        await input.press('Enter');
        await shows(log, 'price');
        await input.fill('(* price 4)');
        await input.press('Enter');
        await shows(log, '12');
        assert.deepEqual(errors, []);
    });

});
