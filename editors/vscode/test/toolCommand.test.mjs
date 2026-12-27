import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const require = createRequire(import.meta.url);
const { resolveCommand, commandLine, notFoundMessage } = require("../toolCommand.js");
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

// A tool with a package for each platform installs on Windows as lispish.cmd, any other as lispish.exe.
const windows = { platform: "win32", home: "C:\\Users\\John Smith", env: { Path: 'C:\\bin;"C:\\Program Files\\tools"' } };
const globalTools = "C:\\Users\\John Smith\\.dotnet\\tools\\";

test("Windows finds lispish.exe or lispish.cmd on Path and among the global tools, and gives the full path", () => {
  for (const file of ["C:\\bin\\lispish.exe", "C:\\bin\\lispish.cmd", "C:\\Program Files\\tools\\lispish.cmd", `${globalTools}lispish.cmd`, `${globalTools}lispish.exe`]) {
    assert.equal(resolveCommand("lispish", { ...windows, ...found(file) }), file);
  }
});

test("Windows takes the first folder of Path, and the .exe over the .cmd within one", () => {
  const all = found("C:\\bin\\lispish.cmd", "C:\\Program Files\\tools\\lispish.exe", `${globalTools}lispish.exe`);
  assert.equal(resolveCommand("lispish", { ...windows, ...all }), "C:\\bin\\lispish.cmd");
  assert.equal(resolveCommand("lispish", { ...windows, ...found("C:\\bin\\lispish.cmd", "C:\\bin\\lispish.exe") }), "C:\\bin\\lispish.exe");
});

test("Windows resolves a configured lispish.cmd or lispish.exe with no folder, which cmd would look for in the workspace", () => {
  for (const command of ["lispish.cmd", "lispish.exe", "Lispish"]) {
    assert.equal(resolveCommand(command, { ...windows, ...found(`${globalTools}lispish.cmd`) }), `${globalTools}lispish.cmd`, command);
  }
});

test("Windows leaves a configured path alone", () => {
  const command = "D:\\my tools\\lispish.cmd";
  assert.equal(resolveCommand(command, { ...windows, ...found() }), command);
});

test("a .cmd or .bat is run through cmd.exe, with call so that a path with spaces and parentheses stays whole", () => {
  const env = { ComSpec: "C:\\Windows\\system32\\cmd.exe" };
  for (const file of [`${globalTools}lispish.cmd`, "C:\\Program Files (x86)\\lispish.BAT"]) {
    assert.deepEqual(commandLine(file, ["lsp"], { platform: "win32", env }), {
      command: env.ComSpec,
      args: ["/d", "/c", "call", file, "lsp"],
    });
  }
  assert.equal(commandLine("x.cmd", [], { platform: "win32", env: {} }).command, "cmd.exe");
});

test("anything else is run as it is", () => {
  for (const [file, platform] of [[`${globalTools}lispish.exe`, "win32"], ["dotnet", "win32"], ["/opt/lispish.cmd", "linux"]]) {
    assert.deepEqual(commandLine(file, ["dap"], { platform, env: {} }), { command: file, args: ["dap"] });
  }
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
