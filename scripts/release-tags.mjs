// What a pushed tag releases: the version that the build is given, and the tags that its container images get.
//   node scripts/release-tags.mjs v0.2.0 >> "$GITHUB_OUTPUT"
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

const number = '(0|[1-9]\\d*)';
const part = '(?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*)';
const pattern = new RegExp(`^v${number}\\.${number}\\.${number}(-${part}(?:\\.${part})*)?$`);

// An image tag can't be longer.
const longest = 128;

export function parse(tag) {
    const match = pattern.exec(tag);
    if (!match || tag.length > longest) return null;
    const [, major, minor, patch, prerelease] = match;
    return { version: tag.slice(1), prerelease: prerelease !== undefined, numbers: [major, minor, patch].map(Number) };
}

// Compares two lists of three numbers, from the major down.
const compare = (a, b) => a[0] - b[0] || a[1] - b[1] || a[2] - b[2];

/**
 * @param {string} tag the tag being released, such as v0.2.0 or v0.2.0-rc.1
 * @param {string[]} existing every tag of the repository
 */
export function release(tag, existing) {
    const made = parse(tag);
    if (!made) {
        throw new Error(`${JSON.stringify(tag)} is not a release tag. Write it as v1.2.3, or v1.2.3-rc.1 for a prerelease.`);
    }

    const { version, prerelease, numbers } = made;
    if (prerelease) return { version, prerelease, imageTags: [version] };

    // A tag such as 1 or 1.2 stays on the highest release under it, so a fix to an older one doesn't take it back.
    const released = existing.map(parse).filter(other => other && !other.prerelease);
    const highest = length => !released.some(other =>
        numbers.slice(0, length).every((n, i) => other.numbers[i] === n) && compare(other.numbers, numbers) > 0);
    const imageTags = [1, 2].filter(highest).map(length => numbers.slice(0, length).join('.'));
    return { version, prerelease, imageTags: [...imageTags, version] };
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
    try {
        const existing = execFileSync('git', ['tag', '--list', 'v*'], { encoding: 'utf8' }).split('\n').filter(Boolean);
        const { version, prerelease, imageTags } = release(process.argv[2] ?? '', existing);
        console.log(`version=${version}\nprerelease=${prerelease}\nimage-tags=${imageTags.join(' ')}`);
    } catch (error) {
        console.error(error.message);
        process.exitCode = 1;
    }
}
