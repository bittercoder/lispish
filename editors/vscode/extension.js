const vscode = require("vscode");
const path = require("path");
const { LanguageClient } = require("vscode-languageclient/node");
const flowModel = require("./flowModel");

let client;

function start() {
  const config = vscode.workspace.getConfiguration("lispish.server");
  const server = { command: config.get("command"), args: config.get("args") };
  client = new LanguageClient(
    "lispish",
    "Lispish",
    { run: server, debug: server },
    {
      documentSelector: [{ language: "lispish" }],
      // The server reads these at start, and again, as a "lispish" section, when they change.
      initializationOptions: {
        inlayHints: vscode.workspace.getConfiguration("lispish").get("inlayHints"),
        diagnostics: vscode.workspace.getConfiguration("lispish").get("diagnostics"),
        flow: vscode.workspace.getConfiguration("lispish").get("flow"),
      },
      synchronize: { configurationSection: "lispish" },
    }
  );
  return client.start();
}

async function activate(context) {
  context.subscriptions.push(
    vscode.commands.registerCommand("lispish.restartServer", async () => {
      if (client) await client.stop();
      await start();
    })
  );
  // The reference-count code lenses ask for their references to be shown in the peek view.
  context.subscriptions.push(
    vscode.commands.registerCommand("lispish.showReferences", (uri, position, locations) =>
      vscode.commands.executeCommand(
        "editor.action.showReferences",
        vscode.Uri.parse(uri),
        client.protocol2CodeConverter.asPosition(position),
        locations.map((l) => client.protocol2CodeConverter.asLocation(l))
      )
    )
  );
  registerFlowGraph(context);
  registerDebugging(context);
  await start();
}

// ---- the flow graph panel

// One panel per flow form that was asked for: { panel, uri, name, index, graph }. The server reads the form from the text
// alone (lispish/flowGraph), so a graph shows without running anything, and follows the document as it is edited.
const flowPanels = new Map();

function registerFlowGraph(context) {
  const media = path.join(context.extensionPath, "media");
  // A checkout has Mermaid and the site's renderer where the documentation site keeps them; they are copied beside the panel's script.
  const missing = flowModel.vendorMedia(path.join(context.extensionPath, "..", ".."), media);
  if (missing.length) console.warn(`Lispish: the flow graph panel is missing ${missing.join(", ")}; run scripts/vendor-media.js`);

  const refresh = flowModel.debounce(() => flowPanels.forEach((state) => updateFlowPanel(state)), 250);
  context.subscriptions.push(
    vscode.commands.registerCommand("lispish.showFlowGraph", (uri, index) => showFlowGraph(context, media, uri, index)),
    // The live view is a later package's: it takes over this command, and the lens for it only shows when lispish.flow.live is on.
    vscode.commands.registerCommand("lispish.watchFlow", (uri, index) => showFlowGraph(context, media, uri, index)),
    vscode.workspace.onDidChangeTextDocument((e) => {
      if ([...flowPanels.values()].some((state) => state.uri === e.document.uri.toString())) refresh();
    }),
    { dispose: () => refresh.cancel() }
  );
}

