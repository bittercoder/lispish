import assert from 'node:assert/strict';
import { test } from 'node:test';
import { indentMode, nextIndent, openAt } from '../../src/Lispish.Wasm/wwwroot/parinfer.js';

// "|" marks the cursor in both the text given and the text expected.
function run(marked) {
    const cursor = marked.indexOf('|');
    return indentMode(marked.replace('|', ''), cursor);
}
const shows = (before, after) => {
    const { text, cursor } = run(before);
    assert.equal(`${text.slice(0, cursor)}|${text.slice(cursor)}`, after);
};

test('the brackets that a line leaves open are closed at its end, with the cursor kept before them', () => {
    shows('(foo|', '(foo|)');
    shows('(foo (bar|', '(foo (bar|))');
    shows('{:a 1|', '{:a 1|}');
    shows('#{1 2|', '#{1 2|}');
    shows('#(1 2|', '#(1 2|)');
});

test('typing a closing bracket over an inferred one leaves it as it is', () => {
    shows('(foo)|)', '(foo)|');
    shows('(foo (bar)|))', '(foo (bar)|)');
});

test('a space typed before the inferred brackets stays', () => shows('(foo |)', '(foo |)'));

test('a line that is indented less than an open form closes it', () => {
    shows('(defn f [x]\n  (inc x|', '(defn f [x]\n  (inc x|))');
    shows('(a (b\n  c|', '(a (b)\n  c|)');
    shows('(a\n(b|', '(a)\n(b|)');
});

test('a line that is indented more than an open form is inside it', () => {
    shows('(a\n b|', '(a\n b|)');
    shows('(a\n b\n c|', '(a\n b\n c|)');
});

test('brackets typed at the end of a line follow the indentation of the lines below', () => {
    assert.equal(indentMode('(a (b c))\n  d', 0).text, '(a (b c)\n  d)');
    assert.equal(indentMode('(a (b c)\n  d)', 0).text, '(a (b c)\n  d)');
    assert.equal(indentMode('(a (b c\n  d))', 0).text, '(a (b c)\n  d)');
});

test('closing brackets in the middle of a line stay', () => {
    assert.equal(indentMode('(a (b) c', 0).text, '(a (b) c)');
    assert.equal(indentMode('(a (b) c))', 0).text, '(a (b) c)');
});

test('a closing bracket that matches nothing is dropped', () => {
    assert.equal(indentMode(')', 0).text, '');
    assert.equal(indentMode('(a} b', 0).text, '(a b)');
    assert.equal(indentMode('(a)\n)', 0).text, '(a)\n');
});

test('blank lines and comment lines do not close anything', () => {
    assert.equal(indentMode('(a\n\n; note\n  b', 0).text, '(a\n\n; note\n  b)');
    assert.equal(indentMode('(a\n   ; note\n  b', 0).text, '(a\n   ; note\n  b)');
});

test('the brackets go before a comment at the end of a line', () => {
    assert.equal(indentMode('(foo ; note', 0).text, '(foo) ; note');
    assert.equal(indentMode('(foo) ; (not code', 0).text, '(foo) ; (not code');
});

test('strings hide brackets, and a string that runs over lines does not take an indent', () => {
    assert.equal(indentMode('(f "a (b"', 0).text, '(f "a (b")');
    assert.equal(indentMode('(f "a\n)b"', 0).text, '(f "a\n)b")');
    assert.equal(indentMode('(f "a\\"(")', 0).text, '(f "a\\"(")');
    assert.equal(indentMode('(f "x\n  y" z', 0).text, '(f "x\n  y" z)');
});

test('characters that are brackets are not brackets', () => {
    assert.equal(indentMode('(f #\\( #\\)', 0).text, '(f #\\( #\\))');
    assert.equal(indentMode('(f #\\)', 0).text, '(f #\\))');
});

test('block comments hide brackets', () => {
    assert.equal(indentMode('(f #| ( |# 1', 0).text, '(f #| ( |# 1)');
    assert.equal(indentMode('(f #|\n(\n|# 1', 0).text, '(f #|\n(\n|# 1)');
});

test('whitespace between the code and brackets that are dropped goes with them, except before the cursor', () => {
    assert.equal(indentMode('(foo   )', 0).text, '(foo)');
    shows('(foo  |)', '(foo  |)');
    assert.equal(indentMode('(foo   ', 0).text, '(foo)   ');
});

test('the cursor in a comment or after the code keeps its place', () => {
    shows('(foo) ; no|te', '(foo) ; no|te');
    shows('(foo ; no|te', '(foo) ; no|te');
    shows('(foo  |', '(foo  |)');
});

test('the cursor on a later line keeps its place when brackets are added on an earlier one', () => {
    shows('(a\n  b\n|', '(a\n  b)\n|');
    shows('(a (b\n    c)\n|', '(a (b\n    c))\n|');
});

test('text that needs nothing is not changed', () => {
    for (const text of ['', '(a b)', '(defn f [x]\n  (+ x 1))\n\n(f 2)', '  ; just a comment\n', '"str']) {
        assert.equal(indentMode(text, 0).text, text);
    }
});

test('how deep the cursor is, and which brackets are open there', () => {
    assert.equal(openAt('(a (b', 5).length, 2);
    assert.equal(openAt('(a (b)', 6).length, 1);
    assert.equal(openAt('(a "(b', 6).length, 1);
    assert.equal(openAt('(a ; (b', 7).length, 1);
    assert.equal(openAt('(a)', 0).length, 0);
});

test('a new line is indented as the form around the cursor is: its body, or its elements', () => {
    assert.equal(nextIndent('(defn f [x]', 11), '  ');
    assert.equal(nextIndent('(foo (bar', 9), '       '); // two past the bracket of the innermost form
    assert.equal(nextIndent('{:a 1', 5), ' ');
    assert.equal(nextIndent('#{1', 3), '  ');
    assert.equal(nextIndent('(a)', 3), '');
    assert.equal(nextIndent('  (a\n   b', 9), '    ');
});

test('what it gives is settled: doing it again changes nothing', () => {
    for (const text of ['(a (b\n  c', '(f "x\n  y" (g', ')) (a}\n  (b', '(foo ; c\n\n  (bar #\\) baz', '{:a (1\n :b 2', '#{1 (2\n   3']) {
        const once = indentMode(text, text.length).text;
        assert.equal(indentMode(once, once.length).text, once, text);
    }
});

test('text that ends inside a string or a block comment is left alone, so that no brackets pile up in it', () => {
    shows('(print "he|)', '(print "he|)');
    shows('(print "he|', '(print "he|');
    assert.equal(indentMode('(a #| open (', 0).text, '(a #| open (');
    shows('(print "he"|', '(print "he"|)');
});

test('spaces at the end of a line inside a string are part of it', () => {
    assert.equal(indentMode('(f "a  \nb")', 0).text, '(f "a  \nb")');
    assert.equal(indentMode('(f "a  \nb" ', 0).text, '(f "a  \nb") ');
});
