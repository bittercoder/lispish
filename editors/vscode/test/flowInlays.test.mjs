import assert from "node:assert/strict";
import { test } from "node:test";
import inlays from "../flowInlays.js";

const live = (file, line, extra = {}) => ({ flowName: "svc", nodeId: "w", loc: { file, line }, node: { in: 12400, rate: { in: 410, out: 410 } }, edgesIn: [{ to: "w", depth: 47, cap: 50 }], ...extra });
const format = { inlayText: (id, node, edges) => `${id}:${node.in}:${edges.length}` };

test("a hint is placed at the end of the line of the stage, in the file that holds it", () => {
  const hints = inlays.hintsFor([live("/w/x.lsp", 3), live("/w/y.lsp", 3), live(null, 3, { loc: null })], "/w/x.lsp", (line) => line === 2 ? 40 : 0, format);
  assert.deepEqual(hints, [{ line: 2, character: 40, label: "  w:12400:1", nodeId: "w" }]);
});

test("a file is matched whatever the case of the drive or the slashes", () => {
  assert.equal(inlays.sameFile("C:\\w\\x.lsp", "c:/w/x.lsp"), true);
  assert.equal(inlays.sameFile("/w/x.lsp", "/w/y.lsp"), false);
});

test("hints of a document that has no such line are dropped", () => {
  assert.deepEqual(inlays.hintsFor([live("/w/x.lsp", 99)], "/w/x.lsp", () => null, format), []);
});

test("updates are throttled to one an interval, the last one kept", () => {
  const fired = [];
  const timers = [];
  const t = inlays.throttle(() => fired.push(1), 500, { now: () => clock, set: (f, ms) => (timers.push([f, ms]), timers.length), clear() {} });
  var clock = 0;
  t(); // at once
  clock = 100; t(); t();
  assert.equal(fired.length, 1);
  assert.equal(timers.length, 1);
  assert.equal(timers[0][1], 400);
  clock = 500; timers[0][0]();
  assert.equal(fired.length, 2);
});

test("a location that is relative is resolved, so that its hint is found in the document", () => {
  const hints = inlays.hintsFor([live("src/x.lsp", 1)], "/w/src/x.lsp", () => 5, format, (f) => "/w/" + f);
  assert.equal(hints.length, 1);
});
