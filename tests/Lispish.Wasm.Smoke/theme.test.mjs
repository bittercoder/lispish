import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { toggled } from '../../src/Lispish.Site/theme.js';

test('the toggle changes what is seen, and follows the system again when that is what was chosen', () => {
    assert.deepEqual(toggled(null, false), { theme: 'dark', stored: 'dark' });
    assert.deepEqual(toggled('dark', false), { theme: 'light', stored: null });
    assert.deepEqual(toggled(null, true), { theme: 'light', stored: 'light' });
    assert.deepEqual(toggled('light', true), { theme: 'dark', stored: null });
    assert.deepEqual(toggled('dark', true), { theme: 'light', stored: 'light' });
});

// WCAG AA for text: 4.5 to 1.
const palette = readFileSync(new URL('../../brand/palette.css', import.meta.url), 'utf8');
const luminance = hex => [1, 3, 5]
    .map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
    .map(c => c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4)
    .reduce((sum, c, i) => sum + c * [0.2126, 0.7152, 0.0722][i], 0);
const contrast = (a, b) => {
    const [dark, light] = [luminance(a), luminance(b)].sort();
    return (light + 0.05) / (dark + 0.05);
};

test('every colour of text can be read on both backgrounds, in both themes', () => {
    const blocks = [...palette.matchAll(/--paper:[^}]*/g)].map(([block]) =>
        Object.fromEntries([...block.matchAll(/--([a-z]+):\s*(#[0-9a-f]{6})/g)].map(m => [m[1], m[2]])));
    assert.equal(blocks.length, 3);
    for (const colours of blocks) {
        for (const text of ['ink', 'muted', 'iris', 'coral', 'teal', 'amber']) {
            for (const background of ['paper', 'surface']) {
                const ratio = contrast(colours[text], colours[background]);
                assert.ok(ratio >= 4.5, `${text} on ${background} is ${ratio.toFixed(2)}`);
            }
        }
    }
});
