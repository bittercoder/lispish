import { test } from 'node:test';
import assert from 'node:assert/strict';
import { release } from '../../scripts/release-tags.mjs';

test('a release moves the major, the minor and its own tag', () => {
    assert.deepEqual(release('v1.2.3', ['v1.2.2', 'v1.2.3']),
        { version: '1.2.3', prerelease: false, imageTags: ['1', '1.2', '1.2.3'] });
});

test('a release before 1.0 is treated the same way', () => {
    assert.deepEqual(release('v0.2.0', []).imageTags, ['0', '0.2', '0.2.0']);
});

test('a prerelease has only its exact tag', () => {
    assert.deepEqual(release('v0.2.0-rc.1', ['v0.1.0']),
        { version: '0.2.0-rc.1', prerelease: true, imageTags: ['0.2.0-rc.1'] });
});

test('a fix to an older minor leaves the major where it is', () => {
    assert.deepEqual(release('v1.2.4', ['v1.2.3', 'v1.3.0', 'v1.2.4']).imageTags, ['1.2', '1.2.4']);
});

test('an older patch released late moves neither', () => {
    assert.deepEqual(release('v1.2.3', ['v1.2.4']).imageTags, ['1.2.3']);
});

test('versions are compared as numbers', () => {
    assert.deepEqual(release('v1.10.0', ['v1.9.0', 'v1.9.12']).imageTags, ['1', '1.10', '1.10.0']);
    assert.deepEqual(release('v1.9.0', ['v1.10.0']).imageTags, ['1.9', '1.9.0']);
});

test('prereleases and other majors hold nothing back', () => {
    assert.deepEqual(release('v1.2.3', ['v1.3.0-rc.1', 'v2.0.0', 'vscode-1', 'v9']).imageTags, ['1', '1.2', '1.2.3']);
});

for (const tag of ['0.2.0', 'v0.2', 'v1.2.3.4', 'v01.2.3', 'v1.2.3+build', 'v1.2.3-', 'v1.2.3-rc..1', 'v1.2.3-01',
    'v1.2.3;echo', 'v1.2.3-$(id)', 'v1.2.3\nversion=9', `v1.2.3-${'a'.repeat(130)}`]) {
    test(`${JSON.stringify(tag)} is not a release tag`, () => {
        assert.throws(() => release(tag, []), /is not a release tag/);
    });
}
