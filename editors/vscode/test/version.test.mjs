import assert from "node:assert/strict";
import { test } from "node:test";
import { extensionVersion, lispishVersion } from "../scripts/version.mjs";

test("the extension takes the version of the release", () => {
  assert.deepEqual(extensionVersion("0.5.3"), { version: "0.5.3", publishable: true });
});

test("a prerelease packages under its numbers, and is not for the Marketplace, which takes no suffix", () => {
  assert.deepEqual(extensionVersion("0.6.0-rc.1"), { version: "0.6.0", publishable: false });
});

test("what is not a version is refused", () => {
  for (const bad of ["", "v0.5.3", "0.5", "0.5.3.1"]) assert.throws(() => extensionVersion(bad), /is not a version/, bad);
});

test("with no release version, it is the one in Directory.Build.props", () => {
  assert.match(lispishVersion(), /^\d+\.\d+\.\d+/);
});
