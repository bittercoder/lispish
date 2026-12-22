// Running flows in a debug session. The debug adapter (lispish-dap) sends a lispish/flowState event as a flow changes and
// when it ends, and answers the lispish/flows, lispish/flowGraph and lispish/flowControl requests; see the site's "Requests for tools"
// page (site/tool-protocol.md) for their shapes. This file is the part that needs no editor to test.
//
// What the extension exports (the value its activate function returns), for another extension or a view of its own:
//   flows.onFlowState(listener)   listener({ session, state }): session is the vscode.DebugSession, state is the body of the event
//   flows.onSessionEnded(listener) listener(session): the session has ended, and its flows with it
//   flows.request(session, command, args)  a custom request to a session: "lispish/flows", "lispish/flowGraph" ({ id }) or "lispish/flowControl" ({ id, action })

// One listener that throws does not keep the others from being told.
function fire(set, value) {
  for (const listener of [...set]) {
    try {
      listener(value);
    } catch (error) {
      console.warn(`Lispish: a flow listener failed: ${error}`);
    }
  }
}

function createFlowEvents() {
  const listeners = { flowState: new Set(), sessionEnded: new Set() };
  const on = (set) => (listener) => {
    set.add(listener);
    return { dispose: () => set.delete(listener) };
  };
  return {
    onFlowState: on(listeners.flowState),
    onSessionEnded: on(listeners.sessionEnded),
    fireFlowState: (e) => fire(listeners.flowState, e),
    fireSessionEnded: (s) => fire(listeners.sessionEnded, s),
  };
}

// A debug adapter tracker, which sees each message between VS Code and the adapter, and passes on the flowState events.
function trackerFor(events, session) {
  return {
    onDidSendMessage(message) {
      if (message && message.type === "event" && message.event === "lispish/flowState") events.fireFlowState({ session, state: message.body });
    },
    onExit() {
      events.fireSessionEnded(session);
    },
  };
}

function pickItem(flow) {
  const size = `${flow.nodes} ${flow.nodes === 1 ? "node" : "nodes"}`;
  const stuck = flow.diagnosis ? ` · stuck at ${flow.diagnosis.bottleneck} (${flow.diagnosis.reason})` : "";
  return { label: flow.name, description: flow.status, detail: size + stuck, flow };
}

module.exports = { createFlowEvents, trackerFor, pickItem };
