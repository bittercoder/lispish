// Before 0.5.3 "lsp" and "dap" are taken for file names, and before 0.6.0 the server reads another syntax.
const childProcess = require("child_process");
const { commandLine } = require("./toolCommand");

const MINIMUM = [0, 6, 0];

function printedVersion(file, { platform, env, execFile = childProcess.execFile }) {
  const { command, args } = commandLine(file, ["--version"], { platform, env });
  return new Promise((resolve, reject) => {
    execFile(command, args, { timeout: 10000 }, (error, stdout) => (error ? reject(error) : resolve(stdout)));
  });
}

// Returns what to tell the user if command is a lispish that is too old, and otherwise null.
async function outdatedMessage(command, { run, ...how } = {}) {
  // Another command, such as dotnet running a checkout, prints its own version.
  if (!/(^|[\\/])lispish(\.(exe|cmd|bat))?$/i.test(command ?? "")) return null;
  let output;
  try {
    output = await (run ? run(command) : printedVersion(command, how));
  } catch {
    return null;
  }
  const match = /^lispish (\d+)\.(\d+)\.(\d+)/.exec(output);
  if (!match) return null;
  const found = match.slice(1).map(Number);
  const difference = found.map((n, i) => n - MINIMUM[i]).find((d) => d !== 0) ?? 0;
  if (difference >= 0) return null;
  // A collapsed notification shows only its start, so what to do comes before the path.
  return `lispish ${found.join(".")} is too old: run "dotnet tool update --global lispish". This extension needs ${MINIMUM.join(".")} or later, and ran ${command}.`;
}

module.exports = { outdatedMessage };
