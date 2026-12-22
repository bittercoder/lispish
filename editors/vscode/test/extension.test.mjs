import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import Module from "node:module";
import fs from "node:fs";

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
