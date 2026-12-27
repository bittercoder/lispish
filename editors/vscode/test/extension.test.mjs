import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import Module from "node:module";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

const require = createRequire(import.meta.url);
const manifest = JSON.parse(fs.readFileSync(new URL("../package.json", import.meta.url)));

test("every command the extension registers is contributed, and every activation event names one", () => {
  const commands = new Set(manifest.contributes.commands.map((c) => c.command));
  for (const c of ["lispish.showLiveFlows", "lispish.attachFlows", "lispish.detachFlows", "lispish.watchFlow", "lispish.showFlowGraph", "lispish.showRunningFlows"]) assert.ok(commands.has(c), c);
  for (const e of manifest.activationEvents.filter((e) => e.startsWith("onCommand:"))) assert.ok(commands.has(e.slice("onCommand:".length)), e);
  const props = manifest.contributes.configuration.properties;
  assert.equal(props["lispish.flow.autoOpen"].default, true);
  assert.equal(props["lispish.flow.liveHints"].default, true);
  assert.equal(props["lispish.flow.live"].default, false);
});

// A VS Code that records what the extension registers, to see that activating it runs and wires what it should.
function fakeVscode() {
  const registered = { commands: new Map(), inlay: null, panels: [] };
  const disposable = { dispose() {} };
  class Emitter { constructor() { this.event = () => disposable; } fire() {} dispose() {} }
  const vscode = {
    registered,
    EventEmitter: Emitter,
    Uri: { file: (p) => ({ fsPath: p, toString: () => "file://" + p }), parse: (s) => ({ toString: () => s }) },
    ViewColumn: { Beside: -2, One: 1 },
    InlayHintKind: { Parameter: 2 },
    InlayHint: class { constructor(position, label, kind) { Object.assign(this, { position, label, kind }); } },
    Position: class { constructor(line, character) { Object.assign(this, { line, character }); } },
    DebugAdapterExecutable: class {},
    workspace: { getConfiguration: () => ({ get: (k) => ({ autoOpen: true, liveHints: true }[k]) }), onDidChangeTextDocument: () => disposable, workspaceFolders: [] },
    window: { createWebviewPanel: (...a) => { const p = { args: a, webview: { html: "", cspSource: "csp:", asWebviewUri: (u) => ({ toString: () => "wv:" + u.fsPath }), onDidReceiveMessage: () => disposable, postMessage: async () => true }, reveal() {}, onDidDispose: () => disposable }; registered.panels.push(p); return p; }, activeTextEditor: undefined, showInformationMessage() {} },
    commands: { registerCommand: (id, fn) => (registered.commands.set(id, fn), disposable) },
    languages: { registerInlayHintsProvider: (_, provider) => ((registered.inlay = provider), disposable) },
    debug: { registerDebugAdapterDescriptorFactory: () => disposable, registerDebugAdapterTrackerFactory: () => disposable, registerDebugConfigurationProvider: () => disposable },
  };
  return vscode;
}

test("activating registers the live panel's commands and inlay hints, and opens the panel with a locked-down page", async () => {
  const vscode = fakeVscode();
  const load = Module._load;
  Module._load = function (request, ...rest) {
    if (request === "vscode") return vscode;
    if (request === "vscode-languageclient/node") return { LanguageClient: class { start() { return Promise.resolve(); } stop() {} } };
    return load.call(this, request, ...rest);
  };
  try {
    const ext = require("../extension.js");
    const context = { subscriptions: [], extensionPath: new URL("..", import.meta.url).pathname, secrets: { get: async () => undefined, store: async () => {}, delete: async () => {} }, globalState: { get: () => undefined, update: async () => {} } };
    const api = await ext.activate(context);
    assert.ok(api.flows.onFlowState);
    for (const c of ["lispish.showLiveFlows", "lispish.attachFlows", "lispish.detachFlows", "lispish.watchFlow"]) assert.ok(vscode.registered.commands.has(c), c);
    vscode.registered.commands.get("lispish.showLiveFlows")();
    const panel = vscode.registered.panels.at(-1);
    assert.match(panel.webview.html, /Content-Security-Policy/);
    assert.match(panel.webview.html, /wv:.*flow-live\.js/);
    assert.deepEqual(await vscode.registered.inlay.provideInlayHints({ lineCount: 1, lineAt: () => ({ text: "" }), uri: { fsPath: "/x.lsp" } }), []);
    ext.deactivate();
  } finally {
    Module._load = load;
  }
});

// Loads the extension afresh, over a client whose starts finish only when the test says, and a lispish that is a script.
async function withExtension(version, body) {
  const vscode = fakeVscode();
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), "lispish-"));
  const command = path.join(folder, "lispish");
  const asked = path.join(folder, "asked");
  fs.writeFileSync(command, `#!/bin/sh\necho asked >> "${asked}"\necho lispish ${version}\n`, { mode: 0o755 });
  const errors = [];
  let debugAdapter;
  vscode.workspace.getConfiguration = (section) => ({ get: (key) => (key === "command" ? command : key === "args" ? [section] : undefined) });
  vscode.window.showErrorMessage = (message) => errors.push(message);
  vscode.debug.registerDebugAdapterDescriptorFactory = (_, factory) => ((debugAdapter = factory), { dispose() {} });
  const clients = [];
  class LanguageClient {
    constructor() { this.running = false; clients.push(this); }
    start() {
      return new Promise((resolve, reject) => {
        this.started = () => ((this.running = true), resolve());
        this.failed = () => reject(new Error("connection closed"));
      });
    }
    async stop() { this.running = false; }
  }
  const load = Module._load;
  Module._load = function (request, ...rest) {
    if (request === "vscode") return vscode;
    if (request === "vscode-languageclient/node") return { LanguageClient };
    return load.call(this, request, ...rest);
  };
  try {
    delete require.cache[require.resolve("../extension.js")];
    const ext = require("../extension.js");
    const context = { subscriptions: [], extensionPath: folder, secrets: {}, globalState: {} };
    const timesAsked = () => (fs.existsSync(asked) ? fs.readFileSync(asked, "utf8").trim().split("\n").length : 0);
    await body({ ext, context, clients, errors, timesAsked, debugAdapter: () => debugAdapter, run: (id) => vscode.registered.commands.get(id)() });
  } finally {
    Module._load = load;
  }
}

