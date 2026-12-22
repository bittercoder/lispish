# Watching flows live

The **Lispish Flows** panel in the [VS Code extension](editor-setup.md#vs-code) draws a running [flow](flows.md) as a
graph and keeps its state up to date. To try it, open `examples/flows/live-demo.lsp` and press F5. It runs for about
half a minute, with a slow stage that fills the queue before it and a check that fails on every seventh order.

## The panel

Each node is colored by its state (idle, running, blocked, failed or done) and has a badge of busy and total workers.
Each edge is labelled `depth/cap` and colored by how full it is. A banner says when the flow has ended, or where it's
stuck and why.

Hover a node for its counts, rate and last error. Click it to go to where it's written and see its detail beside the
graph. A picker chooses which flow to show, one at a time.

The toolbar has **Pause**, **Resume**, **Drain** and **Stop**. A service started without `:flows-control` refuses them, and
the buttons are then disabled. If the panel can't patch a drawing, it says so and shows the state as tables.

## From a debug session

The panel opens by itself when a [debug session](debugging-flows.md) starts a flow. It keeps following the flow while
the program is stopped at a breakpoint. Turn the opening off with `lispish.flow.autoOpen`.

**Lispish: Show Live Flows** opens the panel by hand. **Lispish: Show running flows** picks a flow of the session.

## From a service

**Lispish: Attach to flows endpoint...** connects to a service that serves the
[flow endpoints](web.md#watching-flows). It asks for the address, such as `http://127.0.0.1:5000`, and a bearer token if
the service needs one. The token is kept in VS Code's secret storage, per address.

If the connection drops, the panel reconnects, waiting longer each time up to 15 seconds. **Lispish: Detach from flows
endpoint** disconnects and forgets the token.

## In the code

With `lispish.flow.live` on, each `flow` and `pipeline` form has a **Watch live** lens. It shows the running flow of
that name.

While a flow is shown, a hint beside each of its stages gives what has passed through and how full its queue is, as in
`in 12.4k · 410/s · q 47/50`. The hints update at most twice a second. Turn them off with `lispish.flow.liveHints`.
