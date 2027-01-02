// The Playground, used as a person uses it, in the Chrome that is installed. It needs the built site:
//   pnpm site:build && npm ci --prefix tests/Lispish.Browser && node --test "tests/Lispish.Browser/*.test.mjs"
import assert from 'node:assert/strict';
import { after, before, beforeEach, describe, test } from 'node:test';
import { chromium } from 'playwright-core';
import { serveSite } from './server.mjs';

describe('the Playground', { timeout: 300_000 }, () => {
    let server;
    let browser;
    let page;
    let address;
    const errors = [];

    before(async () => {
        const served = await serveSite();
        server = served.server;
        address = `${served.site}repl.html`;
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

    test('the introduction can be dismissed, and stays so', async () => {
        const introduction = page.getByRole('heading', { name: 'Lisp in ten seconds' });
        await button('Dismiss the introduction').click();
        await introduction.waitFor({ state: 'hidden' });

        await page.reload();
        await button('▶ Run').waitFor();
        assert.equal(await introduction.isVisible(), false);
        await debugRecursion();
        await button('Close debugger').click();
        assert.equal(await introduction.isVisible(), false);

        await page.evaluate(() => localStorage.clear());
        assert.deepEqual(errors, []);
    });

    async function debugRecursion() {
        await chooses('Watch it recurse');
        await button('Breakpoint on line 2').click();
        await button('Debug step by step').click();
        await shows(story(), '(factorial 5) starts.');
    }

    // The REPL, once the runtime has answered, so that what is typed is suggested for.
    async function startRepl() {
        await button('REPL').click();
        const input = page.getByLabel('Lispish input');
        await input.fill('(+ 40 2)');
        await input.press('Enter');
        await shows(page.getByRole('log', { name: 'REPL output' }), '42');
        return input;
    }

    test('help opens a dialog that says what a REPL is, and runs nothing under it', async () => {
        const dialog = page.getByRole('dialog');
        await button('REPL').click();
        await button('Help').click();
        await shows(dialog, 'What is a REPL?');
        await shows(dialog, 'Recall earlier input');
        await dialog.locator('pre .lispish-head').first().waitFor(); // the example is coloured as code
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

    test('the REPL log starts tall, grows with what is in it, and never makes the page scroll', async () => {
        const input = await startRepl();
        const log = page.getByRole('log', { name: 'REPL output' });
        const heightOf = () => log.evaluate(e => e.getBoundingClientRect().height);
        const pageScrolls = () => page.evaluate(() => document.documentElement.scrollHeight > innerHeight);
        const atStart = await heightOf();
        assert.ok(atStart >= 400, `${atStart}`);

        await page.getByRole('button', { name: 'Stop', exact: true, disabled: true }).waitFor(); // until then Enter is ignored
        await input.fill('(doseq [i (range 100)] (println i))');
        await input.press('Enter');
        await shows(log, '99');
        assert.ok(await heightOf() > atStart + 100);
        assert.equal(await pageScrolls(), false);

        const whenFull = await heightOf();
        await input.fill('(+ 1\n\n\n\n\n\n\n\n2');
        // the log gives up room to a tall input
        await page.waitForFunction(before => document.querySelector('.lispish-log').offsetHeight < before - 100
            && document.documentElement.scrollHeight <= innerHeight, whenFull);
        assert.deepEqual(errors, []);
    });

    test('the page is called Try It!, and ?mode= chooses the mode it opens in', async () => {
        const heading = page.getByRole('heading', { name: 'Try It!' });
        const mode = () => new URL(page.url()).searchParams.get('mode');
        const program = page.getByLabel('Lispish program');
        const prompt = page.getByLabel('Lispish input');
        await heading.waitFor();
        await page.getByRole('link', { name: 'Try It!' }).first().waitFor();
        await shows(page.locator('.lispish-mode-label'), 'Mode');

        await page.goto(`${address}?mode=repl`);
        await prompt.waitFor();
        assert.equal(await button('REPL').getAttribute('aria-pressed'), 'true');
        assert.equal(await program.isVisible(), false);

        await button('Playground').click();
        assert.equal(mode(), 'playground');
        await button('REPL').click();
        assert.equal(mode(), 'repl');

        await page.goto(`${address}?mode=playground`);
        await program.waitFor();
        await page.goto(`${address}?mode=nonsense`);
        await program.waitFor();
        assert.deepEqual(errors, []);
    });

    test('the doc card shows a suggestion’s kind, signature and example, coloured as code', async () => {
        await button('REPL').click();
        await page.getByRole('status').filter({ hasText: /Loading/ }).waitFor({ state: 'hidden' });
        await page.getByLabel('Lispish input').pressSequentially('(for', { delay: 100 });
        const docCard = page.locator('.lispish-doc-card:visible');

        await shows(docCard, 'macro');
        await shows(docCard.locator('.lispish-doc-card-name'), 'for');
        await shows(docCard.locator('.lispish-doc-card-signature .lispish-head'), 'for');
        await shows(docCard.locator('.lispish-doc-card-example'), ':when');
        await shows(docCard.locator('code.lispish-doc-card-keyword'), ':let');
        assert.deepEqual(errors, []);
    });

    test('the doc card marks an old form as obsolete and says what to write instead', async () => {
        const input = await startRepl();
        await input.pressSequentially('(define', { delay: 100 });
        const docCard = page.locator('.lispish-doc-card:visible');

        await shows(docCard.locator('.lispish-retired-badge'), 'obsolete');
        await shows(docCard.locator('.lispish-doc-card-advice'), 'defn');
        assert.deepEqual(errors, []);
    });

    test('runs a program and shows what it printed and gave', async () => {
        await button('▶ Run').click();
        await shows(output(), 'Hello, Grace!');
        await shows(output(), '(3 5 4)');
        await page.locator('.lispish-party').waitFor();
        assert.deepEqual(errors, []);
    });

    test('More examples offers a card for each, and runs the one chosen', async () => {
        const dialog = page.getByRole('dialog');
        const chosen = page.locator('.lispish-extra-sample');
        const card = name => dialog.locator('.lispish-example-card').filter({ has: page.locator('strong', { hasText: name }) });
        await chosen.waitFor({ state: 'hidden' });

        await button('More examples…').click();
        await shows(dialog, 'Concurrency');
        await page.keyboard.press('F8'); // does nothing while the dialog is open
        await card('Actors').click();
        await dialog.waitFor({ state: 'hidden' });
        assert.equal(await page.locator('.lispish-story').isVisible(), false);
        assert.match(await page.getByLabel('Lispish program').inputValue(), /defserver account/);
        assert.equal(await chosen.getAttribute('aria-pressed'), 'true');

        await button('▶ Run').click();
        await shows(output(), ':refused');

        await chooses('Say hello');
        assert.equal(await chosen.getAttribute('aria-pressed'), 'false');
        await chosen.click();
        assert.match(await page.getByLabel('Lispish program').inputValue(), /defserver account/);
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

    const variables = () => page.locator('.lispish-variables');
    const watches = () => page.locator('.lispish-watched');
    const row = (panel, key) => panel.locator('.lispish-row').filter({ has: page.locator('.lispish-key', { hasText: new RegExp(`^${key}$`) }) });

    async function debugShop() {
        await setProgram('(def basket [{:fruit "fig" :qty 3} {:fruit "kiwi" :qty 1}])\n(def shop {:name "corner" :basket basket})\n(println "done")');
        await button('Debug step by step').click();
        await shows(story(), 'Line 1 is next.');
        const slider = page.getByLabel('Move through the run');
        await slider.fill(await slider.getAttribute('max'));
        await shows(story(), 'Finished.');
    }

    test('a variable opens into its keys and items, and stays open from step to step', async () => {
        await debugShop();
        const shop = row(variables(), 'shop');
        assert.match(await shop.textContent(), /\{:basket \[/);
        assert.match(await shop.textContent(), /2 keys/);
        await shop.locator('.lispish-shown .lispish-string').first().waitFor(); // coloured as code

        await shop.getByRole('button', { expanded: false }).click();
        await shows(row(variables(), ':name'), '"corner"');
        assert.equal(await shop.locator('.lispish-shown').count(), 0);
        await row(variables(), ':basket').getByRole('button', { expanded: false }).click();
        await shows(row(variables(), '0'), '{:fruit "fig" :qty 3}');

        await button('◀ Step back').click();
        await shows(row(variables(), ':name'), '"corner"');
        assert.deepEqual(errors, []);
    });

    test('a part of a value can be watched, from a button that shows when the row is pointed at', async () => {
        await debugShop();
        await row(variables(), 'shop').getByRole('button', { expanded: false }).click();
        const name = row(variables(), ':name');
        const watch = name.getByRole('button', { name: 'Watch (get shop :name)' });
        assert.equal(await watch.evaluate(element => getComputedStyle(element).opacity), '0');

        await name.hover();
        await watch.hover();
        await watch.getByText('Watch this variable').waitFor();
        const [icon, tip] = [await watch.boundingBox(), await watch.locator('.lispish-tip').boundingBox()];
        assert.ok(tip.x >= icon.x + icon.width, 'the tooltip is to the right of its button');
        await watch.click();

        await shows(row(watches(), '\\(get shop :name\\)'), '"corner"');
        await button('Stop watching (get shop :name)').click();
        await row(watches(), '\\(get shop :name\\)').waitFor({ state: 'detached' });
        assert.deepEqual(errors, []);
    });

    test('a value opens in a popup, as a table or laid out as code', async () => {
        await debugShop();
        const basket = row(variables(), 'basket');
        await basket.hover();
        await basket.getByRole('button', { name: 'Open basket in inspector' }).click();
        const dialog = page.getByRole('dialog');
        const firstCells = () => dialog.locator('tbody tr td:nth-child(2)').allTextContents();

        assert.deepEqual(await dialog.locator('thead th').allTextContents(), ['#', ':fruit', ':qty']);
        await dialog.getByRole('button', { name: ':qty' }).click();
        assert.deepEqual(await firstCells(), ['"kiwi"', '"fig"']);

        await dialog.getByRole('button', { name: 'Pretty print' }).click();
        await shows(dialog.locator('pre'), '{:fruit "kiwi" :qty 1}');
        await dialog.locator('pre .lispish-string').first().waitFor();

        await page.keyboard.press('F10'); // the run does not move under the popup
        await page.keyboard.press('Escape');
        await dialog.waitFor({ state: 'hidden' });
        await shows(story(), 'Finished.');
        assert.deepEqual(errors, []);
    });

    test('the popup goes into what is in a value, and back out', async () => {
        await debugShop();
        const shop = row(variables(), 'shop');
        await shop.hover();
        await shop.getByRole('button', { name: 'Open shop in inspector' }).click();
        const dialog = page.getByRole('dialog');

        await dialog.locator('tbody').getByRole('button', { name: /^\[\{:fruit/ }).click();
        await shows(dialog.locator('.lispish-inspector-path'), '(get shop :basket)');
        assert.equal(await dialog.locator('tbody tr').count(), 2);

        await dialog.getByRole('navigation').getByRole('button', { name: 'shop' }).click();
        await shows(dialog.locator('thead'), 'key');
        await dialog.getByRole('button', { name: 'Close' }).click();
        await dialog.waitFor({ state: 'hidden' });
        assert.deepEqual(errors, []);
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
        const loopVariable = page.locator('.lispish-row').filter({ has: page.locator('.lispish-key', { hasText: /^f$/ }) });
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
        // Enter does not evaluate while a run is going on, and the echo of the form is there before the run has ended.
        await shows(log.locator('.lispish-value'), 'price');
        await page.locator('.lispish-repl-status .lispish-status:empty').waitFor({ state: 'attached' });
        await input.fill('(* price 4)');
        await input.press('Enter');
        await shows(log.locator('.lispish-value'), '12');
        assert.deepEqual(errors, []);
    });

    test('the form that the cursor is in is explained at every place in it', async () => {
        const input = await startRepl();
        const signatureLine = page.locator('.lispish-signature-line:visible');
        const card = page.locator('.lispish-signature-card:visible');
        const place = async (code, after) => {
            await input.fill(code);
            await input.evaluate((area, at) => area.setSelectionRange(at, at), code.indexOf(after) + after.length);
            await input.press('Shift'); // the line follows the keys that are let go
        };
        await input.fill('(if');
        await page.locator('.lispish-suggestions:visible').waitFor();
        await input.press('Escape'); // closes the suggestion list, which the panel gives way to
        await shows(signatureLine, '(if test then [else])');
        await shows(card, '(if false "yes")');

        await place('(let [dog 5] ($ "test {dog}"))', 'te');
        await shows(signatureLine, '($ [binding...]');
        await place('(let [dog 5] ($ "test {dog}"))', '[d');
        await shows(signatureLine, '[name value ...]');
    });

    test('the calls around the cursor are listed, and one can be chosen to read about', async () => {
        const input = await startRepl();
        const panel = page.locator('.lispish-signature-panel:visible');
        const card = page.locator('.lispish-signature-card:visible');
        await input.fill('(when true (inc ');
        await shows(card.locator('.lispish-doc-card-name'), 'inc');
        assert.equal(await card.locator('.lispish-doc-card-signature').count(), 0);
        await panel.locator('.lispish-stair-lines path').waitFor();
        assert.equal(await panel.locator('.lispish-stair-lines path').count(), 1);
        await panel.locator('.lispish-context-row').filter({ hasText: '(when' }).click();
        await shows(card.locator('.lispish-doc-card-name'), 'when');

        await input.press('Escape');
        await panel.waitFor({ state: 'hidden' });
        await input.fill('(if ');
        await panel.waitFor();
        await input.blur();
        await panel.waitFor({ state: 'hidden' });
        assert.deepEqual(errors, []);
    });

    test('a local name is offered as one, with the line that declares it', async () => {
        const input = await startRepl();
        await input.pressSequentially('(let [total 1] (+ to');
        const docCard = page.locator('.lispish-doc-card:visible');
        await shows(docCard, 'Declared on line 1');
        assert.equal(await docCard.locator('.lispish-kind-badge').textContent(), 'local');
        assert.match(await docCard.textContent(), /A let name\..*\(let \[total 1\]/);
    });

    test('the values of a parameter are in the hint, and offered with their descriptions', async () => {
        const input = await startRepl();
        const hint = page.locator('.lispish-signature-hint:visible');
        const list = page.locator('.lispish-suggestions:visible');
        for (const code of ['(supervisor ', '(spawn supervisor ']) {
            await input.fill('');
            await input.pressSequentially(code);
            await shows(hint, 'strategy: :one-for-one  :one-for-all  :rest-for-one');
            assert.equal(await list.count(), 0);
        }

        await input.pressSequentially(':one-for-a');
        await shows(list, ':one-for-all');
        await shows(page.locator('.lispish-doc-card:visible'), 'ends the others too');
        await input.fill('');
        await input.pressSequentially('(supervisor :)');
        await input.press('ArrowLeft');
        await input.press('Control+Space');
        await shows(list, ':rest-for-one');
        assert.deepEqual(errors, []);
    });

    test('what the REPL has defined is suggested and explained', async () => {
        const input = await startRepl();
        await input.fill('(defenum Shade :light :dark)\n(defn paint [(shade :type Shade)] shade)');
        await input.press('Enter');
        await shows(page.getByRole('log', { name: 'REPL output' }).locator('.lispish-value'), 'paint');
        await page.locator('.lispish-repl-status .lispish-status:empty').waitFor({ state: 'attached' });

        await input.pressSequentially('(paint ');

        await shows(page.locator('.lispish-signature-line:visible'), '(paint (shade :type Shade))');
        await shows(page.locator('.lispish-signature-hint:visible'), 'shade: :light  :dark');
        assert.deepEqual(errors, []);
    });

    test('members, keys and cases are offered from types, closed or half written', async () => {
        const input = await startRepl();
        const list = page.locator('.lispish-suggestions:visible');
        const typeAt = async (code, after) => {
            await input.fill('');
            await input.fill(code);
            await input.evaluate((area, at) => area.setSelectionRange(at, at), after);
            await input.press('Control+Space');
        };
        const union = '(defunion Shape (circle r) (sq s))\n';
        for (const [code, mark, expected] of [
            ['(defn f [(s :type String)] (.| s))', '|', 'ToUpper'],
            ['(defn f [(s :type String)] (.| s', '|', 'ToUpper'],
            [`${union}(defn f [(s :type Shape)] (match s (|)))`, '|', 'circle r'],
            [`${union}(defn f [(s :type Shape)] (match s (|`, '|', 'circle r'],
            ['(defn f [(o :type (one-of :a :b))] (= o :|', '|', ':a'],
            ['(defrecord Order [id total])\n(defn f [(o :type Order)] (:| o))', '|', ':total'],
        ]) {
            await typeAt(code.replace(mark, ''), code.indexOf(mark));
            await shows(list, expected);
            await input.press('Escape');
        }
        assert.deepEqual(errors, []);
    });

    test('types are offered and explained where they are written, closed or half written', async () => {
        const input = await startRepl();
        const list = page.locator('.lispish-suggestions:visible');
        const card = page.locator('.lispish-doc-card:visible');
        await input.pressSequentially('(defn f [(x :type Integ');
        await shows(list, 'Integer');
        await shows(card, 'A whole number of any size.');
        await input.fill('');
        await input.pressSequentially('(defn f [(x :type (wh');
        await shows(list, 'where');
        await shows(card, '(where type test description)');
        await input.press('Escape');
        await input.fill('');
        await input.pressSequentially('(defn f [(x :type (Integer ');
        await shows(page.locator('.lispish-signature-line:visible'), '(Integer [:min n] [:max n])');
        await input.pressSequentially(':min 0) String');
        await page.locator('.lispish-type:visible').filter({ hasText: 'String' }).first().waitFor({ timeout: 10_000 });
        assert.deepEqual(errors, []);
    });

    // Where a character of the program is on the page.
    const spotOf = text => page.evaluate(wanted => {
        const painted = document.querySelector('.lispish-playground .lispish-painted');
        const walker = document.createTreeWalker(painted, NodeFilter.SHOW_TEXT);
        const at = painted.textContent.indexOf(wanted);
        let seen = 0;
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            if (at < seen + node.data.length) {
                const range = document.createRange();
                range.setStart(node, at - seen);
                range.setEnd(node, at - seen + 1);
                const box = range.getBoundingClientRect();
                return { x: box.left + box.width / 2, y: box.top + box.height / 2 };
            }
            seen += node.data.length;
        }
    }, text);

    const pointAt = async text => {
        const { x, y } = await spotOf(text);
        await page.mouse.move(x, y);
    };

    test('what is wrong is underlined, said and put right, with a bracket still open', async () => {
        const marks = page.locator('.lispish-problem-mark');
        const card = page.locator('.lispish-hover-card');
        const program = page.getByLabel('Lispish program');
        await setProgram('(defn f [(n :type Integer)] n)\n(def total 1)\n(f "a")\n(println totl)\n(defn g [x]\n  (+ x 1)');
        await marks.filter({ hasText: '"a"' }).waitFor();

        // The mark is under what it is about, on the site's own styles, and keeps its colour while more is typed.
        const marked = await marks.filter({ hasText: '"a"' }).boundingBox();
        const spot = await spotOf('"a"');
        assert.ok(Math.abs(marked.y + marked.height / 2 - spot.y) < 3, `${marked.y} ${spot.y}`);
        assert.ok(spot.x > marked.x && spot.x < marked.x + marked.width, `${marked.x} ${spot.x}`);
        await program.press('End');
        const ends = tail => page.waitForFunction(
            wanted => document.querySelector('.lispish-playground textarea').value.endsWith(wanted), tail);
        await program.pressSequentially(' ');
        await ends('1) )');
        await program.pressSequentially(';');
        await ends(')) ;');
        assert.equal(await marks.filter({ hasText: '"a"' }).getAttribute('data-severity'), 'error');

        // The page may still be scrolling to the cursor, which closes the card, so it is pointed at until it stays. A card
        // opened before the program is checked again has no links, and is closed and opened again.
        const link = card.getByRole('button', { name: /is declared here, line 1/ });
        for (let tries = 0; tries < 20 && !await link.isVisible(); tries++) {
            await page.mouse.move(0, 0);
            await card.waitFor({ state: 'hidden' });
            await pointAt('"a"');
            await page.waitForTimeout(500);
        }
        await shows(card, 'n must be');
        await link.click();
        assert.equal(await program.evaluate(e => e.selectionStart < e.value.indexOf('\n')), true);
        for (let tries = 0; tries < 20 && !await card.isVisible(); tries++) {
            await page.mouse.move(0, 0);
            await pointAt('"a"');
            await page.waitForTimeout(500);
        }
        await page.mouse.move(0, 0);
        await card.waitFor({ state: 'hidden' });

        await pointAt('totl');
        await card.getByRole('button', { name: 'Apply fix' }).click();
        await page.waitForFunction(() => document.querySelector('.lispish-playground textarea').value.includes('(println total)'));
        await marks.filter({ hasText: 'totl' }).waitFor({ state: 'detached' });
        await program.press('ControlOrMeta+z');
        assert.match(await program.inputValue(), /totl/);
        assert.deepEqual(errors, []);
    });

    test('a comment typed where brackets are waiting goes after them', async () => {
        const program = page.getByLabel('Lispish program');
        const becomes = wanted => page.waitForFunction(
            text => document.querySelector('.lispish-playground textarea').value === text, wanted);
        const start = async () => {
            await setProgram('(f "a")');
            await page.locator('.lispish-painted span').first().waitFor();
            await setProgram('');
            await program.pressSequentially('(g x ');
            await becomes('(g x )');
        };

        // Typed without waiting, so that answers are overtaken.
        await start();
        await program.pressSequentially(';; note');
        await becomes('(g x) ;; note');

        await start();
        await program.press('Backspace');
        await becomes('(g x)');
        await program.pressSequentially(';');
        await becomes('(g x);');
        assert.deepEqual(errors, []);
    });

    test('a name is described where the pointer is on it', async () => {
        await setProgram('(defn square [(n :type Integer)] (* n n))\n(square 2');
        // The signature card is about the last call, so the name is pointed at where it is defined, which it is not about.
        await page.getByLabel('Lispish program').blur();
        await pointAt('square 2');
        await shows(page.locator('.lispish-hover-card'), '(defn square [(n :type Integer)]');
        assert.deepEqual(errors, []);
    });

    // The card for the name at a piece of the program, once the pointer has rested on it.
    async function hoverOn(text) {
        const card = page.locator('.lispish-hover-card');
        await page.mouse.move(0, 0);
        await card.waitFor({ state: 'hidden' });
        await pointAt(text);
        await card.waitFor();
        return card;
    }

    const clear = (a, b) => a.x + a.width <= b.x || b.x + b.width <= a.x || a.y + a.height <= b.y || b.y + b.height <= a.y;

    const filler = count => Array.from({ length: count }, (_, i) => `(def a${i} ${i})\n`).join('');

    test('the hover card opens above the line, and below it at the top of the window', async () => {
        await setProgram(`${filler(14)}(println (inc 1))\n`);
        await page.getByLabel('Lispish program').blur();
        const line = await spotOf('println');
        let box = await (await hoverOn('println')).boundingBox();
        assert.ok(box.y + box.height < line.y, `${box.y + box.height} ${line.y}`);

        await setProgram('(println 1)\n' + filler(40));
        await page.getByLabel('Lispish program').blur();
        await page.getByLabel('Lispish program').evaluate(e => scrollBy(0, e.getBoundingClientRect().top - 90));
        const top = await spotOf('println');
        box = await (await hoverOn('println')).boundingBox();
        assert.ok(box.y > top.y, `${box.y} ${top.y}`);
        assert.deepEqual(errors, []);
    });

    test('the hover card leaves out what the signature card says, and keeps clear of it', async () => {
        const program = page.getByLabel('Lispish program');
        const signatureCard = page.locator('.lispish-signature-card:visible');
        await setProgram(`${filler(6)}(defn doubled [xs] (map inc xs))\n`);
        await hoverOn('defn'); // so that the runtime is there to be asked about the call
        await program.evaluate(e => {
            const at = e.value.indexOf('inc xs');
            e.focus();
            e.setSelectionRange(at, at);
        });
        await program.press('Shift');
        await shows(signatureCard, 'map');

        await page.mouse.move(0, 0);
        await pointAt('map');
        await page.waitForTimeout(1000);
        assert.equal(await page.locator('.lispish-hover-card').isVisible(), false);

        const card = await hoverOn('defn');
        const box = await card.boundingBox();
        for (const popup of ['.lispish-signature-panel:visible', '.lispish-signature-card:visible']) {
            assert.ok(clear(box, await page.locator(popup).boundingBox()), popup);
        }

        await program.press('F1');
        await card.waitFor();
        assert.deepEqual(errors, []);
    });

    test('a problem is shown while the suggestion list is open, without the description', async () => {
        const program = page.getByLabel('Lispish program');
        await setProgram('(println totl)\n');
        await page.locator('.lispish-problem-mark').filter({ hasText: 'totl' }).waitFor();
        await program.press('ControlOrMeta+End');
        await program.pressSequentially('(ma');
        await page.locator('.lispish-suggestions:visible').waitFor();
        const card = await hoverOn('totl');
        await shows(card, 'totl');
        assert.equal(await card.locator('.lispish-hover-doc').count(), 0);
        assert.deepEqual(errors, []);
    });

    test('a problem that says how the name is called is shown without the description, until F1', async () => {
        const program = page.getByLabel('Lispish program');
        await setProgram(`(defn f [x] x)\n(f 1 2)\n`);
        await page.locator('.lispish-problem-mark').first().waitFor();
        await program.blur();
        const card = await hoverOn('f 1 2');
        await shows(card, '(f x)');
        assert.equal(await card.locator('.lispish-hover-doc').count(), 0);

        await program.evaluate(e => {
            const at = e.value.indexOf('f 1 2');
            e.focus();
            e.setSelectionRange(at, at);
        });
        await program.press('F1');
        await card.locator('.lispish-hover-doc').waitFor();
        assert.deepEqual(errors, []);
    });

    test('pressing the mouse in the program closes the hover card', async () => {
        await setProgram('(println 1)\n');
        await page.getByLabel('Lispish program').blur();
        const card = await hoverOn('println');
        await page.mouse.down();
        await card.waitFor({ state: 'hidden' });
        await page.mouse.up();
        assert.deepEqual(errors, []);
    });

    test('a place link scrolls to a declaration that is out of view', async () => {
        const card = page.locator('.lispish-hover-card');
        const program = page.getByLabel('Lispish program');
        await setProgram(`(defn f [(n :type Integer)] n)\n${'\n'.repeat(80)}(f "a")`);
        await page.locator('.lispish-problem-mark').filter({ hasText: '"a"' }).waitFor();
        await program.press('ControlOrMeta+End');
        await program.press('ArrowLeft');
        await program.press('ArrowLeft');
        const link = card.getByRole('button', { name: /is declared here, line 1/ });
        // The page may still be scrolling to the cursor, which closes the card, so it is asked for until it stays.
        for (let tries = 0; tries < 20 && !await link.isVisible(); tries++) {
            await program.press('F1');
            await page.waitForTimeout(500);
        }
        await link.click();
        assert.ok(await program.evaluate(e => {
            const top = e.getBoundingClientRect().top;
            const box = e.closest('.lispish-editor').getBoundingClientRect();
            return top >= Math.max(0, box.top - 20) && top < Math.min(innerHeight, box.bottom);
        }));
        assert.deepEqual(errors, []);
    });

    test('the hover card is opened, used and left from the keyboard', async () => {
        const card = page.locator('.lispish-hover-card');
        const program = page.getByLabel('Lispish program');
        await setProgram('(def total 1)\n(println totl)');
        await page.locator('.lispish-problem-mark').filter({ hasText: 'totl' }).waitFor();

        await program.press('ControlOrMeta+End');
        await program.press('ArrowLeft');
        await program.press('F1');
        await page.locator('.lispish-hover-card:focus').waitFor();
        await page.keyboard.press('Escape');
        await card.waitFor({ state: 'hidden' });
        await page.locator('textarea:focus').waitFor();

        await program.press('F1');
        await page.locator('.lispish-hover-card:focus').waitFor();
        await page.keyboard.press('Tab');
        await page.keyboard.press('Enter');
        await page.waitForFunction(() => document.querySelector('.lispish-playground textarea').value.includes('(println total)'));
        assert.deepEqual(errors, []);
    });

    test('a hover card opened before the program is checked again gains its place link', async () => {
        const program = page.getByLabel('Lispish program');
        await setProgram('(defn f [(n :type Integer)] n)\n(f "a")\n');
        await page.locator('.lispish-problem-mark').filter({ hasText: '"a"' }).waitFor();
        await program.press('ControlOrMeta+End');
        await program.pressSequentially(' ');
        await program.evaluate(e => {
            const at = e.value.indexOf('"a"');
            e.setSelectionRange(at, at);
        });
        await program.press('F1');
        await page.locator('.lispish-hover-card').getByRole('button', { name: /is declared here, line 1/ }).waitFor();
        assert.deepEqual(errors, []);
    });

    test('a name being typed is not marked as unknown while names are offered for it', async () => {
        const program = page.getByLabel('Lispish program');
        const mark = page.locator('.lispish-problem-mark').filter({ hasText: 'printl' });
        await setProgram('(nope)');
        await page.locator('.lispish-problem-mark').first().waitFor(); // the runtime has loaded
        await setProgram('');
        await program.pressSequentially('(printl');
        await page.locator('.lispish-suggestions:visible').waitFor();
        const row = page.locator('.lispish-suggestion-detail').first();
        assert.equal((await row.textContent()).includes(' - '), false);
        await page.waitForTimeout(2000); // past the pause before the program is checked
        assert.equal(await mark.count(), 0);

        await program.press('Escape');
        await mark.waitFor();
        assert.deepEqual(errors, []);
    });
});
