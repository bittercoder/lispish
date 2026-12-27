// The extension is versioned with Lispish: package.json holds a placeholder, and packaging stamps the version over it.
const fs = require("fs");
const path = require("path");

// The Marketplace takes three numbers only, so a prerelease of Lispish can be packaged and tried but not published.
function extensionVersion(release) {
  const match = /^(\d+\.\d+\.\d+)(-[0-9A-Za-z.-]+)?$/.exec(release);
  if (!match) throw new Error(`"${release}" is not a version. Write it as 1.2.3 or 1.2.3-rc.1.`);
  return { version: match[1], publishable: match[2] === undefined };
}

function lispishVersion() {
  const props = fs.readFileSync(path.join(__dirname, "..", "..", "..", "Directory.Build.props"), "utf8");
  return /<LispishVersion>([^<]+)<\/LispishVersion>/.exec(props)[1];
}

module.exports = { extensionVersion, lispishVersion };
