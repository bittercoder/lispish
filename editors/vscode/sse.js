// Server-Sent Events over fetch, because the EventSource of a browser cannot send an Authorization header. Pure apart
// from the fetch it is given.

/** A parser of the text/event-stream format: push chunks of text (cut anywhere); onEvent gets { event, data, id }. */
function createParser(onEvent) {
  let buffer = "";
  let event = "";
  let data = [];
  let id;
  let skipLf = false; // the line feed after a carriage return that ended the last chunk

  function line(text) {
    if (text === "") {
      if (data.length) onEvent({ event: event || "message", data: data.join("\n"), id });
      event = "";
      data = [];
      id = undefined;
      return;
    }
    if (text.startsWith(":")) return;
    const colon = text.indexOf(":");
    const field = colon < 0 ? text : text.slice(0, colon);
    let value = colon < 0 ? "" : text.slice(colon + 1);
    if (value.startsWith(" ")) value = value.slice(1);
    if (field === "event") event = value;
    else if (field === "data") data.push(value);
    else if (field === "id") id = value;
  }

  return {
    push(chunk) {
      if (skipLf) {
        skipLf = false;
        if (chunk.startsWith("\n")) chunk = chunk.slice(1);
      }
      buffer += chunk;
      const ends = /\r\n|\n|\r/g;
      let start = 0;
      for (let m; (m = ends.exec(buffer)); start = ends.lastIndex) {
        if (m[0] === "\r" && ends.lastIndex === buffer.length) skipLf = true; // its line feed may start the next chunk
        line(buffer.slice(start, m.index));
      }
      buffer = buffer.slice(start);
    },
  };
}

const defaultSleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * Streams the events of a URL, and again after it drops, after a wait that doubles from backoff.initial up to
 * backoff.max (and starts over once an event gets through). The stream ends for good at an event named final (the
 * server ends it), on a 401 ("unauthorised") or 404 ("gone"), or at stop(). onState gets connecting, connected,
 * reconnecting, unauthorised, gone, ended (and stopped).
 */
function streamEvents({ url, headers = {}, fetch = globalThis.fetch, onEvent, onState = () => {}, backoff = { initial: 500, max: 15000 }, sleep = defaultSleep }) {
  const controller = new AbortController();
  let wait = backoff.initial;

  async function once() {
    onState("connecting");
    const response = await fetch(url, { headers: { ...headers, Accept: "text/event-stream" }, signal: controller.signal });
    if (response.status === 401) return "unauthorised";
    if (response.status === 404) return "gone";
    if (!response.ok || !response.body) return null;
    onState("connected");
    let final = false;
    const parser = createParser((e) => {
      wait = backoff.initial;
      if (e.event === "final") final = true;
      onEvent(e);
    });
    const decoder = new TextDecoder();
    const reader = response.body.getReader();
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      parser.push(decoder.decode(value, { stream: true }));
    }
    return final ? "ended" : null;
  }

  (async () => {
    while (!controller.signal.aborted) {
      let end = null;
      try {
        end = await once();
      } catch {
        // dropped or refused: tried again below, unless it was stopped
      }
      if (controller.signal.aborted) break;
      if (end) return onState(end);
      onState("reconnecting");
      await sleep(wait);
      wait = Math.min(wait * 2, backoff.max);
    }
    onState("stopped");
  })();

  return { stop: () => controller.abort() };
}

module.exports = { createParser, streamEvents };
