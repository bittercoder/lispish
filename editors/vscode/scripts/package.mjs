// Makes lispish-<version>.vsix: npm run package, or npm run package -- <release version>.
import { execFileSync } from "node:child_process";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";
import { extensionVersion, lispishVersion } from "./version.mjs";

const release = process.argv[2] || lispishVersion();
const { version, publishable } = extensionVersion(release);
execFileSync(
  process.execPath,
  [createRequire(import.meta.url).resolve("@vscode/vsce/vsce"), "package", version, "--no-git-tag-version", "--no-update-package-json"],
  { cwd: fileURLToPath(new URL("..", import.meta.url)), stdio: "inherit" }
);
if (!publishable) console.log(`Lispish ${release} is a prerelease: don't publish this package to the Marketplace.`);
