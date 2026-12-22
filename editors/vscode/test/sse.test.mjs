import assert from "node:assert/strict";
import { test } from "node:test";
import sse from "../sse.js";

const collect = () => { const out = []; return { out, parser: sse.createParser((e) => out.push(e)) }; };

test("an event has a name and data", () => {
  const { out, parser } = collect();
  parser.push("event: snapshot\ndata: {\"a\":1}\n\n");
  assert.deepEqual(out, [{ event: "snapshot", data: '{"a":1}', id: undefined }]);
});

test("an event may come in any chunks, even one byte at a time", () => {
  const { out, parser } = collect();
  for (const c of "event: snapshot\r\ndata: 1\r\n\r\nevent: final\r\ndata: 2\r\n\r\n") parser.push(c);
  assert.deepEqual(out.map((e) => [e.event, e.data]), [["snapshot", "1"], ["final", "2"]]);
});

test("several data lines are joined by newlines, comments are ignored, and the name defaults to message", () => {
  const { out, parser } = collect();
  parser.push(": keep alive\ndata: a\ndata: b\n\n");
  assert.deepEqual(out.map((e) => [e.event, e.data]), [["message", "a\nb"]]);
});

test("an event that is not finished is held until its blank line", () => {
  const { out, parser } = collect();
  parser.push("event: snapshot\ndata: 1\n");
  assert.equal(out.length, 0);
  parser.push("\n");
  assert.equal(out.length, 1);
});

test("a lone carriage return ends a line, and one split from its newline does not make a blank", () => {
  const { out, parser } = collect();
  parser.push("data: x\r");
  parser.push("\n\r");
  parser.push("\n");
  assert.deepEqual(out.map((e) => e.data), ["x"]);
});

const streamOf = (chunks) => new ReadableStream({ start(c) { for (const x of chunks) c.enqueue(new TextEncoder().encode(x)); c.close(); } });
const response = (chunks, status = 200) => ({ ok: status < 300, status, body: streamOf(chunks) });

test("a stream reconnects after it drops, with growing waits, and sends the token", async () => {
  const calls = [];
  const waits = [];
  const responses = [response(["event: snapshot\ndata: 1\n\n"]), response([]), response(["event: snapshot\ndata: 2\n\n", "event: final\ndata: 3\n\n"])];
  const events = [];
  const states = [];
  const done = new Promise((resolve) => {
    sse.streamEvents({
      url: "http://h/x", headers: { Authorization: "Bearer t" },
      fetch: async (url, init) => { calls.push([url, init.headers.Authorization, init.headers.Accept]); return responses.shift(); },
      sleep: async (ms) => { waits.push(ms); },
      onEvent: (e) => events.push(e.event + ":" + e.data),
      onState: (s) => { states.push(s); if (s === "ended") resolve(); },
      backoff: { initial: 100, max: 300 },
    });
  });
  await done;
  assert.deepEqual(events, ["snapshot:1", "snapshot:2", "final:3"]);
  assert.equal(calls.length, 3);
  assert.deepEqual(calls[0], ["http://h/x", "Bearer t", "text/event-stream"]);
  assert.deepEqual(waits, [100, 200]); // an event that gets through starts the wait over, a drop with none doubles it
  assert.ok(states.includes("reconnecting"));
});

test("the wait grows while nothing gets through, up to a limit", async () => {
  const waits = [];
  let n = 0;
  const done = new Promise((resolve) => {
    const h = sse.streamEvents({
      url: "u", fetch: async () => { if (++n > 5) { h.stop(); resolve(); } return { ok: false, status: 503, body: null }; },
      sleep: async (ms) => { waits.push(ms); }, onEvent() {}, onState() {}, backoff: { initial: 100, max: 500 },
    });
  });
  await done;
  assert.deepEqual(waits.slice(0, 5), [100, 200, 400, 500, 500]);
});

test("a refused token or a missing flow ends the stream and says why", async () => {
  for (const [status, state] of [[401, "unauthorised"], [404, "gone"]]) {
    const states = [];
    await new Promise((resolve) => sse.streamEvents({ url: "u", fetch: async () => ({ ok: false, status, body: null }), sleep: async () => {}, onEvent() {}, onState: (s) => { states.push(s); if (s === state) resolve(); }, backoff: { initial: 1, max: 1 } }));
    assert.ok(states.includes(state));
  }
});

test("stop ends the stream and no more is asked for", async () => {
  let calls = 0;
  const h = sse.streamEvents({ url: "u", fetch: async () => { calls++; return response([]); }, sleep: () => new Promise(() => {}), onEvent() {}, onState() {}, backoff: { initial: 1, max: 1 } });
  await new Promise((r) => setTimeout(r, 10));
  h.stop();
  const seen = calls;
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(calls, seen);
});
