# Serving HTTP

A Lispish program can serve a web API. Its endpoints are methods of real .NET classes, served by ASP.NET Core and
[Wolverine HTTP](https://wolverinefx.net/guide/http/). Route values, query strings, headers, JSON bodies and results
work as they do in C#. None of this runs [in the browser](browser.md).

## Hello, web

Put this in `hello.lsp`:

```lisp no-run
(defendpoints HelloEndpoints
  (get "/hello/{name}" ((name string)) string
    (System.String:Concat "Hello " name)))

(serve :urls "http://localhost:5050")
```

Run it with `lispish-web`. From a source checkout, that's the project `src/Lispish.Web`:

```sh
dotnet run --project src/Lispish.Web -- hello.lsp
```

Then, from another terminal:

```sh
curl http://localhost:5050/hello/Ada
# Hello Ada
```

An [installed release](installing.md) has a `lispish-web` command: `lispish-web hello.lsp`.

`(serve)` serves until you press **Ctrl+C**. Without `:urls`, it listens where ASP.NET Core is configured to, as with the `ASPNETCORE_URLS` or
`ASPNETCORE_HTTP_PORTS` environment variables. With neither, it uses `http://localhost:5000`.

Only `lispish-web` has `defendpoints`, `serve`, the [service and setup forms](web-services.md) and the result helpers.
It needs ASP.NET Core as well as the .NET runtime. With no file, it starts a REPL that has these forms.

## Endpoints

`(defendpoints Name option... clause...)` defines a class of endpoints. Each clause is
`(verb route (parameter...) [ReturnType] body...)`. The verb is `get`, `post`, `put`, `delete`, `patch`, `head` or
`options`, and a parameter is `(name Type)`. An endpoint with no body, or a verb and route written twice, is an error.

The option `(:prefix "/misc")` goes in front of every route. [Attributes](class-members.md#attributes) are written as
`(:attributes ...)`: as an option for the class, first in a clause's body for an endpoint, or after a parameter's type.

```lisp no-run
(defendpoints MiscEndpoints
  (:prefix "/misc")

  ; q and limit aren't in the route, so they come from the query string.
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
| a [registered service](web-services.md#services) | the service |
| of a class type | the JSON body |
| with `(:attributes (FromHeader :Name "..."))` | that header |
| any other | the query string, by name |

A missing query string value leaves the parameter at its default, such as `0`. A value that can't be read as the
parameter's type is a 400. `(:attributes (FromServices))` forces a parameter to come from a service.

## Request and response classes

Use [`defclass`](classes.md) for what you read from and write to JSON:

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

JSON names start with a lower-case letter. A body that isn't valid JSON is a 400.

Lispish data can be sent too, with `(ok x)` or an `object` return type. A [record](records.md) or map is an object, a
list, vector or set is an array, and a keyword is its name. A record's field names are written as they are. A request
body can't be read into a Lispish value.

The web host keeps endpoint classes for as long as the process runs. It can't serve a class that is in a
[collectible context](embedding-lifetime.md#disposing-of-an-evaluator).

## Responses

The return type decides the response:

| Return type | Response |
| --- | --- |
| `string` | plain text |
| `int` | the value is the status code |
| `void` | 204 No Content |
| `Wolverine.Http.CreationResponse` | 201 Created, with a `Location` header |
| `Microsoft.AspNetCore.Http.IResult`, or none written | what the [result helper](#result-helpers) says |
| any other, such as a class, `long` or `List<Todo>` | JSON |

Returning `nil` for a class or a string is a 404. To send a number as JSON, return a `long`, as `(cast long n)` does.

An error that an endpoint doesn't catch is a 500. The server prints it with the line of source it came from. It also
logs the error and its exception to your other loggers, in the `Lispish.Web.Errors` category.

The first request to each endpoint is slower than the rest, because its .NET code is made then.

### Result helpers

An `IResult` endpoint chooses its status and body as it runs. Its body has to end with one of these.

If it returns `nil`, the response is a 500 and the server's error names the endpoint. A `nil` here is most likely a
forgotten result, and a 404 would hide that. For a missing item, return `(not-found)`.

| Call | Response |
| --- | --- |
| `(ok)`, `(ok x)` | 200, with `x` as JSON |
| `(created url x)` | 201, with `url` as `Location` and `x` as JSON |
| `(no-content)` | 204 |
| `(bad-request)`, `(bad-request x)` | 400 |
| `(not-found)`, `(not-found x)` | 404 |
| `(status code)` | that status code |
| `(text s)` | 200, with `s` as plain text |

`IResult` is the return type when you write none:

```lisp no-run
(defendpoints NumberEndpoints
  (get "/half/{n}" ((n int))
    (if (even? n)
        (text (.ToString (/ n 2)))
        (bad-request "the number is odd"))))

(serve :urls "http://localhost:5050")
```

```sh
curl http://localhost:5050/half/8
# 4
curl -i http://localhost:5050/half/7
# HTTP/1.1 400 Bad Request
# ...
# "the number is odd"
```

The first form after the parameters is the return type if it's a symbol that names a type. So write the return type if
your body is a single symbol that is also a type's name. A symbol that isn't a type, with more forms after it, is an
error, which catches a mistyped return type.

## Async endpoints

To [`await`](async.md) in an endpoint, make its return type a task: `System.Threading.Tasks.Task<string>`, a `Task<...>`
of another type from the table above, or `Task` for no result.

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
