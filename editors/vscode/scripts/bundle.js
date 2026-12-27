// Bundles the extension and the packages it uses into dist/, and writes their licences to ThirdPartyNotices.txt.
const fs = require("fs");
const path = require("path");
const esbuild = require("esbuild");

const root = path.join(__dirname, "..");

async function bundle() {
  const { metafile } = await esbuild.build({
    absWorkingDir: root,
    entryPoints: ["extension.js"],
    outfile: "dist/extension.js",
    bundle: true,
    minify: true,
    platform: "node",
    format: "cjs",
    target: "node18",
    external: ["vscode"],
    metafile: true,
    logLevel: "warning",
  });
  const packages = new Set(
    Object.keys(metafile.inputs)
      .map((input) => /^(.*node_modules\/(?:@[^/]+\/)?[^/]+)\//.exec(input)?.[1])
      .filter(Boolean)
  );
  const notices = [...packages].sort().map((folder) => {
    const { name, version } = require(path.join(root, folder, "package.json"));
    const licence = fs.readdirSync(path.join(root, folder)).find((file) => /^licen[cs]e/i.test(file));
    if (!licence) throw new Error(`${name} has no licence file to ship`);
    return `${name} ${version}\n\n${fs.readFileSync(path.join(root, folder, licence), "utf8").trim()}\n`;
  });
  const preamble = "The extension includes these packages. Mermaid's licence is in media/mermaid.LICENSE.\n";
  fs.writeFileSync(path.join(root, "ThirdPartyNotices.txt"), [preamble, ...notices].join(`\n${"-".repeat(78)}\n\n`));
}

bundle().catch((error) => {
  console.error(error.message);
  process.exit(1);
});
