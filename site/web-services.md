# Services and server setup

An [endpoint](web.md) can take a service from .NET's dependency injection. You can also change how the server is set
up, and start it from C#. These forms need `lispish-web`.

## Services

`(service Type [lifetime] [instance-or-factory])` registers a service. An endpoint gets it by having a parameter of
that type.

| Form | Registers |
| --- | --- |
| `(service Store)` | one `Store`, built by the container and shared |
| `(service Store (new Store))` | that instance, shared |
| `(service Store :scoped)` | one for each request |
| `(service Store :transient)` | a new one every time it's asked for |
| `(service Store :scoped (lambda (provider) ...))` | made by the function, which is given the `IServiceProvider` |

The lifetime is `:singleton` (the default), `:scoped` or `:transient`. An instance works with `:singleton` only.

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

Requests are handled at the same time, on several threads. Protect anything that they share and change, such as a list
in a singleton, as you would in C#.

## Changing the server

`(configure-services function)` calls the function with the `IServiceCollection` before the server is built.
`(configure-app function)` calls it with the `WebApplication` after the endpoints are mapped.

You can call extension methods such as `.AddSingleton<T>`, because `Microsoft.Extensions.DependencyInjection` is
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

## A todo API

[`examples/todo-api/todo.lsp`](https://github.com/bittercoder/lispish/blob/main/examples/todo-api/todo.lsp) puts
classes, a service and endpoints together, to list, read, add and delete todos. Run it from the root of the
repository:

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

## Serving from C#

A .NET program that references `src/Lispish.Web` can start the server itself. [Embedding Lispish](embedding.md) covers
the rest of running Lispish from C#.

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

[Dispose of the evaluator](embedding-lifetime.md#disposing-of-an-evaluator) after the server has stopped. The `using`
declarations here do that, because the server is declared last and so is disposed first.
