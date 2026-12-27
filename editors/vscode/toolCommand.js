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
  const windows = platform === "win32";
  if (!(windows ? /^lispish(\.exe|\.cmd)?$/i : /^lispish$/).test(command)) return command;
  const paths = windows ? path.win32 : path.posix;
  // dotnet installs a tool that has a package for each platform as a .cmd, and any other as an .exe.
  const files = windows ? ["lispish.exe", "lispish.cmd"] : ["lispish"];
  const within = (folder) => files.map((file) => paths.join(folder, file)).find(isProgram);
  const folders = (env.PATH ?? env.Path ?? "")
    .split(paths.delimiter)
    .map((folder) => folder.replace(/^"(.*)"$/, "$1"))
    .filter((folder) => paths.isAbsolute(folder));
  const onPath = folders.map(within).find(Boolean);
  // Windows is given the full path: cmd.exe would look for a bare name in the workspace first.
  if (onPath) return windows ? onPath : command;
  return within(paths.join(home, ".dotnet", "tools")) ?? null;
}

// Returns { command, args } that start the file. Node can't start a .cmd or .bat itself.
function commandLine(file, args, { platform = process.platform, env = process.env } = {}) {
  if (platform !== "win32" || !/\.(cmd|bat)$/i.test(file)) return { command: file, args };
  // Without "call", cmd.exe strips the quotes from around a path with spaces that also has parentheses.
  return { command: env.ComSpec || "cmd.exe", args: ["/d", "/c", "call", file, ...args] };
}

function notFoundMessage(setting) {
  return `The lispish tool was not found. Install it with "dotnet tool install --global lispish", or set ${setting} to its full path.`;
}

module.exports = { resolveCommand, commandLine, notFoundMessage };