const tick = () => new Promise((resolve) => setTimeout(resolve, 20));

// The version is asked of a real process, so how long a client takes to be made depends on the machine.
async function made(clients, count) {
  while (clients.length < count) await tick();
}
const unixOnly = { skip: process.platform === "win32" };

test("restarting while the server is starting leaves one server", unixOnly, () =>
  withExtension("0.6.0", async ({ ext, context, clients, run }) => {
    const activated = ext.activate(context);
    await tick();
    await made(clients, 1);
    const restarted = run("lispish.restartServer");
    await tick();
    assert.equal(clients.length, 1, "the second server waits for the first to have started");
    clients[0].started();
    await made(clients, 2);
    clients[1].started();
    await Promise.all([activated, restarted]);
    assert.deepEqual(clients.map((c) => c.running), [false, true]);
    await ext.deactivate();
  }));

test("deactivating while the server is starting stops it", unixOnly, () =>
  withExtension("0.6.0", async ({ ext, context, clients }) => {
    const activated = ext.activate(context);
    await tick();
    const deactivated = ext.deactivate();
    await made(clients, 1);
    clients[0].started();
    await Promise.all([activated, deactivated]);
    assert.equal(clients[0].running, false);
  }));

test("a new enough lispish is asked its version once, however often the server is restarted", unixOnly, () =>
  withExtension("0.6.0", async ({ ext, context, clients, run, timesAsked, debugAdapter }) => {
    const activated = ext.activate(context);
    await made(clients, 1);
    clients[0].started();
    await activated;
    const restarted = run("lispish.restartServer");
    await made(clients, 2);
    clients[1].started();
    await restarted;
    await debugAdapter().createDebugAdapterDescriptor();
    assert.equal(timesAsked(), 1);
    await ext.deactivate();
  }));

// The client library answers a server that exits with several errors of its own, which would bury this one.
test("an old lispish is not started, and the message says to update it", unixOnly, () =>
  withExtension("0.5.2", async ({ ext, context, clients, errors }) => {
    await ext.activate(context);
    assert.equal(clients.length, 0);
    assert.equal(errors.length, 1);
    assert.match(errors[0], /lispish 0\.5\.2 is too old: run "dotnet tool update --global lispish"/);
  }));

test("a server that does not stop in time does not keep the next one from starting", unixOnly, () =>
  withExtension("0.6.0", async ({ ext, context, clients, run }) => {
    const activated = ext.activate(context);
    await made(clients, 1);
    clients[0].started();
    await activated;
    clients[0].stop = async () => Promise.reject(new Error("Stopping the server timed out"));
    const restarted = run("lispish.restartServer");
    await made(clients, 2);
    clients[1].started();
    await restarted;
    assert.equal(clients[1].running, true);
    await ext.deactivate();
  }));

test("the debugger asks an old lispish again, as it may have been updated", unixOnly, () =>
  withExtension("0.5.2", async ({ ext, context, clients, timesAsked, debugAdapter }) => {
    await ext.activate(context);
    await assert.rejects(debugAdapter().createDebugAdapterDescriptor(), /too old/);
    await assert.rejects(debugAdapter().createDebugAdapterDescriptor(), /too old/);
    assert.equal(timesAsked(), 3, "once for the server, and once for each launch");
    await ext.deactivate();
  }));

test("on Windows both servers of a .cmd are started through cmd.exe", async () => {
  const command = "C:\\Users\\John Smith\\.dotnet\\tools\\lispish.cmd";
  const vscode = fakeVscode();
  vscode.workspace.getConfiguration = (section) => ({ get: (key) => (key === "command" ? command : key === "args" ? [section] : undefined) });
  vscode.DebugAdapterExecutable = class { constructor(command, args) { Object.assign(this, { command, args }); } };
  let debugAdapter, server;
  vscode.debug.registerDebugAdapterDescriptorFactory = (_, factory) => ((debugAdapter = factory), { dispose() {} });
  const load = Module._load;
  const platform = Object.getOwnPropertyDescriptor(process, "platform");
  const comSpec = process.env.ComSpec;
  Module._load = function (request, ...rest) {
    if (request === "vscode") return vscode;
    if (request === "vscode-languageclient/node") return { LanguageClient: class { constructor(id, name, options) { server = options.run; } async start() {} async stop() {} } };
    return load.call(this, request, ...rest);
  };
  Object.defineProperty(process, "platform", { ...platform, value: "win32" });
  delete process.env.ComSpec;
  try {
    delete require.cache[require.resolve("../extension.js")];
    const ext = require("../extension.js");
    await ext.activate({ subscriptions: [], extensionPath: os.tmpdir(), secrets: {}, globalState: {} });
    assert.deepEqual(server, { command: "cmd.exe", args: ["/d", "/c", "call", command, "lispish.server"] });
    const adapter = await debugAdapter.createDebugAdapterDescriptor();
    assert.deepEqual({ ...adapter }, { command: "cmd.exe", args: ["/d", "/c", "call", command, "lispish.debug"] });
    await ext.deactivate();
  } finally {
    Module._load = load;
    Object.defineProperty(process, "platform", platform);
    if (comSpec !== undefined) process.env.ComSpec = comSpec;
  }
});
