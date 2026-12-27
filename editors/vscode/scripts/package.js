// Makes lispish-<version>.vsix: npm run package, or npm run package -- <release version>.
const { execFileSync } = require("child_process");
const path = require("path");
const { extensionVersion, lispishVersion } = require("./version");

const release = process.argv[2] || lispishVersion();
const { version, publishable } = extensionVersion(release);
execFileSync(
  process.execPath,
  [require.resolve("@vscode/vsce/vsce"), "package", version, "--no-git-tag-version", "--no-update-package-json"],
  { cwd: path.join(__dirname, ".."), stdio: "inherit" }
);
if (!publishable) console.log(`Lispish ${release} is a prerelease: don't publish this package to the Marketplace.`);
