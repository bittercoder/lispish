// The extension is versioned with Lispish: package.json holds a placeholder, and packaging stamps the version over it.
import fs from "node:fs";
import { parse } from "../../../scripts/release-tags.mjs";

// The Marketplace takes three numbers only, so a prerelease of Lispish can be packaged and tried but not published.
export function extensionVersion(release) {
  const made = parse(`v${release}`);
  if (!made) throw new Error(`"${release}" is not a version. Write it as 1.2.3 or 1.2.3-rc.1.`);
  return { version: made.numbers.join("."), publishable: !made.prerelease };
}

export function lispishVersion() {
  const props = fs.readFileSync(new URL("../../../Directory.Build.props", import.meta.url), "utf8");
  return /<LispishVersion>([^<]+)<\/LispishVersion>/.exec(props)[1];
}
