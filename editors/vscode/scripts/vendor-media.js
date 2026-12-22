// Run before packaging the extension: copies the Mermaid build and renderer module that the panel needs into media/.
const path = require("path");
const { vendorMedia } = require("../flowModel");

const missing = vendorMedia(path.join(__dirname, "..", "..", ".."), path.join(__dirname, "..", "media"));
if (missing.length) {
  console.error(`Not found: ${missing.join(", ")}`);
  process.exit(1);
}
