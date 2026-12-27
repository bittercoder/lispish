import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const { outdatedMessage } = require("../toolVersion");

// Stands in for running "<command> --version".
const prints = (output) => async () => output;

test("a lispish older than 0.6.0 is reported with its version and how to update it", async () => {
  const message = await outdatedMessage("lispish", { run: prints("lispish 0.5.3\n") });
  assert.equal(
    message,
    'lispish 0.5.3 is too old: run "dotnet tool update --global lispish". This extension needs 0.6.0 or later, and ran lispish.'
  );
});

test("versions are compared by number, not by text", async () => {
  assert.match(await outdatedMessage("lispish", { run: prints("lispish 0.4.10") }), /0\.4\.10/);
  assert.equal(await outdatedMessage("lispish", { run: prints("lispish 0.10.0") }), null);
});

test("0.6.0, later versions and their prereleases are new enough", async () => {
  for (const version of ["0.6.0", "0.6.1", "1.0.0", "0.6.0-rc.1"]) {
    assert.equal(await outdatedMessage("lispish", { run: prints(`lispish ${version}\n`) }), null, version);
  }
});

test("a full path to lispish is checked", async () => {
  for (const command of ["/home/me/.dotnet/tools/lispish", "C:\\tools\\lispish.exe"]) {
    assert.match(await outdatedMessage(command, { run: prints("lispish 0.5.0") }), /0\.5\.0/, command);
  }
});

test("a command that is not lispish is not run", async () => {
  let ran = false;
  const run = async () => ((ran = true), "lispish 0.1.0");
  for (const command of ["dotnet", undefined]) assert.equal(await outdatedMessage(command, { run }), null);
  assert.equal(ran, false);
});

test("a tool that cannot be asked is left to fail when it is started", async () => {
  assert.equal(await outdatedMessage("lispish", { run: prints("something else") }), null);
  assert.equal(await outdatedMessage("lispish", { run: async () => Promise.reject(new Error("no .NET")) }), null);
});

test("a lispish.cmd is asked its version through cmd.exe", async () => {
  let ran;
  const execFile = (command, args, options, done) => ((ran = [command, args]), done(null, "lispish 0.5.2"));
  const command = "C:\\Users\\John Smith\\.dotnet\\tools\\lispish.cmd";
  assert.match(await outdatedMessage(command, { platform: "win32", env: {}, execFile }), /0\.5\.2 is too old/);
  assert.deepEqual(ran, ["cmd.exe", ["/d", "/c", "call", command, "--version"]]);
});
