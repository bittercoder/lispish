// An old lispish takes "lsp" and "dap" for file names, so the editor would only see it exit.
const { execFile } = require("child_process");

const MINIMUM = [0, 5, 3];

function printedVersion(command) {
  return new Promise((resolve, reject) => {
    execFile(command, ["--version"], { timeout: 10000 }, (error, stdout) => (error ? reject(error) : resolve(stdout)));
  });
}

// Returns what to tell the user if command is a lispish that is too old, and otherwise null.
async function outdatedMessage(command, { run = printedVersion } = {}) {
  // Another command, such as dotnet running a checkout, prints its own version.
  if (!/(^|[\\/])lispish(\.exe)?$/i.test(command ?? "")) return null;
  let output;
  try {
    output = await run(command);
  } catch {
    return null;
  }
  const match = /^lispish (\d+)\.(\d+)\.(\d+)/.exec(output);
  if (!match) return null;
  const found = match.slice(1).map(Number);
  const difference = found.map((n, i) => n - MINIMUM[i]).find((d) => d !== 0) ?? 0;
  if (difference >= 0) return null;
  return `${command} is version ${found.join(".")}, and this extension needs ${MINIMUM.join(".")} or later. Run "dotnet tool update --global lispish".`;
}

module.exports = { outdatedMessage };
