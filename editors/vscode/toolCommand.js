// Finding the lispish tool, which runs the language server and the debug adapter. An editor that was not started from a
// shell often lacks ~/.dotnet/tools on its PATH.
const fs = require("fs");
const os = require("os");
const path = require("path");

function isProgramOn(platform) {
  return (file) => {
    try {
      if (!fs.statSync(file).isFile()) return false;
      if (platform !== "win32") fs.accessSync(file, fs.constants.X_OK);
      return true;
    } catch {
      return false;
    }
  };
}

// Returns the command to run for the configured one, or null if it is "lispish" and no such program is found.
function resolveCommand(command, { platform = process.platform, env = process.env, home = os.homedir(), isProgram = isProgramOn(platform) } = {}) {
  if (command !== "lispish") return command;
  const paths = platform === "win32" ? path.win32 : path.posix;
  const file = platform === "win32" ? "lispish.exe" : "lispish";
  const folders = (env.PATH ?? env.Path ?? "").split(paths.delimiter).filter(Boolean);
  if (folders.some((folder) => isProgram(paths.join(folder, file)))) return command;
  const installed = paths.join(home, ".dotnet", "tools", file);
  return isProgram(installed) ? installed : null;
}

function notFoundMessage(setting) {
  return `The lispish tool was not found. Install it with "dotnet tool install --global lispish", or set ${setting} to its full path.`;
}

module.exports = { resolveCommand, notFoundMessage };
