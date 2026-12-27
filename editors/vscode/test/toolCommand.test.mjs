import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const require = createRequire(import.meta.url);
const { resolveCommand, notFoundMessage } = require("../toolCommand.js");
const manifest = JSON.parse(fs.readFileSync(new URL("../package.json", import.meta.url)));

const unix = { platform: "linux", home: "/home/ada", env: { PATH: "/usr/bin:/opt/tools" } };
const found = (...files) => ({ isProgram: (file) => files.includes(file) });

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

test("a folder or a file that cannot be run, called lispish on PATH, is passed over", { skip: process.platform === "win32" }, () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "lispish-path-"));
  try {
    const home = path.join(root, "home");
    const installed = path.join(home, ".dotnet", "tools", "lispish");
    fs.mkdirSync(path.dirname(installed), { recursive: true });
    fs.writeFileSync(installed, "", { mode: 0o755 });
    fs.mkdirSync(path.join(root, "folder", "lispish"), { recursive: true });
    fs.mkdirSync(path.join(root, "plain"));
    fs.writeFileSync(path.join(root, "plain", "lispish"), "", { mode: 0o644 });
    const env = { PATH: [path.join(root, "folder"), path.join(root, "plain")].join(":") };
    assert.equal(resolveCommand("lispish", { platform: process.platform, home, env }), installed);
  } finally {
    fs.rmSync(root, { recursive: true });
  }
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
