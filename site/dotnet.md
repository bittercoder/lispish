# .NET interop

Lispish values are .NET values, and you can use .NET types directly: there is nothing to declare or wrap.

## Members

A static member is written `Type:Member`, with the full name of the type. An instance member is written `.Member`,
with the object as the first argument.

```lisp
System.Int32:MaxValue
;=> 2147483647
(System.Math:Max 3 7)
;=> 7
(.ToUpper "lispish")
;=> "LISPISH"
(.Length "lispish")
;=> 7
```

A static method without arguments is a function, so call it in parentheses. A method is also a value that you can
pass around.

```lisp
(map System.Math:Abs (list -1 2 -3))
;=> (1 2 3)
```

## Objects

`(new Type argument...)` calls a constructor. `set!` sets a property, field or indexer, written as you would read it.
`doto` runs several steps on one object and gives the object back.

```lisp
(define text (doto (new System.Text.StringBuilder "a")
                   (.Append "b")
                   (.Append 3)))
(.ToString text)
;=> "ab3"
(set! (.Length text) 1)
(.ToString text)
;=> "a"
```

## Generic types

Type arguments go in angle brackets, with no spaces. An indexer is called `.Item`.

```lisp
(define ages (new System.Collections.Generic.Dictionary<System.String,System.Int32>))
(set! (.Item ages "Ada") 36)
(.Item ages "Ada")
;=> 36
```

A generic method can be given its type arguments the same way, though usually they are worked out from the arguments.

```lisp
(.Length (System.Array:Empty<System.String>))
;=> 0
```

## import

Full names get long. `import` gives types short names, and `:as` picks the name.

```lisp
(import (System.Collections.Generic List HashSet))
(import System.Text.StringBuilder :as Builder)

(.Count (new HashSet<System.Int32> (list 1 1 2)))
;=> 2
(.ToString (new Builder "hi"))
;=> "hi"
```

## Sequences and extension methods

A Lispish list can be passed where .NET wants a collection, and the functions such as `map`, `first` and `reduce`
work on .NET collections.

```lisp
(import (System.Collections.Generic List))
(define numbers (new List<System.Int32> (list 3 1 2)))
(.Sort numbers)
(map identity numbers)
;=> (1 2 3)
(System.String:Join "-" numbers)
;=> "1-2-3"
```

`.Name` also calls the extension methods of `System.Linq`. For those of another namespace, import it first, as in
`(import System.Text.Json)`. A lazy result from .NET prints as an object; turn it into a list to see it.

```lisp
(.Sum (list 1 2 3))
;=> 6
(apply list (.Where (list 1 2 3) (=> x (> x 1))))
;=> (2 3)
```

## out and ref parameters

There are no variables to pass by reference. A method with `out` or `ref` parameters returns a list instead: its
result, if it has one, then each output. Leave `out` arguments out of the call.

```lisp
(System.Int32:TryParse "42")
;=> (true 42)
(System.Int32:TryParse "x")
;=> (false 0)
```

## cast and as

A whole number is a `System.Int64` and a decimal-point number is a `System.Decimal`
(see [Values and literals](values.md)). Lispish converts arguments to what a method wants when the value fits. Use
`(cast Type value)` to convert a value yourself, or to choose between overloads. A cast that cannot be done is an
error.

```lisp
(cast System.Int32 3.7)
;=> 3
(cast System.Char 65)
;=> #\A
(cast System.Int32 "three")
;error> cannot cast "three" to System.Int32
```

`(as Type value)` never changes a value: it gives `nil` if the value cannot be passed as that type. Both say which
type a method sees, so write them directly in the argument.

```lisp
(as System.String "a")
;=> "a"
(as System.String 5)
;=> nil
```

## Delegates

Give a function where .NET wants a delegate, such as a `Func`, `Action`, `Comparison` or `Predicate`.

```lisp
(import (System.Collections.Generic List))
(define numbers (new List<System.Int32> (list 3 1 2)))
(.Sort numbers (lambda (a b) (- b a)))
(map identity numbers)
;=> (3 2 1)
(.Find numbers (=> x (< x 3)))
;=> 2
```

To make a delegate of a particular type, cast a function to it.

```lisp
(define double (cast System.Func<System.Int32,System.Int32> (=> x (* x 2))))
(.Invoke double 4)
;=> 8
```

## Events

`(add! event handler)` subscribes and `(remove! event handler)` unsubscribes. The event is written `(.Event object)`,
or `Type:Event` for a static one. To remove a handler, give the same function that you added.

```lisp
(define element (new System.Xml.Linq.XElement (System.Xml.Linq.XName:Get "book")))

(define (changed sender args)
  (System.Console:WriteLine "changed"))

(add! (.Changed element) changed)
(.SetValue element "Dune")
;out> changed
(remove! (.Changed element) changed)
(.SetValue element "Emma")
(.Value element)
;=> "Emma"
```

## Finding members

`(reflect Type)` lists a type's members, and `:match` keeps those whose names contain some text.

```lisp
(reflect System.Math :match "Sqrt")
```

Only public types and members can be used. To define your own .NET types, see [Classes and interfaces](classes.md), and for your own exception
types, [Errors and resources](errors.md#your-own-exceptions).

## Async

.NET methods that return a task are waited for with `await`, at the top level or in `define-async`.

```lisp
(define-async (later value)
  (await (System.Threading.Tasks.Task:Delay 10))
  value)

(await (later "done"))
;=> "done"
```

## Limits in the browser

The examples on these pages run .NET compiled to WebAssembly, inside your browser. Some things differ from running
Lispish on your own machine.

- **One thread, and no processes.** You cannot start a thread or another program. `System.Threading.Thread` and
  `System.Diagnostics.Process` will not work.
- **Never block on a task.** `.Result`, `.Wait` and `.GetAwaiter` followed by `.GetResult` stop the only thread until
  the task finishes, and it cannot finish while the thread is stopped. In the browser, waiting on an unfinished task
  is an error: `Cannot wait on monitors on this runtime`. Use `await`.
- **Only some libraries are there.** The core library, collections (including immutable and concurrent ones), LINQ,
  HTTP, URIs, XML, JSON, regular expressions and big numbers can be used. Other types may be unknown.
- **No NuGet or web server.** `package`, `serve` and `defendpoints` report that they are not available.
- **Async runs on the same thread.** `await` lets other work run while it waits, but nothing runs in parallel.
  A task you start and do not await carries on after the example has finished.
- **HTTP follows the browser's rules.** A request to another site works only if that site allows it (CORS).
- **.NET's error messages are missing.** An exception thrown by .NET shows the name of its message rather than the
  text.
- **Deep recursion fails sooner.** See [Errors and resources](errors.md#recursion-that-is-too-deep).

[Browser limitations](browser.md) has more.

On your own machine, `(package "Name" "version")` adds a NuGet package.
