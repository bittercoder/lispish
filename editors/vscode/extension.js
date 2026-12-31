const vscode = require("vscode");
const path = require("path");
const { LanguageClient } = require("vscode-languageclient/node");
const flowModel = require("./flowModel");
const debugFlows = require("./debugFlows");
const { createHub } = require("./flowHub");
const { debugSource, httpSource } = require("./flowSources");
const flowInlays = require("./flowInlays");
const { resolveCommand, commandLine, notFoundMessage } = require("./toolCommand");
const { outdatedMessage } = require("./toolVersion");
const { pathToFileURL } = require("url");

let client;

// What running flows tell: see debugFlows.js for the contract. It is what activate returns.
const flowEvents = debugFlows.createFlowEvents();
const lispishSessions = new Set(); // the Lispish debug sessions that are running
let liveFlows; // the live panel's controller, once activated

let lastStep = Promise.resolve();

// Start, restart and deactivate take turns, so that none finds a server that another is part way through starting.
function inTurn(step) {
  const done = lastStep.then(step);
  lastStep = done.catch(() => {});
  return done;
}

async function stop() {
  const running = client;
  client = undefined;
  try {
    await running?.stop();
  } catch (error) {
    // The client has given up on the server by now, and the next one can start.
    console.warn(`Lispish: the language server did not stop: ${error.message ?? error}`);
  }
}

// Only a command that passed is remembered: an old lispish may be updated while the editor is open.
const newEnough = new Set();

async function tooOld(command) {
  if (newEnough.has(command)) return null;
  const message = await outdatedMessage(command);
  if (!message) newEnough.add(command);
  return message;
}

async function start() {
  const config = vscode.workspace.getConfiguration("lispish.server");
  const command = resolveCommand(config.get("command"));
  if (command === null) {
    vscode.window.showErrorMessage(notFoundMessage("lispish.server.command"));
    return;
  }
  const outdated = await tooOld(command);
  if (outdated) {
    vscode.window.showErrorMessage(outdated);
    return;
  }
  const server = commandLine(command, config.get("args"));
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
        types: vscode.workspace.getConfiguration("lispish").get("types"),
      },
      synchronize: { configurationSection: "lispish" },
    }
  );
  try {
    await client.start();
  } catch (error) {
    // A client that did not start cannot be stopped, so restarting makes a new one.
    client = undefined;
    vscode.window.showErrorMessage(
      `The Lispish language server did not start: ${error.message ?? error}. Check lispish.server.command, or update the tool with "dotnet tool update --global lispish".`
    );
  }
}

async function activate(context) {
  context.subscriptions.push(
    vscode.commands.registerCommand("lispish.restartServer", () =>
      inTurn(async () => {
        await stop();
        await start();
      })
    )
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
  registerLiveFlows(context);
  await inTurn(start);
  return {
    flows: {
      onFlowState: flowEvents.onFlowState,
      onSessionEnded: flowEvents.onSessionEnded,
      request: (session, command, args) => session.customRequest(command, args),
    },
  };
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
    // The form is followed by its name, near where it was. A form that is gone or renamed leaves the panel empty.
    const graph = await client.sendRequest("lispish/flowGraph", { textDocument: { uri: state.uri }, name: state.name, index: state.index });
    if (ask !== state.asked) return;
    state.graph = graph ?? null;
    if (graph) state.index = graph.index;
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
    const node = flowModel.nodeForElement(state.graph, message.mermaidId);
    if (!node) return;
    const range = client.protocol2CodeConverter.asRange(node.range);
    const document = await vscode.workspace.openTextDocument(vscode.Uri.parse(state.uri));
    const shown = await vscode.window.showTextDocument(document, { viewColumn: vscode.ViewColumn.One, preserveFocus: false });
    shown.selection = new vscode.Selection(range.start, range.start);
    shown.revealRange(range, vscode.TextEditorRevealType.InCenterIfOutsideViewport);
  }
}

