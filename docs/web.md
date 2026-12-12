# Serving HTTP from Lispish

Two programs run `.lsp` files:

| Program | Needs | Use it for |
| --- | --- | --- |
| `lispish` (`src/Lispish`) | the .NET runtime | everything that does not serve HTTP |
| `lispish-web` (`src/Lispish.Web`) | the .NET runtime and ASP.NET Core, plus Wolverine | programs that serve HTTP |

ASP.NET Core is a shared framework, not a package, so the choice is the host you run, not something a file can ask
for. `lispish` has no reference to ASP.NET Core or Wolverine (a test checks this), and does not define the web forms.

    dotnet run --project src/Lispish.Web -- examples/todo-api/todo.lsp

## `defclass`: real .NET classes, with attributes (in both hosts)

Only what serving needs is shown here; interfaces, base classes and `reify` are in [classes.md](classes.md).

    (defclass Todo
      (:attributes (Serializable))
      (property Id int)
      (property Title string (:attributes (System.ComponentModel.Description "what to do")))
      (static Describe ((todo Todo)) string
        (:attributes (Obsolete "use Title"))
        (.Title todo)))

- Types: `string int long bool double float decimal byte char short object void guid datetime`, or any .NET type
  name, or a class made earlier. Methods may return `Task<T>`.
- A class has a no-argument constructor and one taking every property.
- Static methods run their body as a Lispish function when .NET calls them, from any thread.
- An attribute is `(Type arg... :Property value...)`. `Attribute` may be left off the name, and the type is found in
  `System` and in any namespace that was imported. Attributes go on the class, a property, a method (first in its
  body) and a parameter: `(name Type (:attributes ...))`.
- Because the classes are real and saved as assemblies, anything that finds types by reflection (JSON, DI, Wolverine)
  works on them.

## Short type names

`(import (System.Collections.Generic List Dictionary))` gives each type its own name, as Clojure's `import` does, and
a generic type is imported open, so `List<Todo>` can be written. `(import Type :as Name)` renames one type.
`(import Namespace)` is for extension methods only.

## `defendpoints` (`lispish-web` only)

    (defendpoints TodoEndpoints
      (:prefix "/todos")
      (get "/{id}" ((id int) (store TodoStore)) Todo
        (find-todo store id))
      (post "" ((body NewTodo)) Wolverine.Http.CreationResponse ...)
      (delete "/{id}" ((id int)) void
        (:attributes (Tags "todos"))
        ...))

Each clause is `(verb route (parameter...) ReturnType [(:attributes ...)] body...)` and becomes a static method with
`[WolverineGet("route")]` and so on, so Wolverine's own rules apply: route values and query strings fill parameters
by name, a parameter of a class type is the JSON body, `[FromServices]` and `[FromHeader]` say where others come
from, and the return type decides the response (`void` is 204, `nil` for a class is 404, `CreationResponse` is 201,
`IResult` is as it says, `string` is plain text, `int` is the status code, anything else is JSON). To send a number as
JSON, return it as a `long` or in a record or class.

A parameter whose type is registered as a service (see `service`) is given that service, with no
attribute needed, even beside a JSON body. `(:attributes (FromServices))` is only for forcing it.

Results for `IResult` endpoints: `(ok x)`, `(created url x)`, `(no-content)`, `(not-found)`, `(bad-request)`,
`(status code)`, `(text s)`.

To `await` in an endpoint, return a task: `System.Threading.Tasks.Task<string>`, `Task<...IResult>` or, for no
result, `Task` (see [async.md](async.md) and [classes.md](classes.md#async)).

## Running it

- `(serve :urls "http://localhost:5000")` serves until Ctrl+C. Without `:urls` it uses port 5000.
- `(service Type [lifetime] [instance-or-factory])` registers a service: `(service Store)` lets the container build one
  singleton, `(service Store (new Store))` shares that instance, `(service Store :scoped)` or `:transient` changes the
  lifetime, and `(service Store :scoped (lambda (provider) ...))` makes each one with a function.
- `(configure-services (lambda (services) ...))` and `(configure-app (lambda (app) ...))` give Lispish the
  `IServiceCollection` before the server is built, and the `WebApplication` after the endpoints are mapped. Extension
  methods such as `.AddSingleton<T>` work, as `Microsoft.Extensions.DependencyInjection` is imported.
- From C#: `LispishWeb.NewEvaluator()`, then `evaluator.EvalAll(source)`, then `await LispishWeb.Start(evaluator)`.

## How it works

`defclass` emits each class into its own assembly with `PersistedAssemblyBuilder`, saves it under the temp directory
and loads it, because Wolverine generates code with Roslyn, which can only reference assemblies that have a file.
Wolverine runs in `Dynamic` code generation mode and is told to scan those assemblies. The first request to each
endpoint is slower while its adapter is compiled; Wolverine's eager warm-up is not used.
