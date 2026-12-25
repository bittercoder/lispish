# Watching flows over HTTP

The web host can serve the state of a running [flow](flows.md) over HTTP, under `/_lispish/flows`. A tool such as the
[VS Code flow panel](live-flows.md) can then watch it without the debugger.

## Turning the endpoints on

The endpoints are off unless you ask for them, because they show the inside of the program. Until then they answer 404.

```text
(serve :urls "http://127.0.0.1:5000" :flows true :flows-token "s3cret" :flows-control true)
```

The other `:flows-...` options need `:flows true`. From C#, pass
`flows: new FlowEndpointOptions { Token = "s3cret", AllowControl = true }` to
[`LispishWeb.Start`](web-services.md#serving-from-c).

## Requests

The endpoints list every running flow that `flow/start` began in the evaluator, and the last 16 that have ended.

| Request | Returns |
| --- | --- |
| `GET /_lispish/flows` | `[{"id": 1, "name": "svc", "status": "running"}]` |
| `GET /_lispish/flows/{id}` | the snapshot of `flow/inspect`, with keywords as plain names |
| `GET /_lispish/flows/{id}/graph` | `{"name", "mermaid", "mermaidIds", "nodes": [{"id", "kind", "label", "loc"}]}` |
| `GET /_lispish/flows/{id}/events?every=250` | a Server-Sent Events stream |
| `POST /_lispish/flows/{id}/control` | does `{"action": "pause"}` and returns `{id, name, status}` |

The stream sends an `event: snapshot` for each snapshot, and one `event: final` when the flow ends. `every` is in
milliseconds. It defaults to 250 and is at least 10. A stream that the client drops, or that ends because the server
stops, unsubscribes at once.

The control actions are `pause`, `resume`, `drain` and `stop`. The request has to have the content type
`application/json`. `drain` returns without waiting for the flow to end.

```sh
curl -H "Authorization: Bearer s3cret" http://127.0.0.1:5000/_lispish/flows
curl -N -H "Authorization: Bearer s3cret" "http://127.0.0.1:5000/_lispish/flows/1/events?every=500"
curl -X POST -H "Authorization: Bearer s3cret" -H "Content-Type: application/json" \
  -d '{"action":"pause"}' http://127.0.0.1:5000/_lispish/flows/1/control
```

## Security

- **Loopback only.** `serve` throws for another address unless you give `:flows-remote true` (`AllowRemote`). That
  includes an address from ASP.NET Core's configuration, as in the [container image](installing.md). A connection from
  another machine gets a 403.
- **Token.** With `:flows-token` set, every request needs `Authorization: Bearer token`, or it gets a 401. Set one if
  you allow remote access. An empty token is an error.
- **Control** is a separate switch, `:flows-control true` (`AllowControl`). Without it a control request gets a 403.
- **Browsers.** A request from a web page on another origin gets a 403. So does one whose `Host` header isn't a
  loopback name, unless remote access is allowed.