// The debug adapter, lispish dap, is run as a program that VS Code speaks to over standard input and output.
function registerDebugging(context) {
  context.subscriptions.push(
    vscode.debug.registerDebugAdapterDescriptorFactory("lispish", {
      async createDebugAdapterDescriptor() {
        const config = vscode.workspace.getConfiguration("lispish.debug");
        const command = resolveCommand(config.get("command"));
        if (command === null) throw new Error(notFoundMessage("lispish.debug.command"));
        const outdated = await tooOld(command);
        if (outdated) throw new Error(outdated);
        const adapter = commandLine(command, config.get("args"));
        return new vscode.DebugAdapterExecutable(adapter.command, adapter.args);
      },
    }),
    // The flowState events of a running flow are passed on to flowEvents.
    vscode.debug.registerDebugAdapterTrackerFactory("lispish", {
      createDebugAdapterTracker: (session) => {
        lispishSessions.add(session);
        const tracker = debugFlows.trackerFor(flowEvents, session);
        return { ...tracker, onExit: () => (lispishSessions.delete(session), tracker.onExit()) };
      },
    }),
    vscode.commands.registerCommand("lispish.showRunningFlows", showRunningFlows),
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

// Asks the debug session (the active one, or the only Lispish one) for its running flows, and shows them to pick from.
async function showRunningFlows() {
  const active = vscode.debug.activeDebugSession;
  const session = active?.type === "lispish" ? active : lispishSessions.size === 1 ? [...lispishSessions][0] : undefined;
  if (!session) {
    vscode.window.showInformationMessage("Start debugging a Lispish program to see its running flows.");
    return;
  }
  let flows;
  try {
    ({ flows } = await session.customRequest("lispish/flows"));
  } catch (error) {
    vscode.window.showInformationMessage(`The flows could not be listed: ${error.message ?? error}`);
    return;
  }
  if (flows.length === 0) {
    vscode.window.showInformationMessage("No flow is running.");
    return;
  }
  const picked = await vscode.window.showQuickPick(flows.map(debugFlows.pickItem), { title: "Running flows", placeHolder: "A flow to show" });
  if (!picked) return;
  // The flow is shown in the live panel, which gets it from the session as it does the ones that start by themselves.
  await liveFlows?.showDebugFlow(session, picked.flow);
}

function deactivate() {
  liveFlows?.dispose();
  return inTurn(stop);
}

// ---- the live flow panel

const TOKEN_KEY = (url) => `lispish.flows.token:${url}`;

// One panel, "Lispish Flows", shows one flow at a time, whether it runs under the debugger or in a service that serves the
// flow endpoints. What the panel shows, and what the hints beside the code say, is the hub's (flowHub.js).
function registerLiveFlows(context) {
  const media = path.join(context.extensionPath, "media");
  let panel;
  let ready = false;
  const formatModule = () => import(pathToFileURL(path.join(media, "flow-format.js")).href);
  const hintsChanged = new vscode.EventEmitter();
  const fireHints = flowInlays.throttle(() => hintsChanged.fire(), 500);
  const settings = () => vscode.workspace.getConfiguration("lispish.flow");

  const hub = createHub({
    post: (message) => ready && panel?.webview.postMessage(message),
    onFlowSeen: (flow) => {
      if (flow.status === "running" && flow.source.startsWith("debug:") && settings().get("autoOpen")) openPanel(true);
    },
    onLive: fireHints,
  });
  const debugSources = new Map(); // session id to the source added for it
  const httpSources = new Map(); // url to its source

  function openPanel(preserveFocus) {
    if (panel) {
      panel.reveal(undefined, preserveFocus);
      return;
    }
    panel = vscode.window.createWebviewPanel("lispishFlows", "Lispish Flows", { viewColumn: vscode.ViewColumn.Beside, preserveFocus }, {
      enableScripts: true,
      localResourceRoots: [vscode.Uri.file(media)],
      retainContextWhenHidden: true,
    });
    const asUri = (file) => panel.webview.asWebviewUri(vscode.Uri.file(path.join(media, file))).toString();
    panel.webview.html = flowModel.liveHtml({
      nonce: flowModel.makeNonce(),
      cspSource: panel.webview.cspSource,
      viewUri: asUri("flow-live.js"),
      mermaidUri: asUri("mermaid.min.js"),
      title: "Lispish Flows",
    });
    panel.webview.onDidReceiveMessage((message) => {
      if (message.type === "reveal") return revealNode(message.nodeId);
      if (message.type === "ready") ready = true;
      hub.handle(message);
    });
    panel.onDidDispose(() => {
      panel = undefined;
      ready = false;
    });
  }

  // The source of a node: where its graph says it is written, or, for a flow of the open document, its range.
  async function revealNode(nodeId) {
    const loc = hub.nodeLoc(nodeId);
    if (!loc) return;
    const folders = vscode.workspace.workspaceFolders ?? [];
    const file = path.isAbsolute(loc.file) || !folders.length ? loc.file : path.join(folders[0].uri.fsPath, loc.file);
    let document;
    try {
      document = await vscode.workspace.openTextDocument(vscode.Uri.file(file));
    } catch {
      vscode.window.showInformationMessage(`${loc.file} could not be opened.`);
      return;
    }
    let range = new vscode.Range(loc.line - 1, 0, loc.line - 1, 0);
    const name = hub.selectedName();
    if (client && name) {
      try {
        const graph = await client.sendRequest("lispish/flowGraph", { textDocument: { uri: document.uri.toString() }, name });
        const node = graph?.nodes.find((n) => n.id === nodeId);
        if (node) range = client.protocol2CodeConverter.asRange(node.range);
      } catch {
        // the line of the location will do
      }
    }
    const shown = await vscode.window.showTextDocument(document, { viewColumn: vscode.ViewColumn.One, preserveFocus: false });
    shown.selection = new vscode.Selection(range.start, range.start);
    shown.revealRange(range, vscode.TextEditorRevealType.InCenterIfOutsideViewport);
  }

  async function ensureDebugSource(session, state) {
    if (debugSources.has(session.id)) return;
    const source = debugSource({ events: flowEvents, request: (s, command, args) => s.customRequest(command, args), session });
    source.seed(state);
    debugSources.set(session.id, source);
    await hub.addSource(source);
  }

  async function attach() {
    const url = await vscode.window.showInputBox({
      title: "Attach to flows endpoint",
      prompt: "The address of a service that serves the flow endpoints, such as http://127.0.0.1:5000",
      value: context.globalState.get("lispish.flows.lastUrl") ?? "http://127.0.0.1:5000",
      validateInput: (v) => (/^https?:\/\/\S+$/.test(v) ? undefined : "An http or https address"),
    });
    if (!url) return;
    let token = await context.secrets.get(TOKEN_KEY(url));
    const given = await vscode.window.showInputBox({
      title: "Bearer token",
      prompt: token ? "A new bearer token, or nothing to use the one kept for this address" : "The bearer token the service asks for, or nothing if it asks for none",
      password: true,
    });
    if (given === undefined) return;
    if (given) {
      token = given;
      await context.secrets.store(TOKEN_KEY(url), token);
    }
    await context.globalState.update("lispish.flows.lastUrl", url);
    if (httpSources.has(url)) hub.removeSource(httpSources.get(url).id);
    const source = httpSource({ baseUrl: url, token });
    httpSources.set(url, source);
    openPanel(false);
    await hub.addSource(source);
  }

  async function detach() {
    const urls = [...httpSources.keys()];
    const url = urls.length === 1 ? urls[0] : await vscode.window.showQuickPick(urls, { placeHolder: "The endpoint to detach from" });
    if (!url) return;
    hub.removeSource(httpSources.get(url).id);
    httpSources.delete(url);
    await context.secrets.delete(TOKEN_KEY(url));
  }

  context.subscriptions.push(
    flowEvents.onFlowState(({ session, state }) => lispishSessions.has(session) && ensureDebugSource(session, state)),
    flowEvents.onSessionEnded((session) => {
      const source = debugSources.get(session.id);
      if (!source) return;
      debugSources.delete(session.id);
      hub.removeSource(source.id);
    }),
    vscode.commands.registerCommand("lispish.showLiveFlows", () => openPanel(false)),
    vscode.commands.registerCommand("lispish.attachFlows", attach),
    vscode.commands.registerCommand("lispish.detachFlows", detach),
    // The "Watch live" lens: the form's name, as the language server reads it, tells which running flow to show.
    vscode.commands.registerCommand("lispish.watchFlow", async (uri, index) => {
      const editor = vscode.window.activeTextEditor;
      const target = uri ? vscode.Uri.parse(uri) : editor?.document.uri;
      let graph = null;
      try {
        if (client && target) graph = await client.sendRequest("lispish/flowGraph", { textDocument: { uri: target.toString() }, ...(index !== undefined ? { index } : editor ? { position: client.code2ProtocolConverter.asPosition(editor.selection.active) } : {}) });
      } catch (error) {
        return vscode.window.showInformationMessage(`The flow could not be read: ${error.message ?? error}`);
      }
      if (!graph) return vscode.window.showInformationMessage("There is no flow or pipeline form here.");
      openPanel(false);
      if (!(await hub.watchByName(graph.name))) vscode.window.showInformationMessage(`No flow named ${graph.name} is running. Start the program under the debugger, or attach to its flows endpoint.`);
    }),
    vscode.languages.registerInlayHintsProvider({ language: "lispish" }, {
      onDidChangeInlayHints: hintsChanged.event,
      async provideInlayHints(document) {
        if (!settings().get("liveHints")) return [];
        const live = hub.liveNodes();
        if (!live.length) return [];
        const format = await formatModule();
        const folders = vscode.workspace.workspaceFolders ?? [];
        const lineLength = (i) => (i >= 0 && i < document.lineCount ? document.lineAt(i).text.length : null);
        return flowInlays.hintsFor(live, document.uri.fsPath, lineLength, format, (file) => (path.isAbsolute(file) || !folders.length ? file : path.join(folders[0].uri.fsPath, file))).map((h) => {
          const hint = new vscode.InlayHint(new vscode.Position(h.line, h.character), h.label, vscode.InlayHintKind.Parameter);
          hint.paddingLeft = true;
          return hint;
        });
      },
    }),
    hintsChanged,
    { dispose: () => fireHints.cancel() }
  );

  liveFlows = {
    dispose: () => hub.dispose(),
    // A flow picked from the running flows of a session: shown in the panel.
    async showDebugFlow(session, flow) {
      await ensureDebugSource(session);
      openPanel(false);
      await hub.select(`debug:${session.id}/${flow.id}`);
    },
  };
}

module.exports = { activate, deactivate };
