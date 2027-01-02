// The home page's cards, used as a person uses them, in the Chrome that is installed. It needs the built site:
//   pnpm site:build && npm ci --prefix tests/Lispish.Browser && node --test "tests/Lispish.Browser/*.test.mjs"
import assert from 'node:assert/strict';
import { after, before, describe, test } from 'node:test';
import { chromium } from 'playwright-core';
import { serveSite } from './server.mjs';

describe('the home page\'s cards', { timeout: 120_000 }, () => {
    let server;
    let browser;
    let address;

    before(async () => {
        const served = await serveSite();
        server = served.server;
        address = `${served.site}index.html`;
        browser = await chromium.launch({ channel: 'chrome' });
    });

    after(async () => {
        await browser?.close();
        server?.kill();
    });

    // The page's clock is the test's to move, so that no test waits for the cards.
    async function open(options = {}) {
        const page = await browser.newPage({ viewport: { width: 1200, height: 900 }, ...options });
        await page.clock.install();
        await page.goto(address);
        await page.locator('.carousel.ready').waitFor();
        return page;
    }

    const position = page => page.locator('.courses').evaluate(track => Math.round(track.scrollLeft));

    // Scrolling is smooth, and is drawn by the browser rather than by the page's clock.
    async function moves(page, from) {
        await page.waitForFunction(
            from => Math.round(document.querySelector('.courses').scrollLeft) !== from, from, { polling: 100 });
    }

    async function stays(page) {
        const before = await position(page);
        await page.clock.runFor(20_000);
        await new Promise(done => setTimeout(done, 500));
        assert.equal(await position(page), before);
    }

    const button = (page, name) => page.getByRole('button', { name, exact: true });

    test('move along by themselves', async () => {
        const page = await open();
        await page.clock.runFor(6_500);
        await moves(page, 0);
        await page.close();
    });

    test('wait while pointed at, while focused, and once paused', async () => {
        const page = await open();

        await page.locator('.courses > li').first().hover();
        await stays(page);
        await page.mouse.move(0, 0);

        await page.getByRole('link', { name: 'Expressive macros' }).focus();
        await stays(page);
        await page.getByRole('link', { name: 'Expressive macros' }).blur();

        await button(page, 'Pause the cards').click();
        await page.mouse.move(0, 0);
        await stays(page);

        await button(page, 'Play the cards').click();
        await page.mouse.move(0, 0);
        await page.clock.runFor(6_500);
        await moves(page, 0);
        await page.close();
    });

    test('go on and back with the buttons', async () => {
        const page = await open();
        await button(page, 'Next card').click();
        await moves(page, 0);
        await button(page, 'Previous card').click();
        await page.waitForFunction(() => document.querySelector('.courses').scrollLeft < 2, null, { polling: 100 });
        await page.close();
    });

    test('move along again after a button is clicked and the mouse moves away', async () => {
        const page = await open();
        await button(page, 'Next card').click();
        await moves(page, 0);
        await page.mouse.move(0, 0);
        await new Promise(done => setTimeout(done, 1000));
        const after = await position(page);
        await page.clock.runFor(6_500);
        await moves(page, after);
        await page.close();
    });

    test('go two cards on for two quick presses', async () => {
        const page = await open();
        await button(page, 'Next card').click();
        await button(page, 'Next card').click();
        const two = await page.locator('.courses > li').evaluateAll(
            cards => Math.round(cards[2].offsetLeft - cards[0].offsetLeft));
        await page.waitForFunction(
            two => Math.abs(document.querySelector('.courses').scrollLeft - two) < 2, two, { polling: 100 });
        await page.close();
    });

    test('stop for a finger that swipes them, and not for one that scrolls the page', async () => {
        const page = await open({ viewport: { width: 375, height: 760 }, hasTouch: true, isMobile: true });
        const session = await page.context().newCDPSession(page);
        // The finger is moved a step at a time. Chrome's synthesizeScrollGesture does not move it at all on Linux.
        const swipe = async (xDistance, yDistance) => {
            await page.locator('.courses').scrollIntoViewIfNeeded();
            const box = await page.locator('.courses').boundingBox();
            const x = box.x + box.width / 2;
            const y = box.y + box.height / 2;
            const touch = (type, touchPoints) => session.send('Input.dispatchTouchEvent', { type, touchPoints });
            await touch('touchStart', [{ x, y }]);
            for (let i = 1; i <= 10; i++) {
                await touch('touchMove', [{ x: x + xDistance * i / 10, y: y + yDistance * i / 10 }]);
            }
            await touch('touchEnd', []);
        };

        const top = await page.evaluate(() => scrollY);
        await swipe(0, -100);
        await page.waitForFunction(top => scrollY > top, top, { polling: 100 });
        await button(page, 'Pause the cards').waitFor();
        assert.equal(await position(page), 0);
        await swipe(-200, 0);
        await moves(page, 0);
        await button(page, 'Play the cards').waitFor();
        await page.close();
    });

    test('do not move by themselves for a reader who asks for less motion', async () => {
        const page = await open({ reducedMotion: 'reduce' });
        await stays(page);
        assert.equal(await page.locator('.carousel-play').isVisible(), false);
        await button(page, 'Next card').click();
        await moves(page, 0);
        await page.close();
    });

    test('are all on show without a script', async () => {
        const page = await browser.newPage({ javaScriptEnabled: false });
        await page.goto(address);
        const cards = page.locator('.courses > li');
        assert.equal(await cards.count(), 9);
        const sizes = await page.locator('.courses').evaluate(track => [track.scrollWidth, track.clientWidth]);
        assert.equal(sizes[0], sizes[1]);
        assert.equal(await page.locator('.carousel-controls').isVisible(), false);
        await page.close();
    });
});
