import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { test } from "node:test";
import { nextVersion, parseNote, prepare, readNotes } from "../../scripts/prepare-release.mjs";

const root = new URL("../..", import.meta.url).pathname;
const note = (bump, type, body) => `---\nbump: ${bump}\ntype: ${type}\n---\n${body}\n`;

function repository(t, notes) {
    const folder = fs.mkdtempSync(path.join(os.tmpdir(), "release-"));
    t.after(() => fs.rmSync(folder, { recursive: true }));
    const files = {
        "Directory.Build.props": "<LispishVersion>0.6.4</LispishVersion>",
        "src/Lispish.Abstractions/Lispish.Abstractions.csproj": "<PackageValidationBaselineVersion>0.6.3</PackageValidationBaselineVersion>",
        "site/loops.md": "Loops are new in {{next}}.\n",
        "site/start.md": '  (:lispish "{{series}}")\nSuch as `lispish-{{version}}.vsix`.\n',
        "CHANGELOG.md": "# Changelog\n\n## 0.6.4 - 2026-12-28\n\n- Old.\n",
        "changes/README.md": "How to write a note.\n",
        ...Object.fromEntries(Object.entries(notes).map(([name, text]) => [`changes/${name}`, text])),
    };
    for (const [name, text] of Object.entries(files)) {
        fs.mkdirSync(path.dirname(path.join(folder, name)), { recursive: true });
        fs.writeFileSync(path.join(folder, name), text);
    }
    return { folder, read: name => fs.readFileSync(path.join(folder, name), "utf8") };
}

test("every note in changes/ can be released", () => {
    readNotes(root);
});

// Where a page says which Lispish to use, a number would be out of date after the next release.
function hardCoded(text, version) {
    const series = version.split("-")[0].split(".").slice(0, 2).join("\\.");
    const number = `(?:${series}(?!\\.?\\d)|${series}\\.\\d+|\\{\\{next\\}\\})`;
    const uses = [':lispish "', "lispish(?:-web)?:", '"Lispish" Value="', 'lispish\\.abstractions" Version="',
        "lispish-(?=[^ `]*\\.vsix)", "this is Lispish "];
    return text.match(new RegExp(`(?:${uses.join("|")})${number}`, "g")) ?? [];
}

test("a page that names the current version where a token goes is found", () => {
    const written = ['(:lispish "0.8")', "lispish:0.8-net10.0", "lispish-web:0.8.0", '"Lispish" Value="0.8"',
        "lispish-0.8.0.vsix", "this is Lispish 0.8.0.", '(:lispish "{{next}}")'];
    for (const text of written) assert.notDeepEqual(hardCoded(text, "0.8.0"), [], text);
    const fine = ['(:lispish "0.6")', "New in 0.8.0.", "0.88 ms", '(:lispish "{{series}}")', "lispish:{{series}}"];
    for (const text of fine) assert.deepEqual(hardCoded(text, "0.8.0"), [], text);
});

test("the pages write tokens for the current version, and only tokens that there are", () => {
    const version = /<LispishVersion>([^<]+)</.exec(fs.readFileSync(path.join(root, "Directory.Build.props"), "utf8"))[1];
    const pages = fs.readdirSync(path.join(root, "site"), { recursive: true }).filter(name => name.endsWith(".md"))
        .map(name => `site/${name}`);
    // GitHub shows the READMEs as they are written, so they can't use tokens.
    for (const name of [...pages, "README.md", "editors/vscode/README.md"]) {
        const text = fs.readFileSync(path.join(root, name), "utf8");
        // The upgrading page shows upgrades from older versions.
        if (name !== "site/upgrading.md") assert.deepEqual(hardCoded(text, version), [], `${name}: write a token`);
        // The main README names the tokens to say how they are written.
        if (name === "README.md") continue;
        const known = name.startsWith("site/") ? ["{{version}}", "{{series}}", "{{next}}"] : [];
        const tokens = text.match(/\{\{\s*\w+\s*\}\}/g) ?? [];
        assert.deepEqual(tokens.filter(token => !known.includes(token)), [], name);
    }
});

test("the highest bump picks the version", () => {
    const of = (...bumps) => nextVersion("0.6.4", bumps.map(bump => ({ bump })));
    assert.equal(of("patch", "patch"), "0.6.5");
    assert.equal(of("patch", "minor"), "0.7.0");
    assert.equal(of("major", "minor"), "1.0.0");
    assert.throws(() => of(), /nothing to release/);
});

test("a release writes the notes into the changelog and sets the version", t => {
    const { folder, read } = repository(t, {
        "2026-12-30-second.md": note("patch", "fixed", "Second fix."),
        "2026-12-29-first.md": note("patch", "fixed", "First fix,\non two lines."),
        "2026-12-31-new.md": note("patch", "added", "A new form."),
    });

    assert.deepEqual(prepare(folder, { summary: "Small things.", date: "2027-01-02" }), { version: "0.6.5", prerelease: false });

    assert.equal(read("CHANGELOG.md"), "# Changelog\n\n## 0.6.5 - 2027-01-02\n\nSmall things.\n\n### Added\n\n- A new form.\n\n"
        + "### Fixed\n\n- First fix,\n  on two lines.\n- Second fix.\n\n## 0.6.4 - 2026-12-28\n\n- Old.\n");
    assert.match(read("Directory.Build.props"), />0\.6\.5</);
    assert.match(read("src/Lispish.Abstractions/Lispish.Abstractions.csproj"), />0\.6\.4</);
    assert.equal(read("site/loops.md"), "Loops are new in 0.6.5.\n");
    // Filled by each build of the site.
    assert.equal(read("site/start.md"), '  (:lispish "{{series}}")\nSuch as `lispish-{{version}}.vsix`.\n');
    assert.deepEqual(fs.readdirSync(path.join(folder, "changes")), ["README.md"]);
});

test("a prerelease only sets the version", t => {
    const { folder, read } = repository(t, { "2026-12-29-a.md": note("minor", "added", "A.") });

    assert.deepEqual(prepare(folder, { version: "0.7.0-rc.1", date: "2027-01-02" }), { version: "0.7.0-rc.1", prerelease: true });

    assert.match(read("Directory.Build.props"), />0\.7\.0-rc\.1</);
    assert.equal(read("site/loops.md"), "Loops are new in {{next}}.\n");
    assert.equal(readNotes(folder).length, 1);
});

test("a version that does not come next is refused", t => {
    const { folder } = repository(t, {});
    assert.throws(() => prepare(folder, { version: "0.6.4" }), /0\.6\.4 is not after 0\.6\.4/);
    assert.throws(() => prepare(folder, { version: "v1" }), /is not a version/);
});

test("a note that is written wrongly says how", () => {
    assert.throws(() => parseNote("loops.md", note("patch", "added", "A.")), /name it as 2026-01-31-what-changed\.md/);
    assert.throws(() => parseNote("2026-12-29-a.md", "A."), /start it with ---/);
    assert.throws(() => parseNote("2026-12-29-a.md", note("big", "added", "A.")), /bump is patch, minor, major, not big/);
    assert.throws(() => parseNote("2026-12-29-a.md", note("patch", "new", "A.")), /type is added, changed, fixed, not new/);
    assert.throws(() => parseNote("2026-12-29-a.md", note("patch", "added", "")), /say what changed/);
});
