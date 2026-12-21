import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { indentMode, nextIndent, openAt } from '../../src/Lispish.Wasm/wwwroot/parinfer.js';

// The cases are shared with the C# port, in tests/parinfer-cases.json: the cursor is marked in them by the marker.
const cases = JSON.parse(readFileSync(new URL('../parinfer-cases.json', import.meta.url), 'utf8'));
const { marker } = cases;
const unmarked = text => text.replace(marker, '');
const cursorOf = text => Math.max(text.indexOf(marker), 0);
const marked = ({ text, cursor }) => text.slice(0, cursor) + marker + text.slice(cursor);

for (const { name, text, expected } of cases.indent) {
    test(`indent mode: ${name}`, () => {
        const result = indentMode(unmarked(text), cursorOf(text));
        if (expected.includes(marker)) assert.equal(marked(result), expected);
        else assert.equal(result.text, expected);
    });
}

for (const { name, text, depth } of cases.open) {
    test(`open brackets: ${name}`, () => assert.equal(openAt(unmarked(text), cursorOf(text) || unmarked(text).length).length, depth));
}

for (const { name, text, expected } of cases.nextIndent) {
    test(`next indent: ${name}`, () => assert.equal(nextIndent(unmarked(text), cursorOf(text)), expected));
}

test('what it gives is settled: doing it again changes nothing', () => {
    for (const text of cases.stable) {
        const once = indentMode(text, text.length).text;
        assert.equal(indentMode(once, once.length).text, once, text);
    }
});
