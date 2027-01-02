import assert from 'node:assert/strict';
import { test } from 'node:test';
import { nextPosition } from '../../src/Lispish.Site/carousel.js';

test('the cards move a card at a time, and go round at either end', () => {
    assert.equal(nextPosition(0, 300, 900, 1), 300);
    assert.equal(nextPosition(800, 300, 900, 1), 900);
    assert.equal(nextPosition(899.5, 300, 900, 1), 0);
    assert.equal(nextPosition(900, 300, 900, -1), 600);
    assert.equal(nextPosition(100, 300, 900, -1), 0);
    assert.equal(nextPosition(0, 300, 900, -1), 900);
});
