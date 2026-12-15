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
    { documentSelector: [{ language: "lispish" }] }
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
  await start();
}

function deactivate() {
  return client ? client.stop() : undefined;
}

module.exports = { activate, deactivate };
