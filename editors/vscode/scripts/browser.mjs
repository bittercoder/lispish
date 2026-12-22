// Finds a headless browser and draws Mermaid text with the documentation site's own renderer, for the scripts that check
// the live panel against what the vendored Mermaid really makes. Nothing here runs at test time; with no browser the
// callers say so and stop.
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { createRequire } from "node:module";

export const repoRoot = path.resolve(import.meta.dirname, "..", "..", "..");
export const mediaDir = path.resolve(import.meta.dirname, "..", "media");
const mermaidPath = path.join(repoRoot, "src/Lispish.Site/vendor/mermaid/mermaid.min.js");
const visualsPath = path.join(repoRoot, "src/Lispish.Wasm/wwwroot/lispish-visuals.js");

/** A Chrome or Chromium executable: CHROME_PATH, a usual place, or one that Playwright downloaded. */
export function findBrowser(env = process.env, exists = fs.existsSync) {
  const usual = [
    "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
    "/Applications/Chromium.app/Contents/MacOS/Chromium",
    "/usr/bin/google-chrome", "/usr/bin/google-chrome-stable", "/usr/bin/chromium", "/usr/bin/chromium-browser",
  ];
  if (env.CHROME_PATH) return exists(env.CHROME_PATH) ? env.CHROME_PATH : null;
  const found = usual.find((p) => exists(p));
  if (found) return found;
  const cache = path.join(os.homedir(), "Library/Caches/ms-playwright");
  const alt = path.join(os.homedir(), ".cache/ms-playwright");
  for (const dir of [cache, alt]) {
    if (!exists(dir)) continue;
    for (const d of fs.readdirSync(dir).filter((n) => /^chromium-\d+$/.test(n)).sort().reverse()) {
      for (const rel of ["chrome-mac-arm64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing", "chrome-mac-x64/Google Chrome for Testing.app/Contents/MacOS/Google Chrome for Testing", "chrome-linux64/chrome", "chrome-linux/chrome"]) {
        if (exists(path.join(dir, d, rel))) return path.join(dir, d, rel);
      }
    }
  }
  return null;
}

/** playwright-core, from PLAYWRIGHT_CORE (a directory) or the usual resolution; null when there is none. */
export function loadPlaywright(env = process.env) {
  const attempts = [env.PLAYWRIGHT_CORE ? createRequire(path.join(env.PLAYWRIGHT_CORE, "/")) : null, createRequire(import.meta.url), createRequire(path.join(process.cwd(), "/"))];
  for (const req of attempts.filter(Boolean)) {
    try {
      return req(env.PLAYWRIGHT_CORE && req === attempts[0] ? env.PLAYWRIGHT_CORE : "playwright-core");
    } catch {}
  }
  return null;
}

/** { launch(), close() } with a page that has Mermaid and the site's renderer, or null (and why) if there is no browser. */
export async function openBrowser(env = process.env) {
  const executablePath = findBrowser(env);
  if (!executablePath) return { why: "no Chrome or Chromium found (set CHROME_PATH)" };
  const playwright = loadPlaywright(env);
  if (!playwright) return { why: "playwright-core not found (set PLAYWRIGHT_CORE to its directory)" };
  const browser = await playwright.chromium.launch({ executablePath });
  const page = await browser.newPage();
  // Served from one origin, so that the panel's modules import each other as they do in the extension.
  await page.route("http://panel.test/**", async (route) => {
    const url = new URL(route.request().url());
    const file = path.join(mediaDir, url.pathname);
    if (url.pathname === "/") return route.fulfill({ contentType: "text/html", body: "<!DOCTYPE html><html><body><div id=\"diagram\"></div></body></html>" });
    if (url.pathname === "/lispish-visuals.js") return route.fulfill({ contentType: "text/javascript", path: visualsPath });
    if (url.pathname === "/mermaid.min.js") return route.fulfill({ contentType: "text/javascript", path: mermaidPath });
    if (fs.existsSync(file)) return route.fulfill({ contentType: "text/javascript", path: file });
    return route.fulfill({ status: 404, body: "" });
  });
  await page.goto("http://panel.test/");
  await page.evaluate(async () => {
    const { mermaidRenderer, scriptLoader } = await import("/lispish-visuals.js");
    window.__render = async (text, theme) => {
      const svg = await (window.__renderer ??= mermaidRenderer(scriptLoader("/mermaid.min.js", "mermaid"))).render(text, { theme });
      const holder = document.getElementById("diagram");
      holder.replaceChildren(svg);
      return svg.outerHTML;
    };
  });
  return { page, browser, close: () => browser.close() };
}
