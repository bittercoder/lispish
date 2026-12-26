import assert from "node:assert/strict";
import { test } from "node:test";
import fs from "node:fs";
import path from "node:path";

const root = new URL("../..", import.meta.url).pathname;

test("CI runs every JavaScript test", () => {
    const action = fs.readFileSync(path.join(root, ".github/actions/test/action.yml"), "utf8");
    const command = action.split("\n").find((line) => line.includes("node --test"));
    const run = [...command.matchAll(/"([^"]+)"/g)].flatMap(([, pattern]) => fs.globSync(pattern, { cwd: root }));
    const all = ["tests", "editors"].flatMap((folder) => fs.globSync(`${folder}/**/*.test.mjs`, { cwd: root, exclude: (p) => p.includes("node_modules") }));
    assert.deepEqual(all.filter((file) => !run.includes(file)), []);
});
