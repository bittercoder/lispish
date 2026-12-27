// Finding the lispish tool, which runs the language server and the debug adapter. An editor that was not started from a
// shell often lacks ~/.dotnet/tools on its PATH.
const fs = require("fs");
const os = require("os");
const path = require("path");

// The command to run for a configured one, or null if it is lispish and there is no such program to be found.
function resolveCommand(command, { platform = process.platform, env = process.env, home = os.homedir(), exists = fs.existsSync } = {}) {
  if (command !== "lispish") return command;
  const paths = platform === "win32" ? path.win32 : path.posix;
  const file = platform === "win32" ? "lispish.exe" : "lispish";
  const folders = (env.PATH ?? env.Path ?? "").split(paths.delimiter).filter(Boolean);
  if (folders.some((folder) => exists(paths.join(folder, file)))) return command;
  const installed = paths.join(home, ".dotnet", "tools", file);
  return exists(installed) ? installed : null;
}

function notFoundMessage(setting) {
  return `The lispish tool was not found. Install it with "dotnet tool install --global lispish", or set ${setting} to its full path.`;
}

module.exports = { resolveCommand, notFoundMessage };
