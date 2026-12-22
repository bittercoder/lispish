# Serving HTTP

A Lispish program can serve a web API. Its endpoints are methods of real .NET classes, served by ASP.NET Core and
[Wolverine HTTP](https://wolverinefx.net/guide/http/), so route values, query strings, headers, JSON bodies and results
work as they do in C#. None of this runs [in the browser](browser.md).

## Hello, web

Put this in `hello.lsp`:

```lisp no-run
(defendpoints HelloEndpoints
  (get "/hello/{name}" ((name string)) string
    (System.String:Concat "Hello " name)))

(serve :urls "http://localhost:5050")
```

Programs that serve HTTP are run with `lispish-web`, which is the project `src/Lispish.Web`:

```sh
dotnet run --project src/Lispish.Web -- hello.lsp
```

Then, from another terminal:

```sh
curl http://localhost:5050/hello/Ada
# Hello Ada
```

`(serve)` serves until you press **Ctrl+C**. Without `:urls` it uses `http://localhost:5000`.

There are two programs that run `.lsp` files:

| Program | Needs | Use it for |
| --- | --- | --- |
| `lispish` (`src/Lispish`) | the .NET runtime | everything that does not serve HTTP |
| `lispish-web` (`src/Lispish.Web`) | the .NET runtime and ASP.NET Core | programs that serve HTTP |

Only `lispish-web` has `defendpoints`, `serve`, `service`, `configure-services`, `configure-app` and the result
helpers. With no file it starts a REPL that has them.

## defendpoints

`(defendpoints Name option... clause...)` makes a class of endpoints. Each clause is
`(verb route (parameter...) [ReturnType] body...)`, where the verb is `get`, `post`, `put`, `delete`, `patch`, `head` or
`options`, and a parameter is `(name Type)`.

The option `(:prefix "/todos")` goes in front of every route. `(:attributes ...)`, as an option, puts
[attributes](class-members.md#attributes) on the class. Written first in the body of a clause, it puts them on that
endpoint, and written after a parameter's type, on that parameter.

```lisp no-run
(defendpoints MiscEndpoints
  (:prefix "/misc")

  ; q and limit are not in the route, so they come from the query string.
  (get "/search" ((q string) (limit int)) string
    (System.String:Concat "searching for " q ", at most " limit))

  ; This parameter is read from a header.
  (get "/whoami" ((agent string (:attributes (FromHeader :Name "X-Agent")))) string
    (System.String:Concat "hello, " agent))

  ; An attribute on the endpoint.
  (delete "/cache" () void
    (:attributes (Tags "maintenance"))
    nil))

(serve :urls "http://localhost:5050")
```

```sh
curl 'http://localhost:5050/misc/search?q=milk&limit=5'
# searching for milk, at most 5
curl http://localhost:5050/misc/whoami -H 'X-Agent: curl'
# hello, curl
curl -i -X DELETE http://localhost:5050/misc/cache
# HTTP/1.1 204 No Content
```

### Where parameters come from

| Parameter | Filled from |
| --- | --- |
| named in the route, as `{id}` | that part of the path |
| a [registered service](#services) | the service |
| of a class type | the JSON body |
| with `(:attributes (FromHeader :Name "..."))` | that header |
| any other | the query string, by name |

A query string value that is missing leaves the parameter at its default, such as `0`. One that cannot be read as the
parameter's type is a 400. `(:attributes (FromServices))` makes a parameter come from a service, which you only need
to force it.

### What is sent back

The return type decides the response:

| Return type | Response |
| --- | --- |
| `string` | plain text |
| `int` | the value is the status code |
| `void` | 204 No Content |
| `Wolverine.Http.CreationResponse` | 201 Created, with a `Location` header |
| `Microsoft.AspNetCore.Http.IResult`, which is the type when none is written | what the [result helper](#result-helpers) says |
| any other, such as a class, `long` or `List<Todo>` | JSON |

Returning `nil`, for a class or a string, is a 404. To send a number as JSON, return it as a `long` or in a class.

An error that an endpoint does not catch is a 500, and the server prints it with the line of source it came from.

The first request to each endpoint is slower than the rest, because its .NET code is made then.

## Request and response classes

Use [`defclass`](classes.md) for what is read from and written to JSON:

```lisp no-run
(defclass Note
  (property Id int)
  (property Text string))

(defclass NewNote
  (property Text string))

(defendpoints NoteEndpoints
  (post "/notes" ((body NewNote)) Note
    (new Note 1 (.Text body))))

(serve :urls "http://localhost:5050")
```

```sh
curl http://localhost:5050/notes -H 'Content-Type: application/json' -d '{"text":"milk"}'
# {"id":1,"text":"milk"}
```

The web host keeps every class for as long as the process, as what serves them needs that. It can't serve a class
that is in a [collectible context](embedding-lifetime.md#disposing-of-an-evaluator).

JSON names start with a lower-case letter. A body that is not valid JSON is a 400.

Use classes rather than [records](records.md), lists or other Lispish values: those are not turned into the JSON you
would expect. For a list, make a .NET one, such as `System.Collections.Generic.List<Note>`.
[`import`](dotnet-types.md#import) gives it a shorter name.

## Result helpers

An endpoint whose return type is `Microsoft.AspNetCore.Http.IResult` chooses the status and body as it runs. It is the
return type when none is written, so these endpoints leave it out:

| Call | Response |
| --- | --- |
| `(ok)`, `(ok x)` | 200, with `x` as JSON |
| `(created url x)` | 201, with `url` as `Location` and `x` as JSON |
| `(no-content)` | 204 |
| `(bad-request)`, `(bad-request x)` | 400 |
| `(not-found)`, `(not-found x)` | 404 |
| `(status code)` | that status code |
| `(text s)` | 200, with `s` as plain text |

```lisp no-run
(defendpoints NumberEndpoints
  (get "/half/{n}" ((n int))
    (if (even? n)
        (text (.ToString (/ n 2)))
        (bad-request "the number is odd"))))

(serve :urls "http://localhost:5050")
```

The first form after the parameters is the return type if it is a symbol that names a type, and the start of the body if
not, so a body that is just a variable is a body. Write the type for anything but `IResult`. A name that is a type and a
variable both is taken for the type, so give such an endpoint a body that is a call. A symbol that is no type, followed by
more forms, is an error, which catches a return type that is mistyped.

```sh
curl http://localhost:5050/half/8
# 4
curl -i http://localhost:5050/half/7
# HTTP/1.1 400 Bad Request
# ...
# "the number is odd"
```

## Services

`(service Type [lifetime] [instance-or-factory])` registers a service with .NET's dependency injection. An endpoint is
given it by having a parameter of that type.

| Form | Registers |
| --- | --- |
| `(service Store)` | one `Store`, built by the container and shared |
| `(service Store (new Store))` | that instance, shared |
| `(service Store :scoped)` | one for each request |
| `(service Store :transient)` | a new one every time it is asked for |
| `(service Store :scoped (lambda (provider) ...))` | made by the function, which is given the `IServiceProvider` |

The lifetime is `:singleton` (the default), `:scoped` or `:transient`. An instance goes with `:singleton` only.

```lisp no-run
(defclass Clock
  (method Now (this) string "noon"))

(service Clock :scoped (lambda (provider) (new Clock)))

(defendpoints TimeEndpoints
  (get "/time" ((clock Clock)) string
    (.Now clock)))

(serve :urls "http://localhost:5050")
```

```sh
curl http://localhost:5050/time
# noon
```

Requests are handled at the same time, on several threads. If they change something that they share, such as a list in
a singleton, protect it as you would in C#, or use a thread-safe type.

## configure-services and configure-app

For what the forms above do not cover, `(configure-services function)` gives the function the `IServiceCollection`
before the server is built, and `(configure-app function)` gives it the `WebApplication` after the endpoints are
mapped. Extension methods such as `.AddSingleton<T>` can be called, as `Microsoft.Extensions.DependencyInjection` is
imported. Import other namespaces for theirs.

```lisp no-run
(import Microsoft.AspNetCore.Builder)

(defclass Greeter
  (method Greet (this) string "hi"))

(configure-services (lambda (services) (.AddSingleton<Greeter> services)))

; Middleware that adds a header to every response.
(configure-app (lambda (app)
  (.Use app
    (cast System.Func<Microsoft.AspNetCore.Http.HttpContext,Microsoft.AspNetCore.Http.RequestDelegate,System.Threading.Tasks.Task>
      (lambda (context next)
        (.Append (.Headers (.Response context)) "X-Served-By"
          (new Microsoft.Extensions.Primitives.StringValues "lispish"))
        (.Invoke next context))))))

(defendpoints GreetEndpoints
  (get "/greet" ((greeter Greeter)) string
    (.Greet greeter)))

(serve :urls "http://localhost:5050")
```

```sh
curl -i http://localhost:5050/greet
# HTTP/1.1 200 OK
# ...
# X-Served-By: lispish
#
# hi
```

## Async endpoints

To [`await`](async.md) in an endpoint, give it a task as its return type: `System.Threading.Tasks.Task<string>`,
`Task<...>` of any other type in the table above, or `Task` for no result.

```lisp no-run
(define-async (greet name)
  (await (System.Threading.Tasks.Task:Delay 10))
  (System.String:Concat "Hello " name))

(defendpoints GreetingEndpoints
  (get "/greeting/{name}" ((name string)) System.Threading.Tasks.Task<string>
    (System.String:Concat (await (greet name)) "!")))

(serve :urls "http://localhost:5050")
```

```sh
curl http://localhost:5050/greeting/Ann
# Hello Ann!
```

## A todo API

[`examples/todo-api/todo.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/todo-api/todo.lsp) puts
these together: classes for the data, a store registered as a service, and endpoints to list, read, add and delete
todos. Run it from the root of the repository:

```sh
dotnet run --project src/Lispish.Web -- examples/todo-api/todo.lsp
```

It serves on `http://localhost:5000`, or where the `LISPISH_URLS` environment variable says.

```sh
curl http://localhost:5000/todos
# [{"id":1,"title":"try Lispish on the web","done":false}]
curl http://localhost:5000/todos/1
# {"id":1,"title":"try Lispish on the web","done":false}
curl -i -X POST http://localhost:5000/todos -H 'Content-Type: application/json' -d '{"title":"ship it"}'
# HTTP/1.1 201 Created
# Location: /todos/2
curl -i -X DELETE http://localhost:5000/todos/1
# HTTP/1.1 204 No Content
curl -i http://localhost:5000/todos/1
# HTTP/1.1 404 Not Found
curl 'http://localhost:5000/search?q=milk&limit=5'
# searching for milk, at most 5
curl http://localhost:5000/whoami -H 'X-Agent: curl'
# hello, curl
curl -i http://localhost:5000/teapot
# HTTP/1.1 418 I'm a teapot
```

## Watching flows

A [flow](flows.md) that is running in the server can be watched by a tool that is not the debugger, such as an editor
panel, through a few endpoints under `/_lispish/flows`. They are off unless you ask for them, because they show the
inside of the program:

```text
(serve :urls "http://127.0.0.1:5000" :flows true :flows-token "s3cret" :flows-control true)
```

From C#, pass `flows: new FlowEndpointOptions { Token = "s3cret", AllowControl = true }` to `LispishWeb.Start`. Every
flow that `flow/start` has begun in the evaluator is listed, and so are the last 16 that have ended.

| Request | Gives |
| --- | --- |
| `GET /_lispish/flows` | `[{"id": 1, "name": "svc", "status": "running"}]` |
| `GET /_lispish/flows/{id}` | the snapshot of `flow/inspect`, with keywords as plain names |
| `GET /_lispish/flows/{id}/graph` | `{"name", "mermaid", "mermaidIds", "nodes": [{"id", "kind", "label", "loc"}]}` |
| `GET /_lispish/flows/{id}/events?every=250` | a Server-Sent Events stream: an `event: snapshot` for each snapshot, then one `event: final` when the flow ends |
| `POST /_lispish/flows/{id}/control` | `{"action": "pause"}` (or `resume`, `drain`, `stop`) gives `{id, name, status}` |

```text
curl -H "Authorization: Bearer s3cret" http://127.0.0.1:5000/_lispish/flows
curl -N -H "Authorization: Bearer s3cret" "http://127.0.0.1:5000/_lispish/flows/1/events?every=500"
curl -X POST -H "Authorization: Bearer s3cret" -d '{"action":"pause"}' http://127.0.0.1:5000/_lispish/flows/1/control
```

Security:

- The endpoints are not served at all unless enabled, and answer 404 until then.
- They are served only on a loopback address. Serving them elsewhere needs `:flows-remote true` (`AllowRemote`), and
  then you should also set a token, which every request must carry as `Authorization: Bearer token`.
- Control (`pause`, `resume`, `drain`, `stop`) is a separate switch, `:flows-control true` (`AllowControl`), and is
  refused with 403 without it.
- A stream that the client drops, or that the server's stopping ends, unsubscribes at once.

## Serving from C#

[Embedding Lispish](embedding.md) covers running Lispish from C#. A .NET program that references `src/Lispish.Web` can start the server itself:

```csharp
using Lispish.Web;

using var evaluator = LispishWeb.NewEvaluator();
evaluator.EvalAll("""
    (defendpoints HelloEndpoints
      (get "/hello" () string "hi"))
    """);

await using var server = await LispishWeb.Start(evaluator, "http://localhost:5050");
server.WaitForShutdown();
```

`Start` uses a free port if you give no address, and `server.BaseAddress` says which. `server.Services` is the
application's `IServiceProvider`.

[Dispose of the evaluator](embedding-lifetime.md#disposing-of-an-evaluator) once the server has stopped, as `using` does here:
what is declared last, the server, is disposed first.
