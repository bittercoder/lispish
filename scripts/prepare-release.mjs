// Turns the notes in changes/ into a release: picks its version, writes its part of CHANGELOG.md, puts the version
// where it is written down, and removes the notes.
//   node scripts/prepare-release.mjs [--version 0.7.0] [--summary "What it is about."] >> "$GITHUB_OUTPUT"
import { readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';
import { parse } from './release-tags.mjs';

const bumps = ['patch', 'minor', 'major'];
const types = ['added', 'changed', 'fixed'];
const noteName = /^\d{4}-\d{2}-\d{2}-[a-z0-9]+(-[a-z0-9]+)*\.md$/;
const notePattern = /^---\nbump: (\S+)\ntype: (\S+)\n---\n([\s\S]*)$/;

export function parseNote(name, text) {
    const fail = problem => { throw new Error(`changes/${name}: ${problem}. changes/README.md shows how to write one.`); };
    if (!noteName.test(name)) fail('name it as 2026-01-31-what-changed.md');
    const match = notePattern.exec(text.replaceAll('\r\n', '\n'));
    if (!match) fail('start it with ---, a bump: line, a type: line and ---');
    const [, bump, type, body] = match;
    if (!bumps.includes(bump)) fail(`bump is ${bumps.join(', ')}, not ${bump}`);
    if (!types.includes(type)) fail(`type is ${types.join(', ')}, not ${type}`);
    if (!body.trim()) fail('say what changed');
    if (/^#/m.test(body)) fail('leave headings out');
    return { name, bump, type, body: body.trim() };
}

export function readNotes(root) {
    const folder = join(root, 'changes');
    return readdirSync(folder)
        .filter(name => name !== 'README.md' && !name.startsWith('.'))
        .sort()
        .map(name => parseNote(name, readFileSync(join(folder, name), 'utf8')));
}

export function nextVersion(current, notes) {
    if (notes.length === 0) throw new Error('There are no notes in changes/, so there is nothing to release.');
    const [major, minor, patch] = parse(`v${current}`).numbers;
    const bump = Math.max(...notes.map(note => bumps.indexOf(note.bump)));
    return [`${major}.${minor}.${patch + 1}`, `${major}.${minor + 1}.0`, `${major + 1}.0.0`][bump];
}

export function changelogSection(version, date, summary, notes) {
    let section = `## ${version} - ${date}\n`;
    if (summary) section += `\n${summary.trim()}\n`;
    for (const type of types) {
        const of = notes.filter(note => note.type === type);
        if (of.length === 0) continue;
        section += `\n### ${type[0].toUpperCase()}${type.slice(1)}\n\n`;
        section += of.map(note => `- ${note.body.replace(/\n(?=.)/g, '\n  ')}\n`).join('');
    }
    return section;
}

function rewrite(file, pattern, replacement) {
    const text = readFileSync(file, 'utf8');
    if (!pattern.test(text)) throw new Error(`${file} has nothing that matches ${pattern}, so its version can't be set.`);
    writeFileSync(file, text.replace(pattern, replacement));
}

/** A page of the site, with the versions it shows of the current Lispish set to this one. */
export function withVersion(text, version) {
    const series = version.split('.').slice(0, 2).join('.');
    return text
        .replace(/^( +\(:lispish ")\d+\.\d+(?=")/gm, `$1${series}`)
        .replace(/(ghcr\.io\/bittercoder\/lispish(?:-web)?:|`lispish:)\d+\.\d+(?!\.?\d)/g, `$1${series}`)
        .replace(/(Include="Lispish" Value=")\d+\.\d+(?=")/g, `$1${series}`)
        .replace(/(this is Lispish )\d+\.\d+\.\d+(?=\.$)/gm, `$1${version}`);
}

/** Prepares the release in the repository at root, and returns its version. */
export function prepare(root, { version, summary, date }) {
    const props = join(root, 'Directory.Build.props');
    const current = /<LispishVersion>([^<]+)<\/LispishVersion>/.exec(readFileSync(props, 'utf8'))?.[1];
    const notes = readNotes(root);
    const released = version || nextVersion(current, notes);
    const parsed = parse(`v${released}`);
    if (!parsed) throw new Error(`${JSON.stringify(released)} is not a version. Write it as 1.2.3, or 1.2.3-rc.1.`);
    const order = parsed.numbers.map((n, i) => n - parse(`v${current}`).numbers[i]).find(n => n !== 0) ?? 0;
    if (order <= 0) throw new Error(`${released} is not after ${current}, the version there is.`);

    rewrite(props, /<LispishVersion>[^<]+</, `<LispishVersion>${released}<`);
    // A prerelease is only packed: its notes wait for the release.
    if (parsed.prerelease) return { version: released, prerelease: true };

    // The package of the release before this one is what this one must not break.
    rewrite(join(root, 'src/Lispish.Abstractions/Lispish.Abstractions.csproj'),
        /<PackageValidationBaselineVersion>[^<]+</, `<PackageValidationBaselineVersion>${current}<`);
    rewrite(join(root, 'site/editor-setup.md'), /lispish-\d+\.\d+\.\d+\.vsix/g, `lispish-${released}.vsix`);

    const site = join(root, 'site');
    for (const name of readdirSync(site, { recursive: true }).filter(name => name.endsWith('.md'))) {
        const file = join(site, name);
        const text = readFileSync(file, 'utf8');
        // The upgrading page shows upgrades from older versions.
        const versioned = name === 'upgrading.md' ? text : withVersion(text, released);
        const made = versioned.replaceAll('{{next}}', released);
        if (made !== text) writeFileSync(file, made);
    }

    const changelog = join(root, 'CHANGELOG.md');
    const before = readFileSync(changelog, 'utf8');
    const at = before.indexOf('\n## ') + 1;
    writeFileSync(changelog, `${before.slice(0, at)}${changelogSection(released, date, summary, notes)}\n${before.slice(at)}`);

    for (const note of notes) rmSync(join(root, 'changes', note.name));
    return { version: released, prerelease: false };
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
    try {
        const { values } = parseArgs({ options: { version: { type: 'string' }, summary: { type: 'string' } } });
        const root = resolve(import.meta.dirname, '..');
        const made = prepare(root, { ...values, date: new Date().toISOString().slice(0, 10) });
        console.log(`version=${made.version}\nprerelease=${made.prerelease}`);
    } catch (error) {
        console.error(error.message);
        process.exitCode = 1;
    }
}
