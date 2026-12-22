// Hints beside the stages of a flow that is live: `in 12.4k · 410/s · q 47/50`, at the end of the line the stage is on.
// The hub knows each node's file and line (its :loc); this turns them into hints for one document. No editor needed.

const normal = (p) => String(p).replace(/\\/g, "/").toLowerCase();

/** Whether two paths are one file, whatever the slashes, and the case of a drive letter. */
function sameFile(a, b) {
  return normal(a) === normal(b);
}

/** [{ line, character, label, nodeId }] for the nodes of the file; lineLength gives the length of a line (0-based), or null if there is none; resolve makes a relative file name whole. */
function hintsFor(liveNodes, file, lineLength, format, resolve = (f) => f) {
  const hints = [];
  for (const n of liveNodes) {
    if (!n.loc || !sameFile(resolve(n.loc.file), file)) continue;
    const length = lineLength(n.loc.line - 1);
    if (length === null || length === undefined) continue;
    hints.push({ line: n.loc.line - 1, character: length, label: "  " + format.inlayText(n.nodeId, n.node, n.edgesIn), nodeId: n.nodeId });
  }
  return hints;
}

/** Runs fn at once, and then at most once in interval ms, with the last call that came meanwhile. */
function throttle(fn, interval, timers = { now: Date.now, set: setTimeout, clear: clearTimeout }) {
  let last = -Infinity;
  let pending = null;
  const run = () => {
    pending = null;
    last = timers.now();
    fn();
  };
  const throttled = () => {
    if (pending !== null) return;
    const wait = last + interval - timers.now();
    if (wait <= 0) run();
    else pending = timers.set(run, wait);
  };
  throttled.cancel = () => {
    if (pending !== null) timers.clear(pending);
    pending = null;
  };
  return throttled;
}

module.exports = { hintsFor, sameFile, throttle };
