const vscode = require("vscode");
const { LanguageClient } = require("vscode-languageclient/node");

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
  registerDebugging(context);
  await start();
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