async function showFlowGraph(context, media, uri, index) {
  const editor = vscode.window.activeTextEditor;
  const target = uri ? vscode.Uri.parse(uri) : editor?.document.uri;
  if (!target || !client) return;
  // From the command palette the form is the one the cursor is in.
  const params = { textDocument: { uri: target.toString() } };
  if (index !== undefined) params.index = index;
  else if (editor) params.position = client.code2ProtocolConverter.asPosition(editor.selection.active);
  const graph = await client.sendRequest("lispish/flowGraph", params);
  if (!graph) {
    vscode.window.showInformationMessage("There is no flow or pipeline form here.");
    return;
  }

  // Two forms of one name are two panels, told apart by where they are among the document's forms.
  let state = [...flowPanels.values()].find((s) => s.uri === target.toString() && s.name === graph.name && s.index === graph.index);
  if (state) {
    state.panel.reveal(vscode.ViewColumn.Beside, true);
  } else {
    const panel = vscode.window.createWebviewPanel("lispishFlowGraph", `Flow ${graph.name}`, { viewColumn: vscode.ViewColumn.Beside, preserveFocus: true }, {
      enableScripts: true,
      localResourceRoots: [vscode.Uri.file(media)],
      retainContextWhenHidden: true,
    });
    state = { panel, uri: target.toString(), name: graph.name, index: graph.index, graph, ready: false, asked: 0 };
    flowPanels.set(state, state);
    panel.onDidDispose(() => flowPanels.delete(state));
    panel.webview.onDidReceiveMessage((message) => onFlowMessage(state, message));
    const asUri = (file) => panel.webview.asWebviewUri(vscode.Uri.file(path.join(media, file))).toString();
    panel.webview.html = flowModel.panelHtml({
      nonce: flowModel.makeNonce(),
      cspSource: panel.webview.cspSource,
      viewUri: asUri("flow-view.js"),
      mermaidUri: asUri("mermaid.min.js"),
      title: `Flow ${graph.name}`,
    });
  }
  state.graph = graph;
  postFlowGraph(state);
}

function postFlowGraph(state) {
  if (state.ready) state.panel.webview.postMessage(flowModel.graphMessage(state.graph));
}

async function updateFlowPanel(state) {
  if (!client) return;
  const ask = ++state.asked; // an answer that is not to the latest question is out of date
  try {
    // The form is followed by its name, and by its place if it was renamed.
    const where = { textDocument: { uri: state.uri }, index: state.index };
    const graph =
      (await client.sendRequest("lispish/flowGraph", { ...where, name: state.name })) ??
      (await client.sendRequest("lispish/flowGraph", where));
    if (ask !== state.asked) return;
    state.graph = graph ?? null;
    if (graph) Object.assign(state, { name: graph.name, index: graph.index });
    postFlowGraph(state);
  } catch (error) {
    console.warn(`Lispish: could not update the flow graph: ${error}`);
  }
}

async function onFlowMessage(state, message) {
  if (message.type === "ready") {
    state.ready = true;
    postFlowGraph(state);
  } else if (message.type === "reveal") {
    const node = flowModel.nodeForElement(state.graph, message.elementId);
    if (!node) return;
    const range = client.protocol2CodeConverter.asRange(node.range);
    const document = await vscode.workspace.openTextDocument(vscode.Uri.parse(state.uri));
    const shown = await vscode.window.showTextDocument(document, { viewColumn: vscode.ViewColumn.One, preserveFocus: false });
    shown.selection = new vscode.Selection(range.start, range.start);
    shown.revealRange(range, vscode.TextEditorRevealType.InCenterIfOutsideViewport);
  }
}

// The debug adapter, lispish-dap, is run as a program that VS Code speaks to over standard input and output.
function registerDebugging(context) {
  context.subscriptions.push(
    vscode.debug.registerDebugAdapterDescriptorFactory("lispish", {
      createDebugAdapterDescriptor() {
        const config = vscode.workspace.getConfiguration("lispish.debug");
        return new vscode.DebugAdapterExecutable(config.get("command"), config.get("args"));
      },
    }),
    // Debugging with no launch.json runs the file that is open.
    vscode.debug.registerDebugConfigurationProvider("lispish", {
      resolveDebugConfiguration(folder, configuration) {
        if (!configuration.type && !configuration.request && !configuration.name) {
          const editor = vscode.window.activeTextEditor;
          if (!editor || editor.document.languageId !== "lispish") return undefined;
          return { type: "lispish", request: "launch", name: "Run this file", program: "${file}" };
        }
        return configuration;
      },
    })
  );
}

function deactivate() {
  return client ? client.stop() : undefined;
}

module.exports = { activate, deactivate };
