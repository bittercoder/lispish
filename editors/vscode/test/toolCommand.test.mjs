import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import fs from "node:fs";
import path from "node:path";

const require = createRequire(import.meta.url);
const { resolveCommand, notFoundMessage } = require("../toolCommand.js");
const manifest = JSON.parse(fs.readFileSync(new URL("../package.json", import.meta.url)));

const unix = { platform: "linux", home: "/home/ada", env: { PATH: "/usr/bin:/opt/tools" } };
const found = (...files) => ({ exists: (file) => files.includes(file) });

test("the servers are subcommands of lispish by default", () => {
  const props = manifest.contributes.configuration.properties;
  assert.equal(props["lispish.server.command"].default, "lispish");
  assert.deepEqual(props["lispish.server.args"].default, ["lsp"]);
  assert.equal(props["lispish.debug.command"].default, "lispish");
  assert.deepEqual(props["lispish.debug.args"].default, ["dap"]);
});

test("lispish on PATH is run as written", () => {
  const file = path.posix.join("/opt/tools", "lispish");
  assert.equal(resolveCommand("lispish", { ...unix, ...found(file, "/home/ada/.dotnet/tools/lispish") }), "lispish");
});

test("lispish that is not on PATH is looked for where dotnet puts global tools", () => {
  assert.equal(resolveCommand("lispish", { ...unix, ...found("/home/ada/.dotnet/tools/lispish") }), "/home/ada/.dotnet/tools/lispish");
});

test("Windows looks for the .exe, and reads Path", () => {
  const options = { platform: "win32", home: "C:\\Users\\ada", env: { Path: "C:\\bin" } };
  const tool = "C:\\Users\\ada\\.dotnet\\tools\\lispish.exe";
  assert.equal(resolveCommand("lispish", { ...options, ...found(tool) }), tool);
  assert.equal(resolveCommand("lispish", { ...options, ...found("C:\\bin\\lispish.exe", tool) }), "lispish");
});

test("lispish that is nowhere is null", () => {
  assert.equal(resolveCommand("lispish", { ...unix, ...found() }), null);
});

test("a command the settings name is left alone", () => {
  for (const command of ["dotnet", "/opt/lispish/lispish", "lispish-lsp"])
    assert.equal(resolveCommand(command, { ...unix, ...found() }), command);
});

test("the message for a missing lispish says how to install it and which setting to change", () => {
  const message = notFoundMessage("lispish.server.command");
  assert.match(message, /dotnet tool install --global lispish/);
  assert.match(message, /lispish\.server\.command/);
});
